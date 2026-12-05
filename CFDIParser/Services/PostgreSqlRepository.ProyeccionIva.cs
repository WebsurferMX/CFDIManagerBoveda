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

    // Lee del XML los documentos pagados de los complementos de [desde, hasta) que todavía no se han leído.
    private static void LlenarDoctosPagos(NpgsqlConnection conn, long empresaId, DateTime desde, DateTime hasta)
    {
        var pendientes = new List<(long CfdiId, string Ruta)>();

        using (var cmd = new NpgsqlCommand(@"
            SELECT cfdi_id, COALESCE(ruta_xml, '')
            FROM cfdi
            WHERE empresa_id = @empresa_id
              AND tipo_cfdi = 'P'
              AND NOT pago_doctos_leidos
              AND fecha_emision >= @desde
              AND fecha_emision < @hasta;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            cmd.Parameters.AddWithValue("@desde", desde);
            cmd.Parameters.AddWithValue("@hasta", hasta);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                pendientes.Add((reader.GetInt64(0), reader.GetString(1)));
            }
        }

        foreach ((long cfdiId, string ruta) in pendientes)
        {
            if (!File.Exists(ruta))
            {
                continue;
            }

            List<(string Uuid, decimal ImpPagado, decimal? ImpSaldoInsoluto)> doctos;

            try
            {
                doctos = XmlCfdiParser.LeerDoctosPagos(ruta);
            }
            catch
            {
                continue;
            }

            using var tx = conn.BeginTransaction();

            using (var borrar = new NpgsqlCommand("DELETE FROM cfdi_pagos_doctos WHERE cfdi_id = @cfdi_id;", conn, tx))
            {
                borrar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                borrar.ExecuteNonQuery();
            }

            foreach ((string uuid, decimal impPagado, decimal? impSaldoInsoluto) in doctos)
            {
                using var insertar = new NpgsqlCommand(@"
                    INSERT INTO cfdi_pagos_doctos (cfdi_id, uuid_documento, imp_pagado, imp_saldo_insoluto)
                    VALUES (@cfdi_id, @uuid, @imp_pagado, @imp_saldo_insoluto);", conn, tx);
                insertar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                insertar.Parameters.AddWithValue("@uuid", uuid.Length > 36 ? uuid[..36] : uuid);
                insertar.Parameters.AddWithValue("@imp_pagado", impPagado);
                insertar.Parameters.AddWithValue("@imp_saldo_insoluto", (object?)impSaldoInsoluto ?? DBNull.Value);
                insertar.ExecuteNonQuery();
            }

            using (var marcar = new NpgsqlCommand("UPDATE cfdi SET pago_doctos_leidos = TRUE WHERE cfdi_id = @cfdi_id;", conn, tx))
            {
                marcar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                marcar.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }
}
