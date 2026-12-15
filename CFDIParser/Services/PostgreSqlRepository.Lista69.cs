using CFDIParser.Models;
using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

/// <summary>Lista del artículo 69 CFF (no localizados, créditos firmes, exigibles, cancelados, etc.).</summary>
public partial class PostgreSqlRepository
{
    /// <summary>
    /// Sustituye los supuestos indicados en una sola transacción (cada CSV del SAT es completo para su supuesto);
    /// los demás supuestos se conservan.
    /// </summary>
    public void ReemplazarLista69(IReadOnlyCollection<Lista69RegistroDto> registros, IReadOnlyCollection<string> supuestos, string origen)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using NpgsqlTransaction tx = conn.BeginTransaction();

        using (var borrar = new NpgsqlCommand("DELETE FROM sat_lista69 WHERE supuesto = ANY(@supuestos);", conn, tx))
        {
            borrar.Parameters.AddWithValue("@supuestos", supuestos.ToArray());
            borrar.ExecuteNonQuery();
        }

        var cargas = new Dictionary<string, int>();
        foreach (string supuesto in supuestos)
        {
            using var carga = new NpgsqlCommand(@"
                INSERT INTO sat_lista69_cargas (supuesto, archivo, registros) VALUES (@supuesto, @origen, @registros)
                RETURNING carga_id;", conn, tx);
            carga.Parameters.AddWithValue("@supuesto", supuesto);
            carga.Parameters.AddWithValue("@origen", origen);
            carga.Parameters.AddWithValue("@registros", registros.Count(r => r.Supuesto == supuesto));
            cargas[supuesto] = (int)carga.ExecuteScalar()!;
        }

        using (NpgsqlBinaryImporter copia = conn.BeginBinaryImport(@"
            COPY sat_lista69 (rfc, razon_social, supuesto, fecha_publicacion, monto, carga_id) FROM STDIN (FORMAT BINARY)"))
        {
            foreach (Lista69RegistroDto r in registros)
            {
                copia.StartRow();
                copia.Write(r.Rfc, NpgsqlDbType.Varchar);
                copia.Write(r.RazonSocial, NpgsqlDbType.Text);
                copia.Write(r.Supuesto, NpgsqlDbType.Varchar);
                if (r.FechaPublicacion is DateTime f) copia.Write(f.Date, NpgsqlDbType.Date); else copia.WriteNull();
                if (r.Monto is decimal m) copia.Write(m, NpgsqlDbType.Numeric); else copia.WriteNull();
                copia.Write(cargas[r.Supuesto], NpgsqlDbType.Integer);
            }

            copia.Complete();
        }

        tx.Commit();

        // Medio millón de renglones nuevos: sin estadísticas, el primer cruce del motor puede elegir un plan muy lento.
        using var analizar = new NpgsqlCommand("ANALYZE sat_lista69;", conn);
        analizar.ExecuteNonQuery();
    }

    public Lista69EstadoDto ObtenerEstadoLista69()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        var estado = new Lista69EstadoDto();

        using (var cmd = new NpgsqlCommand("SELECT supuesto, COUNT(*)::int FROM sat_lista69 GROUP BY supuesto;", conn))
        using (var dr = cmd.ExecuteReader())
        {
            while (dr.Read())
            {
                estado.PorSupuesto[dr.GetString(0)] = dr.GetInt32(1);
            }
        }

        using (var cmd = new NpgsqlCommand(@"
            SELECT (SELECT COUNT(DISTINCT rfc)::int FROM sat_lista69), fecha, COALESCE(archivo, '')
            FROM sat_lista69_cargas ORDER BY carga_id DESC LIMIT 1;", conn))
        using (var dr = cmd.ExecuteReader())
        {
            if (dr.Read())
            {
                estado.Rfcs = dr.GetInt32(0);
                estado.FechaCarga = dr.GetDateTime(1);
                estado.Origen = dr.GetString(2);
            }
        }

        return estado;
    }

    /// <summary>Supuestos en los que está un RFC (p. ej. la propia empresa).</summary>
    public List<(string Supuesto, DateTime? Fecha)> ObtenerLista69Rfc(string rfc)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            SELECT supuesto, fecha_publicacion FROM sat_lista69 WHERE rfc = @rfc
            UNION ALL
            SELECT 'ART_49_BIS', fecha_oficio FROM sat_lista49bis WHERE rfc = @rfc;", conn);
        cmd.Parameters.AddWithValue("@rfc", rfc.Trim().ToUpperInvariant());

        var lista = new List<(string, DateTime?)>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            lista.Add((dr.GetString(0), dr.IsDBNull(1) ? null : dr.GetDateTime(1)));
        }

        return lista.OrderBy(x => Lista69Supuestos.Orden(x.Item1)).ToList();
    }

    /// <summary>Proveedores (CFDI recibidos) y clientes (emitidos) de la empresa que están en la lista del Art. 69.</summary>
    public List<Lista69CoincidenciaDto> ObtenerCoincidenciasLista69(long empresaId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        var filas = new Dictionary<(string, string), Lista69CoincidenciaDto>();

        using (var cmd = new NpgsqlCommand(@"
            WITH c AS (
                SELECT v.clasificacion,
                       CASE WHEN v.clasificacion = 'RECIBIDO' THEN v.rfc_emisor ELSE v.rfc_receptor END AS rfc,
                       v.cancelado, CASE WHEN v.tipo_cfdi = 'E' THEN -v.total_mxn ELSE v.total_mxn END AS importe
                FROM v_riesgo_cfdi v
                WHERE v.empresa_id = @empresa_id
                  AND v.clasificacion IN ('RECIBIDO', 'EMITIDO')
                  AND v.tipo_cfdi IN ('I', 'E')
            )
            SELECT c.rfc, c.clasificacion, COUNT(*)::int, COUNT(*) FILTER (WHERE c.cancelado)::int,
                   COALESCE(SUM(c.importe) FILTER (WHERE NOT c.cancelado), 0)
            FROM c
            WHERE c.rfc IN (SELECT rfc FROM sat_lista69 UNION SELECT rfc FROM sat_lista49bis)
            GROUP BY c.rfc, c.clasificacion;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            using var dr = cmd.ExecuteReader();
            while (dr.Read())
            {
                var fila = new Lista69CoincidenciaDto
                {
                    Rfc = dr.GetString(0),
                    Clasificacion = dr.GetString(1),
                    Cfdi = dr.GetInt32(2),
                    Cancelados = dr.GetInt32(3),
                    ImporteNeto = Math.Round(dr.GetDecimal(4), 2)
                };
                filas[(fila.Rfc, fila.Clasificacion)] = fila;
            }
        }

        if (filas.Count == 0)
        {
            return [];
        }

        using (var cmd = new NpgsqlCommand(@"
            SELECT rfc, 'ART_49_BIS', fecha_oficio, razon_social FROM sat_lista49bis WHERE rfc = ANY(@rfcs)
            UNION ALL
            SELECT rfc, supuesto, fecha_publicacion, COALESCE(razon_social, '') FROM sat_lista69 WHERE rfc = ANY(@rfcs);", conn))
        {
            cmd.Parameters.AddWithValue("@rfcs", filas.Keys.Select(k => k.Item1).Distinct().ToArray());
            using var dr = cmd.ExecuteReader();
            while (dr.Read())
            {
                string rfc = dr.GetString(0);
                foreach (Lista69CoincidenciaDto fila in filas.Values.Where(f => f.Rfc == rfc))
                {
                    fila.Supuestos.Add((dr.GetString(1), dr.IsDBNull(2) ? null : dr.GetDateTime(2)));
                    if (fila.Nombre == "")
                    {
                        fila.Nombre = dr.GetString(3);
                    }
                }
            }
        }

        foreach (Lista69CoincidenciaDto fila in filas.Values)
        {
            fila.Supuestos = fila.Supuestos.OrderBy(s => Lista69Supuestos.Orden(s.Supuesto)).ToList();
        }

        return filas.Values
            .OrderBy(f => f.Clasificacion == "RECIBIDO" ? 0 : 1)
            .ThenBy(f => Lista69Supuestos.Orden(f.Supuestos[0].Supuesto))
            .ThenByDescending(f => f.ImporteNeto)
            .ToList();
    }

    /// <summary>Contribuyentes capturados del DOF por el Art. 49 Bis CFF.</summary>
    public List<Lista49BisDto> ObtenerLista49Bis()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            SELECT rfc, razon_social, oficio, fecha_oficio, fecha_efectos, fuente
            FROM sat_lista49bis ORDER BY fecha_oficio DESC NULLS LAST, rfc;", conn);
        using var dr = cmd.ExecuteReader();
        var lista = new List<Lista49BisDto>();
        while (dr.Read())
        {
            lista.Add(new Lista49BisDto
            {
                Rfc = dr.GetString(0),
                RazonSocial = dr.GetString(1),
                Oficio = dr.GetString(2),
                FechaOficio = dr.IsDBNull(3) ? null : dr.GetDateTime(3),
                FechaEfectos = dr.IsDBNull(4) ? null : dr.GetDateTime(4),
                Fuente = dr.GetString(5)
            });
        }

        return lista;
    }

    /// <summary>Alta o corrección de un contribuyente del Art. 49 Bis.</summary>
    public void GuardarLista49Bis(Lista49BisDto d, string? usuario)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            INSERT INTO sat_lista49bis (rfc, razon_social, oficio, fecha_oficio, fecha_efectos, fuente, usuario)
            VALUES (@rfc, @razon, @oficio, @fo, @fe, @fuente, @usuario)
            ON CONFLICT (rfc) DO UPDATE SET razon_social = EXCLUDED.razon_social, oficio = EXCLUDED.oficio,
                fecha_oficio = EXCLUDED.fecha_oficio, fecha_efectos = EXCLUDED.fecha_efectos,
                fuente = EXCLUDED.fuente, usuario = EXCLUDED.usuario, fecha_captura = NOW();", conn);
        cmd.Parameters.AddWithValue("@rfc", d.Rfc.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("@razon", d.RazonSocial.Trim());
        cmd.Parameters.AddWithValue("@oficio", d.Oficio.Trim());
        cmd.Parameters.Add(new NpgsqlParameter("@fo", NpgsqlTypes.NpgsqlDbType.Date) { Value = (object?)d.FechaOficio?.Date ?? DBNull.Value });
        cmd.Parameters.Add(new NpgsqlParameter("@fe", NpgsqlTypes.NpgsqlDbType.Date) { Value = (object?)d.FechaEfectos?.Date ?? DBNull.Value });
        cmd.Parameters.AddWithValue("@fuente", d.Fuente.Trim());
        cmd.Parameters.AddWithValue("@usuario", (object?)usuario ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "EFOS / EDOS", "Guardar en lista 49 Bis", $"{d.Rfc} {d.RazonSocial}", 0);
    }

    public void BorrarLista49Bis(string rfc)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand("DELETE FROM sat_lista49bis WHERE rfc = @rfc;", conn);
        cmd.Parameters.AddWithValue("@rfc", rfc);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "EFOS / EDOS", "Quitar de lista 49 Bis", rfc, 0);
    }
}
