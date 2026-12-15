using CFDIParser.Models;
using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

/// <summary>
/// Impuesto sobre nóminas (entregable 7 del plan de riesgo): tasas, base por estado y mes, y el ISN pagado que se captura.
/// Las consultas que usa el motor reciben la conexión de la evaluación.
/// </summary>
public partial class PostgreSqlRepository
{
    /// <summary>Tasas de isn_tasas con sus tramos.</summary>
    public static List<IsnTasaDto> ObtenerTasasIsn(NpgsqlConnection conn)
    {
        var tasas = new List<IsnTasaDto>();

        using (var cmd = new NpgsqlCommand(@"
            SELECT clave_estado, vigente_desde, vigente_hasta, tipo, tasa, adicional_pct, periodicidad, dia_vencimiento, notas, verificada
            FROM isn_tasas ORDER BY clave_estado, vigente_desde;", conn))
        using (NpgsqlDataReader r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                tasas.Add(new IsnTasaDto
                {
                    ClaveEstado = r.GetString(0),
                    VigenteDesde = r.GetDateTime(1),
                    VigenteHasta = r.IsDBNull(2) ? null : r.GetDateTime(2),
                    Tipo = r.GetString(3),
                    Tasa = r.IsDBNull(4) ? null : r.GetDecimal(4),
                    AdicionalPct = r.GetDecimal(5),
                    Periodicidad = r.GetString(6),
                    DiaVencimiento = r.GetInt16(7),
                    Notas = r.IsDBNull(8) ? null : r.GetString(8),
                    Verificada = r.GetBoolean(9)
                });
            }
        }

        using (var cmd = new NpgsqlCommand(@"
            SELECT clave_estado, vigente_desde, limite_inferior, limite_superior, tasa
            FROM isn_tramos ORDER BY clave_estado, vigente_desde, limite_inferior;", conn))
        using (NpgsqlDataReader r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                string estado = r.GetString(0);
                DateTime desde = r.GetDateTime(1);
                tasas.FirstOrDefault(t => t.ClaveEstado == estado && t.VigenteDesde == desde)?.Tramos
                    .Add(new IsnTramoDto(r.GetDecimal(2), r.IsDBNull(3) ? null : r.GetDecimal(3), r.GetDecimal(4)));
            }
        }

        return tasas;
    }

    /// <summary>Percepciones exentas del ISN por estado ('*' = todos).</summary>
    public static HashSet<(string Estado, string Tipo)> ObtenerExclusionesIsn(NpgsqlConnection conn)
    {
        var exclusiones = new HashSet<(string, string)>();
        using var cmd = new NpgsqlCommand("SELECT clave_estado, tipo_percepcion FROM isn_percepciones_excluidas;", conn);
        using NpgsqlDataReader r = cmd.ExecuteReader();
        while (r.Read())
            exclusiones.Add((r.GetString(0), r.GetString(1)));
        return exclusiones;
    }

    /// <summary>
    /// Percepciones de la nómina que emitió la empresa (vigente) con fecha de pago en [desde, hasta), sumadas por estado del
    /// recibo, lugar de expedición, mes y tipo de percepción. Requiere que PrepararDatosRiesgo haya leído la nómina.
    /// </summary>
    public static List<IsnBaseDto> ObtenerBaseIsn(NpgsqlConnection conn, long empresaId, DateTime desde, DateTime hasta)
    {
        var filas = new List<IsnBaseDto>();
        using var cmd = new NpgsqlCommand(@"
            SELECT NULLIF(UPPER(TRIM(r.clave_ent_fed)), ''), c.lugar_expedicion,
                   EXTRACT(YEAR FROM r.fecha_pago)::int, EXTRACT(MONTH FROM r.fecha_pago)::int,
                   p.tipo_percepcion, SUM(p.gravado + p.exento), COUNT(DISTINCT r.cfdi_id)::int
            FROM nomina_recibos r
            JOIN cfdi c ON c.cfdi_id = r.cfdi_id
            JOIN nomina_percepciones p ON p.cfdi_id = r.cfdi_id
            WHERE c.empresa_id = @empresa_id
              AND c.tipo_cfdi = 'N'
              AND c.clasificacion IN ('EMITIDO', 'PROPIO')
              AND COALESCE(c.estado_sat, '') <> 'Cancelado'
              AND r.fecha_pago >= @desde AND r.fecha_pago < @hasta
            GROUP BY 1, 2, 3, 4, 5;", conn) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.Add(new NpgsqlParameter("@desde", NpgsqlDbType.Date) { Value = desde.Date });
        cmd.Parameters.Add(new NpgsqlParameter("@hasta", NpgsqlDbType.Date) { Value = hasta.Date });

        using NpgsqlDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            filas.Add(new IsnBaseDto(
                r.IsDBNull(0) ? null : r.GetString(0),
                r.IsDBNull(1) ? null : r.GetString(1),
                r.GetInt32(2), r.GetInt32(3), r.GetString(4), r.GetDecimal(5), r.GetInt32(6)));
        }

        return filas;
    }

    /// <summary>ISN pagado capturado con periodo (año·12 + mes) en [desde, hasta).</summary>
    public static List<IsnPagoDto> ObtenerIsnPagos(NpgsqlConnection conn, long empresaId, DateTime desde, DateTime hasta)
    {
        var pagos = new List<IsnPagoDto>();
        using var cmd = new NpgsqlCommand(@"
            SELECT clave_estado, anio, mes, importe, fecha_pago, usuario
            FROM isn_pagos
            WHERE empresa_id = @empresa_id
              AND make_date(anio, mes, 1) >= @desde AND make_date(anio, mes, 1) < @hasta
            ORDER BY anio, mes, clave_estado;", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.Add(new NpgsqlParameter("@desde", NpgsqlDbType.Date) { Value = desde.Date });
        cmd.Parameters.Add(new NpgsqlParameter("@hasta", NpgsqlDbType.Date) { Value = hasta.Date });

        using NpgsqlDataReader r = cmd.ExecuteReader();
        while (r.Read())
        {
            pagos.Add(new IsnPagoDto
            {
                EmpresaId = empresaId,
                ClaveEstado = r.GetString(0),
                Anio = r.GetInt16(1),
                Mes = r.GetInt16(2),
                Importe = r.GetDecimal(3),
                FechaPago = r.IsDBNull(4) ? null : r.GetDateTime(4),
                Usuario = r.IsDBNull(5) ? null : r.GetString(5)
            });
        }

        return pagos;
    }

    /// <summary>Guarda (o sustituye) el ISN pagado de un estado y periodo.</summary>
    public void GuardarIsnPago(IsnPagoDto pago, string? usuario)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            INSERT INTO isn_pagos (empresa_id, clave_estado, anio, mes, importe, fecha_pago, usuario)
            VALUES (@empresa_id, @estado, @anio, @mes, @importe, @fecha, @usuario)
            ON CONFLICT (empresa_id, clave_estado, anio, mes) DO UPDATE
               SET importe = EXCLUDED.importe, fecha_pago = EXCLUDED.fecha_pago, usuario = EXCLUDED.usuario;", conn);
        cmd.Parameters.AddWithValue("@empresa_id", pago.EmpresaId);
        cmd.Parameters.AddWithValue("@estado", pago.ClaveEstado);
        cmd.Parameters.AddWithValue("@anio", (short)pago.Anio);
        cmd.Parameters.AddWithValue("@mes", (short)pago.Mes);
        cmd.Parameters.AddWithValue("@importe", pago.Importe);
        cmd.Parameters.Add(new NpgsqlParameter("@fecha", NpgsqlDbType.Date) { Value = (object?)pago.FechaPago?.Date ?? DBNull.Value });
        cmd.Parameters.Add(new NpgsqlParameter("@usuario", NpgsqlDbType.Varchar) { Value = (object?)usuario ?? DBNull.Value });
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Riesgo fiscal", "Guardar ISN pagado", $"{pago.ClaveEstado} {pago.Anio}-{pago.Mes:00}: {pago.Importe:N2}", pago.EmpresaId);
    }

    public void BorrarIsnPago(long empresaId, string claveEstado, int anio, int mes)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(
            "DELETE FROM isn_pagos WHERE empresa_id = @empresa_id AND clave_estado = @estado AND anio = @anio AND mes = @mes;", conn);
        cmd.Parameters.AddWithValue("@empresa_id", empresaId);
        cmd.Parameters.AddWithValue("@estado", claveEstado);
        cmd.Parameters.AddWithValue("@anio", (short)anio);
        cmd.Parameters.AddWithValue("@mes", (short)mes);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Riesgo fiscal", "Borrar ISN pagado", $"{claveEstado} {anio}-{mes:00}", empresaId);
    }
}
