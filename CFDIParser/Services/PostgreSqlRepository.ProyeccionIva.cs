using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

public partial class PostgreSqlRepository
{
    /// <summary>
    /// Documentos pagados por cada complemento de pago (se leen del XML la primera vez que se necesitan) y saldo a favor
    /// inicial de IVA por empresa y año.
    /// </summary>
    public void AsegurarProyeccionIva()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS cfdi_pagos_doctos (
                cfdi_id BIGINT NOT NULL REFERENCES cfdi (cfdi_id) ON DELETE CASCADE,
                uuid_documento VARCHAR(36) NOT NULL,
                imp_pagado NUMERIC(18,2) NOT NULL,
                imp_saldo_insoluto NUMERIC(18,2)
            );
            CREATE INDEX IF NOT EXISTS ix_cfdi_pagos_doctos_cfdi ON cfdi_pagos_doctos (cfdi_id);
            CREATE INDEX IF NOT EXISTS ix_cfdi_pagos_doctos_uuid ON cfdi_pagos_doctos (uuid_documento);
            ALTER TABLE cfdi ADD COLUMN IF NOT EXISTS pago_doctos_leidos BOOLEAN NOT NULL DEFAULT FALSE;
            -- Versión 2: fecha de pago, parcialidad y forma de pago de cada documento (motor de riesgo).
            ALTER TABLE cfdi_pagos_doctos ADD COLUMN IF NOT EXISTS fecha_pago DATE;
            ALTER TABLE cfdi_pagos_doctos ADD COLUMN IF NOT EXISTS num_parcialidad SMALLINT;
            ALTER TABLE cfdi_pagos_doctos ADD COLUMN IF NOT EXISTS forma_pago_p VARCHAR(2);
            ALTER TABLE cfdi ADD COLUMN IF NOT EXISTS pago_doctos_version SMALLINT NOT NULL DEFAULT 1;

            CREATE TABLE IF NOT EXISTS iva_saldo_inicial (
                empresa_id BIGINT NOT NULL,
                anio INT NOT NULL,
                importe NUMERIC(18,2) NOT NULL,
                actualizado TIMESTAMP NOT NULL DEFAULT NOW(),
                PRIMARY KEY (empresa_id, anio)
            );", conn);
        cmd.ExecuteNonQuery();
    }

    public void GuardarSaldoInicialIva(long empresaId, int anio, decimal importe)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            INSERT INTO iva_saldo_inicial (empresa_id, anio, importe, actualizado)
            VALUES (@empresa_id, @anio, @importe, NOW())
            ON CONFLICT (empresa_id, anio) DO UPDATE SET importe = EXCLUDED.importe, actualizado = NOW();", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.AddWithValue("@anio", anio);
        cmd.Parameters.AddWithValue("@importe", importe);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Resumen", "Guardar saldo inicial de IVA", $"{anio}: {importe:N2}", empresaId);
    }

    /// <summary>
    /// IVA por mes de enero a <paramref name="fechaFin"/> del mismo año, saldo a favor inicial y el IVA de las facturas
    /// PPD (de los 12 meses anteriores a la fecha final) que siguen pendientes de cobro o de pago a esa fecha.
    /// </summary>
    public ProyeccionIvaDto ObtenerProyeccionIva(long empresaId, DateTime fechaFin)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        int anio = fechaFin.Year;
        var proyeccion = new ProyeccionIvaDto { Anio = anio };

        using (var cmd = new NpgsqlCommand(
            "SELECT importe FROM iva_saldo_inicial WHERE empresa_id = @empresa_id AND anio = @anio;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            cmd.Parameters.AddWithValue("@anio", anio);
            proyeccion.SaldoInicial = cmd.ExecuteScalar() is decimal saldo ? saldo : 0m;
        }

        Dictionary<int, IvaMesDto> meses = ConsultarImpuestos(conn, empresaId, new DateTime(anio, 1, 1), fechaFin, porMes: true);

        for (int mes = 1; mes <= fechaFin.Month; mes++)
        {
            proyeccion.Meses.Add(meses.TryGetValue(mes, out IvaMesDto? m) ? m : new IvaMesDto { Mes = mes });
        }

        DateTime hasta = fechaFin.Date.AddDays(1);
        DateTime desde = hasta.AddMonths(-12);

        LlenarDoctosPagos(conn, empresaId, desde, hasta);

        proyeccion.PorCobrar = LeerPendientes(conn, empresaId, "EMITIDO", desde, hasta);
        proyeccion.PorPagar = LeerPendientes(conn, empresaId, "RECIBIDO", desde, hasta);

        return proyeccion;
    }

    // Saldo de cada PPD = total − ImpPagado de sus complementos − notas de crédito relacionadas, todo antes de "hasta".
    // El IVA pendiente es proporcional al saldo; en moneda extranjera se convierte con el tipo de cambio de la factura.
    private static IvaPendienteDto LeerPendientes(
        NpgsqlConnection conn, long empresaId, string clasificacion, DateTime desde, DateTime hasta)
    {
        using var cmd = new NpgsqlCommand(@"
            WITH ppd AS
            (
                SELECT c.cfdi_id, UPPER(c.uuid) AS uuid, c.fecha_emision, c.total,
                       CASE WHEN COALESCE(c.moneda, 'MXN') IN ('MXN', 'XXX') THEN 1 ELSE COALESCE(NULLIF(c.tipo_cambio, 0), 1) END AS tc,
                       COALESCE((SELECT SUM(ig.importe) FROM cfdi_impuestos_globales ig
                                 WHERE ig.cfdi_id = c.cfdi_id AND ig.tipo = 'TRASLADO' AND ig.impuesto = '002'), 0) AS iva,
                       COALESCE((SELECT SUM(ig.importe) FROM cfdi_impuestos_globales ig
                                 WHERE ig.cfdi_id = c.cfdi_id AND ig.tipo = 'RETENCION' AND ig.impuesto = '002'), 0) AS iva_retenido
                FROM cfdi c
                WHERE c.empresa_id = @empresa_id
                  AND c.clasificacion = @clasificacion
                  AND c.tipo_cfdi = 'I'
                  AND UPPER(COALESCE(c.metodo_pago, '')) = 'PPD'
                  AND COALESCE(c.estado_sat, '') NOT ILIKE 'cancel%'
                  AND c.total > 0
                  AND c.fecha_emision >= @desde
                  AND c.fecha_emision < @hasta
            ),
            pagado AS
            (
                SELECT d.uuid_documento AS uuid, SUM(d.imp_pagado) AS importe
                FROM cfdi_pagos_doctos d
                INNER JOIN cfdi p ON p.cfdi_id = d.cfdi_id
                WHERE p.empresa_id = @empresa_id
                  AND p.clasificacion = @clasificacion
                  AND COALESCE(p.estado_sat, '') NOT ILIKE 'cancel%'
                  AND p.fecha_emision < @hasta
                GROUP BY d.uuid_documento
            ),
            notas AS
            (
                SELECT UPPER(r.uuid_relacionado) AS uuid, SUM(n.total) AS importe
                FROM cfdi_relacionados r
                INNER JOIN cfdi n ON n.cfdi_id = r.cfdi_id
                WHERE n.empresa_id = @empresa_id
                  AND n.clasificacion = @clasificacion
                  AND n.tipo_cfdi = 'E'
                  AND r.tipo_relacion IN ('01', '03', '07')
                  AND COALESCE(n.estado_sat, '') NOT ILIKE 'cancel%'
                  AND n.fecha_emision < @hasta
                GROUP BY UPPER(r.uuid_relacionado)
            ),
            saldos AS
            (
                SELECT ppd.*, GREATEST(ppd.total - COALESCE(pg.importe, 0) - COALESCE(nc.importe, 0), 0) AS saldo
                FROM ppd
                LEFT JOIN pagado pg ON pg.uuid = ppd.uuid
                LEFT JOIN notas nc ON nc.uuid = ppd.uuid
            )
            SELECT COUNT(*)::int,
                   ROUND(COALESCE(SUM(saldo * tc), 0), 2),
                   ROUND(COALESCE(SUM(iva * saldo / total * tc), 0), 2),
                   ROUND(COALESCE(SUM(iva_retenido * saldo / total * tc), 0), 2),
                   MIN(fecha_emision)
            FROM saldos
            WHERE saldo > 0.01;", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.AddWithValue("@clasificacion", clasificacion);
        cmd.Parameters.AddWithValue("@desde", desde);
        cmd.Parameters.AddWithValue("@hasta", hasta);

        using var reader = cmd.ExecuteReader();
        reader.Read();

        return new IvaPendienteDto
        {
            Facturas = reader.GetInt32(0),
            Saldo = Math.Round(reader.GetDecimal(1), 2),
            Iva = Math.Round(reader.GetDecimal(2), 2),
            IvaRetenido = Math.Round(reader.GetDecimal(3), 2),
            MasAntigua = reader.IsDBNull(4) ? null : reader.GetDateTime(4)
        };
    }

    /// <summary>
    /// Versión de lo que guarda <see cref="LlenarDoctosPagos"/>: 2 = con fecha de pago, parcialidad y forma de pago.
    /// </summary>
    private const short VersionDoctosPagos = 2;

    // Lee del XML los documentos pagados de los complementos de [desde, hasta) que todavía no se han leído.
    // releerVersionAnterior: también los leídos con una versión anterior (el motor de riesgo necesita la fecha de pago;
    // la proyección de IVA no, y así no relee miles de XML al abrir el inicio).
    // Devuelve (leídos, sin XML o con XML que no se pudo leer).
    private static (int Leidos, int SinXml) LlenarDoctosPagos(
        NpgsqlConnection conn, long empresaId, DateTime desde, DateTime hasta, bool releerVersionAnterior = false)
    {
        var pendientes = new List<(long CfdiId, string Ruta)>();

        using (var cmd = new NpgsqlCommand(@"
            SELECT cfdi_id, COALESCE(ruta_xml, '')
            FROM cfdi
            WHERE empresa_id = @empresa_id
              AND tipo_cfdi = 'P'
              AND (NOT pago_doctos_leidos OR (@releer AND pago_doctos_version < @version))
              AND fecha_emision >= @desde
              AND fecha_emision < @hasta;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            cmd.Parameters.AddWithValue("@desde", desde);
            cmd.Parameters.AddWithValue("@hasta", hasta);
            cmd.Parameters.AddWithValue("@releer", releerVersionAnterior);
            cmd.Parameters.AddWithValue("@version", VersionDoctosPagos);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                pendientes.Add((reader.GetInt64(0), reader.GetString(1)));
            }
        }

        int leidos = 0, sinXml = 0;

        foreach ((long cfdiId, string rutaGuardada) in pendientes)
        {
            string ruta = RutaXmlLocal.Resolver(rutaGuardada);
            if (!File.Exists(ruta))
            {
                sinXml++;
                continue;
            }

            List<DoctoPagoXml> doctos;

            try
            {
                doctos = XmlCfdiParser.LeerDoctosPagos(ruta);
            }
            catch
            {
                sinXml++;
                continue;
            }

            using var tx = conn.BeginTransaction();

            using (var borrar = new NpgsqlCommand("DELETE FROM cfdi_pagos_doctos WHERE cfdi_id = @cfdi_id;", conn, tx))
            {
                borrar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                borrar.ExecuteNonQuery();
            }

            foreach (DoctoPagoXml d in doctos)
            {
                using var insertar = new NpgsqlCommand(@"
                    INSERT INTO cfdi_pagos_doctos (cfdi_id, uuid_documento, imp_pagado, imp_saldo_insoluto,
                        fecha_pago, num_parcialidad, forma_pago_p)
                    VALUES (@cfdi_id, @uuid, @imp_pagado, @imp_saldo_insoluto, @fecha_pago, @num_parcialidad, @forma_pago_p);", conn, tx);
                insertar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                insertar.Parameters.AddWithValue("@uuid", d.Uuid.Length > 36 ? d.Uuid[..36] : d.Uuid);
                insertar.Parameters.AddWithValue("@imp_pagado", d.ImpPagado);
                insertar.Parameters.AddWithValue("@imp_saldo_insoluto", (object?)d.ImpSaldoInsoluto ?? DBNull.Value);
                insertar.Parameters.Add(new NpgsqlParameter("@fecha_pago", NpgsqlTypes.NpgsqlDbType.Date) { Value = (object?)d.FechaPago ?? DBNull.Value });
                insertar.Parameters.Add(new NpgsqlParameter("@num_parcialidad", NpgsqlTypes.NpgsqlDbType.Smallint) { Value = (object?)d.NumParcialidad ?? DBNull.Value });
                insertar.Parameters.Add(new NpgsqlParameter("@forma_pago_p", NpgsqlTypes.NpgsqlDbType.Varchar) { Value = (object?)d.FormaPagoP ?? DBNull.Value });
                insertar.ExecuteNonQuery();
            }

            using (var marcar = new NpgsqlCommand(
                "UPDATE cfdi SET pago_doctos_leidos = TRUE, pago_doctos_version = @version WHERE cfdi_id = @cfdi_id;", conn, tx))
            {
                marcar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                marcar.Parameters.AddWithValue("@version", VersionDoctosPagos);
                marcar.ExecuteNonQuery();
            }

            tx.Commit();
            leidos++;
        }

        return (leidos, sinXml);
    }
}
