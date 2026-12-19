using Npgsql;

namespace CFDIParser.Services;

/// <summary>Vencimientos y archivos guardados de la e.firma y del CSD de una empresa (rutas como las guarda empresas_sat).</summary>
public sealed record CertificadosIntranet(
    DateTime? EfirmaVence, DateTime? CsdVence, string? RutaCer, string? RutaKey, string? CsdRutaCer, string? CsdRutaKey);

// Consultas para el resumen que muestra la CGA Intranet (ResumenIntranetService).
public partial class PostgreSqlRepository
{
    /// <summary>Vencimiento y rutas de la e.firma y del CSD de cada empresa, en una sola consulta.</summary>
    public Dictionary<long, CertificadosIntranet> ObtenerCertificadosIntranet(IReadOnlyCollection<long> empresaIds)
    {
        var resultado = new Dictionary<long, CertificadosIntranet>();
        if (empresaIds.Count == 0)
            return resultado;

        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(
            """
            SELECT empresa_id, fecha_vencimiento, csd_vencimiento, ruta_cer, ruta_key, csd_ruta_cer, csd_ruta_key
            FROM empresas_sat WHERE empresa_id = ANY(@ids)
            """, cn);
        cmd.Parameters.AddWithValue("ids", empresaIds.ToArray());

        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            resultado[dr.GetInt64(0)] = new CertificadosIntranet(
                Fecha(dr.GetValue(1)), Fecha(dr.GetValue(2)),
                dr.GetValue(3) as string, dr.GetValue(4) as string, dr.GetValue(5) as string, dr.GetValue(6) as string);
        }

        return resultado;

        static DateTime? Fecha(object valor) => valor switch
        {
            DateOnly d => d.ToDateTime(TimeOnly.MinValue),
            DateTime dt => dt,
            _ => null
        };
    }
}
