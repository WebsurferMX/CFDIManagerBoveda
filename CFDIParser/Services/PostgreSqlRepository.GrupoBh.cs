using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

/// <summary>Renglón del historial de cargas de Grupo BH.</summary>
public sealed record CorridaGrupoBhDto(long CorridaId, DateTime Inicio, DateTime? Fin, string Origen, string Estado);

/// <summary>Historial de la carga automática a SINUBE de Grupo BH (la tabla la crea AsegurarSinube).</summary>
public partial class PostgreSqlRepository
{
    public long IniciarCorridaGrupoBh(string origen)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(
            "INSERT INTO grupo_bh_corridas (origen, estado) VALUES (@origen, 'En curso') RETURNING corrida_id;", cn);

        cmd.Parameters.AddWithValue("origen", origen);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>Guarda el avance; con <paramref name="terminada"/> pone también la hora de fin.</summary>
    public void GuardarCorridaGrupoBh(long corridaId, string estado, string reporteJson, bool terminada)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("""
            UPDATE grupo_bh_corridas
            SET estado = @estado, reporte = @reporte, fin = CASE WHEN @terminada THEN NOW()::timestamp END
            WHERE corrida_id = @id;
            """, cn);

        cmd.Parameters.AddWithValue("id", corridaId);
        cmd.Parameters.AddWithValue("estado", estado);
        cmd.Parameters.AddWithValue("reporte", NpgsqlDbType.Jsonb, reporteJson);
        cmd.Parameters.AddWithValue("terminada", terminada);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Las que quedaron a medias porque el servicio se detuvo.</summary>
    public void CerrarCorridasGrupoBhInterrumpidas()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(
            "UPDATE grupo_bh_corridas SET estado = 'Interrumpida', fin = NOW() WHERE fin IS NULL;", cn);

        cmd.ExecuteNonQuery();
    }

    public List<CorridaGrupoBhDto> ObtenerCorridasGrupoBh(int limite)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("""
            SELECT corrida_id, inicio, fin, origen, estado FROM grupo_bh_corridas ORDER BY corrida_id DESC LIMIT @limite;
            """, cn);

        cmd.Parameters.AddWithValue("limite", limite);

        var corridas = new List<CorridaGrupoBhDto>();

        using var dr = cmd.ExecuteReader();

        while (dr.Read())
            corridas.Add(new CorridaGrupoBhDto(dr.GetInt64(0), dr.GetDateTime(1), dr.IsDBNull(2) ? null : dr.GetDateTime(2), dr.GetString(3), dr.GetString(4)));

        return corridas;
    }

    public string? ObtenerReporteGrupoBh(long corridaId)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("SELECT reporte::text FROM grupo_bh_corridas WHERE corrida_id = @id;", cn);
        cmd.Parameters.AddWithValue("id", corridaId);
        return cmd.ExecuteScalar() as string;
    }
}
