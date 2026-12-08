using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

public partial class PostgreSqlRepository
{
    /// <summary>Recibos de nómina emitidos por la empresa con fecha de emisión en [desde, hasta).</summary>
    public List<NominaCfdiDto> ObtenerNominasEmitidas(long empresaId, DateTime desde, DateTime hasta) =>
        ObtenerNominas(empresaId, "EMITIDO", desde, hasta);

    /// <summary>Recibos de nómina que recibió la empresa (como trabajador) con fecha de emisión en [desde, hasta).</summary>
    public List<NominaCfdiDto> ObtenerNominasRecibidas(long empresaId, DateTime desde, DateTime hasta) =>
        ObtenerNominas(empresaId, "RECIBIDO", desde, hasta);

    private List<NominaCfdiDto> ObtenerNominas(long empresaId, string clasificacion, DateTime desde, DateTime hasta)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT cfdi_id, uuid, fecha_emision, COALESCE(estado_sat, ''), COALESCE(ruta_xml, '')
            FROM cfdi
            WHERE empresa_id = @empresa AND clasificacion = @clasificacion AND tipo_cfdi = 'N'
              AND fecha_emision >= @desde AND fecha_emision < @hasta
            ORDER BY fecha_emision;", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("clasificacion", clasificacion);
        cmd.Parameters.AddWithValue("desde", desde);
        cmd.Parameters.AddWithValue("hasta", hasta);

        var lista = new List<NominaCfdiDto>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            lista.Add(new NominaCfdiDto
            {
                CfdiId = dr.GetInt64(0),
                Uuid = dr.GetString(1).ToUpperInvariant(),
                FechaEmision = dr.GetDateTime(2),
                EstadoSat = dr.GetString(3),
                RutaXml = dr.GetString(4)
            });
        }

        return lista;
    }

    /// <summary>Años con recibos de nómina emitidos o recibidos (por fecha de emisión), del más reciente al más antiguo.</summary>
    public List<int> ObtenerAniosNomina(long empresaId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT DISTINCT EXTRACT(YEAR FROM fecha_emision)::int
            FROM cfdi
            WHERE empresa_id = @empresa AND clasificacion IN ('EMITIDO', 'RECIBIDO') AND tipo_cfdi = 'N'
            ORDER BY 1 DESC;", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);

        var anios = new List<int>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            anios.Add(dr.GetInt32(0));
        return anios;
    }

    /// <summary>
    /// Patrones que le timbraron nómina vigente a cada trabajador (por RFC) en el ejercicio, en cualquier empresa de la
    /// bóveda: fecha de pago de la nómina (o de emisión si no se tiene) dentro del año.
    /// </summary>
    public List<PatronNominaDto> ObtenerPatronesNomina(IReadOnlyCollection<string> rfcsTrabajadores, int anio)
    {
        var lista = new List<PatronNominaDto>();
        if (rfcsTrabajadores.Count == 0)
            return lista;

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT UPPER(r.rfc), UPPER(em.rfc), MAX(COALESCE(em.nombre, '')), c.empresa_id
            FROM cfdi c
            JOIN personas_fiscales r ON r.persona_id = c.receptor_id
            JOIN personas_fiscales em ON em.persona_id = c.emisor_id
            WHERE c.clasificacion = 'EMITIDO' AND c.tipo_cfdi = 'N'
              AND UPPER(r.rfc) = ANY(@rfcs)
              AND EXTRACT(YEAR FROM COALESCE(c.fecha_pago_nomina, c.fecha_emision)) = @anio
              AND COALESCE(c.estado_sat, '') NOT ILIKE 'cancel%'
            GROUP BY UPPER(r.rfc), UPPER(em.rfc), c.empresa_id
            ORDER BY 1, 2;", conn);
        cmd.Parameters.AddWithValue("rfcs", rfcsTrabajadores.Select(r => r.ToUpperInvariant()).Distinct().ToArray());
        cmd.Parameters.AddWithValue("anio", anio);

        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            lista.Add(new PatronNominaDto(dr.GetString(0), dr.GetString(1), dr.GetString(2), dr.GetInt64(3)));
        return lista;
    }
}
