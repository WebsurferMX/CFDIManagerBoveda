using Npgsql;

namespace CFDIParser.Services;

// Consultas para el resumen que muestra la CGA Intranet (ResumenIntranetService).
public partial class PostgreSqlRepository
{
    /// <summary>Vencimiento de la e.firma y del CSD de cada empresa, en una sola consulta.</summary>
    public Dictionary<long, (DateTime? Efirma, DateTime? Csd)> ObtenerVencimientosCertificados(IReadOnlyCollection<long> empresaIds)
    {
        var resultado = new Dictionary<long, (DateTime?, DateTime?)>();
        if (empresaIds.Count == 0)
            return resultado;

        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(
            "SELECT empresa_id, fecha_vencimiento, csd_vencimiento FROM empresas_sat WHERE empresa_id = ANY(@ids)", cn);
        cmd.Parameters.AddWithValue("ids", empresaIds.ToArray());

        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            resultado[dr.GetInt64(0)] = (Fecha(dr.GetValue(1)), Fecha(dr.GetValue(2)));

        return resultado;

        static DateTime? Fecha(object valor) => valor switch
        {
            DateOnly d => d.ToDateTime(TimeOnly.MinValue),
            DateTime dt => dt,
            _ => null
        };
    }
}
