using CFDIParser.Models;
using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

/// <summary>Catálogo, perfil fiscal y guardado de evaluaciones del motor de riesgo (entregable 4 del plan).</summary>
public partial class PostgreSqlRepository
{
    /// <summary>Conexión abierta para las reglas del motor, que comparten una por evaluación.</summary>
    public NpgsqlConnection AbrirConexionRiesgo()
    {
        var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        return conn;
    }

    public CatalogoRiesgoDto ObtenerCatalogoRiesgo()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        var catalogo = new CatalogoRiesgoDto();

        using (var cmd = new NpgsqlCommand("SELECT modulo_id, nombre FROM riesgo_modulos WHERE activo ORDER BY modulo_id;", conn))
        using (var dr = cmd.ExecuteReader())
        {
            while (dr.Read())
            {
                catalogo.ModulosActivos[dr.GetInt16(0)] = dr.GetString(1);
            }
        }

        using (var cmd = new NpgsqlCommand("SELECT esquema, modulo_id, peso FROM riesgo_pesos;", conn))
        using (var dr = cmd.ExecuteReader())
        {
            while (dr.Read())
            {
                catalogo.Pesos[(dr.GetString(0), dr.GetInt16(1))] = dr.GetDecimal(2);
            }
        }

        using (var cmd = new NpgsqlCommand(@"
            SELECT regla_id, modulo_id, nombre, ventana, umbral_min, umbral_max, puntos_max, penalizacion_critica, version
            FROM riesgo_reglas WHERE activa ORDER BY regla_id;", conn))
        using (var dr = cmd.ExecuteReader())
        {
            while (dr.Read())
            {
                var r = new ReglaRiesgoDto
                {
                    ReglaId = dr.GetString(0),
                    ModuloId = dr.GetInt16(1),
                    Nombre = dr.GetString(2),
                    Ventana = dr.GetString(3),
                    UmbralMin = dr.GetDecimal(4),
                    UmbralMax = dr.GetDecimal(5),
                    PuntosMax = dr.GetDecimal(6),
                    PenalizacionCritica = dr.GetDecimal(7),
                    Version = dr.GetInt32(8)
                };
                catalogo.Reglas[r.ReglaId] = r;
            }
        }

        return catalogo;
    }

    /// <summary>
    /// Régimen y esquema con que se evalúa la empresa: el régimen capturado en la empresa; si no hay, el más frecuente
    /// como emisor en sus emitidos; si tampoco, el más frecuente como receptor en sus recibidos. Sin régimen, el esquema
    /// sale del tipo de persona (moral → DEVENGADO, física → FLUJO).
    /// </summary>
    public PerfilFiscalRiesgoDto ObtenerPerfilFiscalRiesgo(long empresaId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        var perfil = new PerfilFiscalRiesgoDto();
        string? empresa = null, emitidos = null, recibidos = null;

        using (var cmd = new NpgsqlCommand(@"
            SELECT e.rfc, NULLIF(TRIM(e.regimen_fiscal), ''),
                   (SELECT LEFT(c.regimen_fiscal_emisor, 3) FROM cfdi c
                    WHERE c.empresa_id = e.empresa_id AND c.clasificacion IN ('EMITIDO', 'PROPIO')
                      AND c.tipo_cfdi IN ('I', 'E') AND COALESCE(c.regimen_fiscal_emisor, '') <> ''
                    GROUP BY 1 ORDER BY COUNT(*) DESC LIMIT 1),
                   (SELECT LEFT(c.regimen_fiscal_receptor, 3) FROM cfdi c
                    WHERE c.empresa_id = e.empresa_id AND c.clasificacion = 'RECIBIDO'
                      AND c.tipo_cfdi IN ('I', 'E') AND COALESCE(c.regimen_fiscal_receptor, '') <> ''
                    GROUP BY 1 ORDER BY COUNT(*) DESC LIMIT 1)
            FROM empresas e WHERE e.empresa_id = @empresa_id;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            using var dr = cmd.ExecuteReader();
            if (!dr.Read())
            {
                throw new InvalidOperationException($"No existe la empresa {empresaId}.");
            }

            perfil.Rfc = dr.GetString(0).Trim().ToUpperInvariant();
            empresa = dr.IsDBNull(1) ? null : dr.GetString(1)[..Math.Min(3, dr.GetString(1).Length)];
            emitidos = dr.IsDBNull(2) ? null : dr.GetString(2);
            recibidos = dr.IsDBNull(3) ? null : dr.GetString(3);
        }

        perfil.TipoPersona = perfil.Rfc.Length == 13 ? 'F' : 'M';
        (perfil.Regimen, perfil.OrigenRegimen) =
            empresa is not null ? (empresa, "EMPRESA")
            : emitidos is not null ? (emitidos, "EMITIDOS")
            : recibidos is not null ? (recibidos, "RECIBIDOS")
            : ((string?)null, "NINGUNO");

        string? esquema = null;
        if (perfil.Regimen is not null)
        {
            using var cmd = new NpgsqlCommand(
                "SELECT esquema FROM riesgo_regimenes WHERE regimen = @regimen AND tipo_persona = @tipo;", conn);
            cmd.Parameters.AddWithValue("@regimen", perfil.Regimen);
            cmd.Parameters.AddWithValue("@tipo", perfil.TipoPersona.ToString());
            esquema = cmd.ExecuteScalar() as string;
        }

        perfil.Esquema = esquema ?? (perfil.TipoPersona == 'M' ? "DEVENGADO" : "FLUJO");
        return perfil;
    }

    /// <summary>Guarda una evaluación completa (módulos, hallazgos y sus CFDI) en una transacción; devuelve su id.</summary>
    public long GuardarEvaluacionRiesgo(EvaluacionRiesgoDto e)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using NpgsqlTransaction tx = conn.BeginTransaction();

        long evaluacionId;
        using (var cmd = new NpgsqlCommand(@"
            INSERT INTO riesgo_evaluaciones (empresa_id, anio, mes, esquema, regimen, puntaje, penalizacion, semaforo, origen, usuario, duracion_ms)
            VALUES (@empresa_id, @anio, @mes, @esquema, @regimen, @puntaje, @penalizacion, @semaforo, @origen, @usuario, @duracion)
            RETURNING evaluacion_id, fecha;", conn, tx))
        {
            cmd.Parameters.AddWithValue("@empresa_id", e.EmpresaId);
            cmd.Parameters.AddWithValue("@anio", (short)e.Anio);
            cmd.Parameters.AddWithValue("@mes", (short)e.Mes);
            cmd.Parameters.AddWithValue("@esquema", e.Esquema);
            cmd.Parameters.AddWithValue("@regimen", (object?)e.Regimen ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@puntaje", e.Puntaje);
            cmd.Parameters.AddWithValue("@penalizacion", e.Penalizacion);
            cmd.Parameters.AddWithValue("@semaforo", e.Semaforo);
            cmd.Parameters.AddWithValue("@origen", e.Origen);
            cmd.Parameters.AddWithValue("@usuario", (object?)e.Usuario ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@duracion", e.DuracionMs);
            using var dr = cmd.ExecuteReader();
            dr.Read();
            evaluacionId = dr.GetInt64(0);
            e.Fecha = dr.GetDateTime(1);
        }

        foreach (EvaluacionModuloDto m in e.Modulos)
        {
            using var cmd = new NpgsqlCommand(@"
                INSERT INTO riesgo_evaluacion_modulos (evaluacion_id, modulo_id, puntaje, peso)
                VALUES (@id, @modulo, @puntaje, @peso);", conn, tx);
            cmd.Parameters.AddWithValue("@id", evaluacionId);
            cmd.Parameters.AddWithValue("@modulo", m.ModuloId);
            cmd.Parameters.AddWithValue("@puntaje", m.Puntaje);
            cmd.Parameters.AddWithValue("@peso", m.Peso);
            cmd.ExecuteNonQuery();
        }

        foreach (HallazgoRiesgoDto h in e.Hallazgos)
        {
            using (var cmd = new NpgsqlCommand(@"
                INSERT INTO riesgo_hallazgos (evaluacion_id, regla_id, valor, puntos, critico, penalizacion, monto, num_cfdi, mensaje, clave)
                VALUES (@id, @regla, @valor, @puntos, @critico, @penalizacion, @monto, @num, @mensaje, @clave)
                RETURNING hallazgo_id;", conn, tx))
            {
                cmd.Parameters.AddWithValue("@id", evaluacionId);
                cmd.Parameters.AddWithValue("@regla", h.ReglaId);
                cmd.Parameters.AddWithValue("@valor", Math.Round(h.Valor, 6));
                cmd.Parameters.AddWithValue("@puntos", h.Puntos);
                cmd.Parameters.AddWithValue("@critico", h.Critico);
                cmd.Parameters.AddWithValue("@penalizacion", h.Penalizacion);
                cmd.Parameters.AddWithValue("@monto", (object?)h.Monto ?? DBNull.Value);
                cmd.Parameters.AddWithValue("@num", h.NumCfdi);
                cmd.Parameters.AddWithValue("@mensaje", h.Mensaje);
                cmd.Parameters.AddWithValue("@clave", (object?)h.Clave ?? DBNull.Value);
                h.HallazgoId = (long)cmd.ExecuteScalar()!;
            }

            if (h.Cfdi.Count == 0)
            {
                continue;
            }

            using NpgsqlBinaryImporter copia = conn.BeginBinaryImport(
                "COPY riesgo_hallazgo_cfdi (hallazgo_id, uuid, cfdi_id, monto, detalle) FROM STDIN (FORMAT BINARY)");
            foreach (HallazgoCfdiDto c in h.Cfdi)
            {
                copia.StartRow();
                copia.Write(h.HallazgoId, NpgsqlDbType.Bigint);
                copia.Write(c.Uuid, NpgsqlDbType.Varchar);
                if (c.CfdiId is long id) copia.Write(id, NpgsqlDbType.Bigint); else copia.WriteNull();
                if (c.Monto is decimal monto) copia.Write(Math.Round(monto, 2), NpgsqlDbType.Numeric); else copia.WriteNull();
                if (c.Detalle is string detalle) copia.Write(detalle, NpgsqlDbType.Text); else copia.WriteNull();
            }

            copia.Complete();
        }

        tx.Commit();
        e.EvaluacionId = evaluacionId;
        return evaluacionId;
    }

    /// <summary>Última evaluación de la empresa en el mes, con módulos y hallazgos (sin sus CFDI); null si no hay.</summary>
    public EvaluacionRiesgoDto? ObtenerUltimaEvaluacionRiesgo(long empresaId, int anio, int mes)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        EvaluacionRiesgoDto e;

        using (var cmd = new NpgsqlCommand(@"
            SELECT evaluacion_id, esquema, regimen, puntaje, penalizacion, semaforo, origen, usuario, fecha, COALESCE(duracion_ms, 0)
            FROM riesgo_evaluaciones
            WHERE empresa_id = @empresa_id AND anio = @anio AND mes = @mes
            ORDER BY fecha DESC, evaluacion_id DESC LIMIT 1;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            cmd.Parameters.AddWithValue("@anio", (short)anio);
            cmd.Parameters.AddWithValue("@mes", (short)mes);
            using var dr = cmd.ExecuteReader();
            if (!dr.Read())
            {
                return null;
            }

            e = new EvaluacionRiesgoDto
            {
                EvaluacionId = dr.GetInt64(0),
                EmpresaId = empresaId,
                Anio = anio,
                Mes = mes,
                Esquema = dr.GetString(1),
                Regimen = dr.IsDBNull(2) ? null : dr.GetString(2),
                Puntaje = dr.GetDecimal(3),
                Penalizacion = dr.GetDecimal(4),
                Semaforo = dr.GetString(5),
                Origen = dr.GetString(6),
                Usuario = dr.IsDBNull(7) ? null : dr.GetString(7),
                Fecha = dr.GetDateTime(8),
                DuracionMs = dr.GetInt32(9)
            };
        }

        using (var cmd = new NpgsqlCommand(@"
            SELECT m.modulo_id, rm.nombre, m.puntaje, m.peso
            FROM riesgo_evaluacion_modulos m JOIN riesgo_modulos rm ON rm.modulo_id = m.modulo_id
            WHERE m.evaluacion_id = @id ORDER BY m.modulo_id;", conn))
        {
            cmd.Parameters.AddWithValue("@id", e.EvaluacionId);
            using var dr = cmd.ExecuteReader();
            while (dr.Read())
            {
                e.Modulos.Add(new EvaluacionModuloDto
                {
                    ModuloId = dr.GetInt16(0),
                    Nombre = dr.GetString(1),
                    Puntaje = dr.GetDecimal(2),
                    Peso = dr.GetDecimal(3)
                });
            }
        }

        using (var cmd = new NpgsqlCommand(@"
            SELECT h.hallazgo_id, h.regla_id, COALESCE(r.modulo_id, 0), COALESCE(r.nombre, h.regla_id), h.valor, h.puntos,
                   h.critico, h.penalizacion, h.monto, h.num_cfdi, h.mensaje, h.clave
            FROM riesgo_hallazgos h LEFT JOIN riesgo_reglas r ON r.regla_id = h.regla_id
            WHERE h.evaluacion_id = @id
            ORDER BY h.penalizacion DESC, h.puntos DESC, h.regla_id;", conn))
        {
            cmd.Parameters.AddWithValue("@id", e.EvaluacionId);
            using var dr = cmd.ExecuteReader();
            while (dr.Read())
            {
                e.Hallazgos.Add(new HallazgoRiesgoDto
                {
                    HallazgoId = dr.GetInt64(0),
                    ReglaId = dr.GetString(1),
                    ModuloId = dr.GetInt16(2),
                    NombreRegla = dr.GetString(3),
                    Valor = dr.GetDecimal(4),
                    Puntos = dr.GetDecimal(5),
                    Critico = dr.GetBoolean(6),
                    Penalizacion = dr.GetDecimal(7),
                    Monto = dr.IsDBNull(8) ? null : dr.GetDecimal(8),
                    NumCfdi = dr.GetInt32(9),
                    Mensaje = dr.GetString(10),
                    Clave = dr.IsDBNull(11) ? null : dr.GetString(11)
                });
            }
        }

        return e;
    }

    /// <summary>
    /// Por hallazgo: total, base (subtotal menos descuento) e IVA trasladado de sus CFDI completos, en MXN. Sirve para
    /// estimar el ISR, la PTU y el IVA en riesgo. No se usa riesgo_hallazgo_cfdi.monto: según la regla es la base (T01,
    /// T02, T10, T12) o el total (F11). El IVA es el trasladado 002 del XML (sin IEPS ni retenciones); un CFDI sin
    /// impuestos globales guardados toma total menos base. parciales: hallazgos cuyo monto por CFDI es la parte en riesgo
    /// del total (F11: saldo insoluto); ahí todo se toma en proporción monto / total_mxn.
    /// </summary>
    public Dictionary<long, (decimal Monto, decimal Base, decimal Iva)> ObtenerBasesHallazgosRiesgo(IReadOnlyCollection<long> hallazgos,
        IReadOnlyCollection<long>? parciales = null)
    {
        var resultado = new Dictionary<long, (decimal Monto, decimal Base, decimal Iva)>();
        if (hallazgos.Count == 0)
            return resultado;

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            SELECT hc.hallazgo_id,
                   ROUND(COALESCE(SUM(v.total_mxn * p.f), 0), 2),
                   ROUND(COALESCE(SUM(v.base_mxn * p.f), 0), 2),
                   ROUND(COALESCE(SUM(p.f * CASE WHEN i.hay THEN i.iva * CASE WHEN COALESCE(c.moneda, 'MXN') IN ('MXN', '') THEN 1 ELSE COALESCE(c.tipo_cambio, 1) END
                                           ELSE GREATEST(v.total_mxn - v.base_mxn, 0) END), 0), 2)
            FROM riesgo_hallazgo_cfdi hc
            JOIN v_riesgo_cfdi v ON v.cfdi_id = hc.cfdi_id
            JOIN cfdi c ON c.cfdi_id = hc.cfdi_id
            LEFT JOIN LATERAL (
                SELECT COUNT(*) > 0 AS hay,
                       COALESCE(SUM(g.importe) FILTER (WHERE g.tipo = 'TRASLADO' AND g.impuesto = '002'), 0) AS iva
                FROM cfdi_impuestos_globales g
                WHERE g.cfdi_id = hc.cfdi_id) i ON TRUE
            CROSS JOIN LATERAL (
                SELECT CASE WHEN hc.hallazgo_id = ANY(@parciales) AND hc.monto IS NOT NULL AND v.total_mxn > 0
                            THEN ROUND(LEAST(1, GREATEST(0, hc.monto / v.total_mxn)), 10) ELSE 1 END AS f) p
            WHERE hc.hallazgo_id = ANY(@ids)
            GROUP BY hc.hallazgo_id;", conn) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@ids", hallazgos.ToArray());
        cmd.Parameters.AddWithValue("@parciales", (parciales ?? []).ToArray());
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            resultado[dr.GetInt64(0)] = (dr.GetDecimal(1), dr.GetDecimal(2), dr.GetDecimal(3));

        return resultado;
    }

    /// <summary>CFDI de un hallazgo, de mayor a menor monto.</summary>
    public List<HallazgoCfdiDto> ObtenerCfdiHallazgoRiesgo(long hallazgoId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            SELECT uuid, cfdi_id, monto, detalle FROM riesgo_hallazgo_cfdi
            WHERE hallazgo_id = @id ORDER BY monto DESC NULLS LAST, uuid;", conn);
        cmd.Parameters.AddWithValue("@id", hallazgoId);
        using var dr = cmd.ExecuteReader();
        var lista = new List<HallazgoCfdiDto>();
        while (dr.Read())
        {
            lista.Add(new HallazgoCfdiDto
            {
                Uuid = dr.GetString(0),
                CfdiId = dr.IsDBNull(1) ? null : dr.GetInt64(1),
                Monto = dr.IsDBNull(2) ? null : dr.GetDecimal(2),
                Detalle = dr.IsDBNull(3) ? null : dr.GetString(3)
            });
        }

        return lista;
    }

    /// <summary>
    /// Última evaluación de cada empresa en cada mes de los 12 que terminan en anio/mes (para el tablero y su tendencia).
    /// </summary>
    public List<TableroRiesgoDto> ObtenerTableroRiesgo(int anio, int mes)
    {
        int hasta = anio * 12 + mes - 1;
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            SELECT DISTINCT ON (empresa_id, anio, mes) empresa_id, anio, mes, evaluacion_id, puntaje, semaforo, fecha
            FROM riesgo_evaluaciones
            WHERE anio * 12 + mes - 1 BETWEEN @hasta - 11 AND @hasta
            ORDER BY empresa_id, anio, mes, fecha DESC, evaluacion_id DESC;", conn);
        cmd.Parameters.AddWithValue("@hasta", hasta);
        using var dr = cmd.ExecuteReader();
        var lista = new List<TableroRiesgoDto>();
        while (dr.Read())
        {
            lista.Add(new TableroRiesgoDto(dr.GetInt64(0), dr.GetInt16(1), dr.GetInt16(2), dr.GetInt64(3),
                dr.GetDecimal(4), dr.GetString(5), dr.GetDateTime(6)));
        }

        return lista;
    }

    public List<ExcepcionRiesgoDto> ObtenerExcepcionesRiesgo(long empresaId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            SELECT empresa_id, regla_id, uuid, motivo, usuario, fecha FROM riesgo_excepciones
            WHERE empresa_id = @empresa_id ORDER BY regla_id, fecha DESC;", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        using var dr = cmd.ExecuteReader();
        var lista = new List<ExcepcionRiesgoDto>();
        while (dr.Read())
            lista.Add(new ExcepcionRiesgoDto(dr.GetInt64(0), dr.GetString(1), dr.GetString(2), dr.GetString(3), dr.GetString(4), dr.GetDateTime(5)));
        return lista;
    }

    /// <summary>Marca el UUID como justificado para la regla (las reglas comparan en mayúsculas).</summary>
    public void GuardarExcepcionRiesgo(long empresaId, string reglaId, string uuid, string motivo, string usuario)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            INSERT INTO riesgo_excepciones (empresa_id, regla_id, uuid, motivo, usuario)
            VALUES (@empresa_id, @regla, @uuid, @motivo, @usuario)
            ON CONFLICT (empresa_id, regla_id, uuid) DO UPDATE
               SET motivo = EXCLUDED.motivo, usuario = EXCLUDED.usuario, fecha = NOW();", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.AddWithValue("@regla", reglaId);
        cmd.Parameters.AddWithValue("@uuid", uuid.ToUpperInvariant());
        cmd.Parameters.AddWithValue("@motivo", motivo);
        cmd.Parameters.AddWithValue("@usuario", usuario);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Riesgo fiscal", "Justificar hallazgo", $"{reglaId} · UUID {uuid} · {motivo}", empresaId);
    }

    public void BorrarExcepcionRiesgo(long empresaId, string reglaId, string uuid)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            "DELETE FROM riesgo_excepciones WHERE empresa_id = @empresa_id AND regla_id = @regla AND uuid = @uuid;", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.AddWithValue("@regla", reglaId);
        cmd.Parameters.AddWithValue("@uuid", uuid.ToUpperInvariant());
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Riesgo fiscal", "Quitar justificación", $"{reglaId} · UUID {uuid}", empresaId);
    }
}
