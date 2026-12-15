using Npgsql;

namespace CFDIParser.Services;

/// <summary>CFDI que una empresa se emitió a sí misma (emisor = receptor), sin revisar.</summary>
public sealed record CfdiPropioDto(
    long CfdiId, long EmpresaId, string Rfc, string RazonSocial, string Tipo, string Serie, string Folio, string Uuid,
    DateTime Fecha, decimal Total, string Moneda, string EstadoSat);

// Facturas a sí misma: casi siempre son un error. Se avisan en Resumen hasta cancelarse o marcarse como revisadas.
// Los traslados propios son normales y no se avisan.
public partial class PostgreSqlRepository
{
    public void AsegurarCfdiPropios()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("""
            ALTER TABLE cfdi ADD COLUMN IF NOT EXISTS propio_revisado_por TEXT;
            CREATE INDEX IF NOT EXISTS ix_cfdi_propios ON cfdi (empresa_id) WHERE emisor_id = receptor_id AND tipo_cfdi <> 'T';
            """, cn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Los vigentes o sin validar que nadie ha revisado, de las empresas indicadas; primero los más recientes.</summary>
    public List<CfdiPropioDto> ObtenerCfdiPropiosPorRevisar(IEnumerable<long> empresas)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("""
            SELECT c.cfdi_id, c.empresa_id, e.rfc, e.razon_social, TRIM(c.tipo_cfdi), COALESCE(c.serie, ''), COALESCE(c.folio, ''),
                   c.uuid, c.fecha_emision, COALESCE(c.total, 0), COALESCE(c.moneda, ''), COALESCE(c.estado_sat, '')
            FROM cfdi c
            JOIN empresas e ON e.empresa_id = c.empresa_id
            WHERE c.emisor_id = c.receptor_id AND c.tipo_cfdi <> 'T'
              AND c.empresa_id = ANY(@empresas)
              AND c.propio_revisado_por IS NULL
              AND LOWER(COALESCE(c.estado_sat, '')) <> 'cancelado'
            ORDER BY c.fecha_emision DESC, c.cfdi_id DESC;
            """, cn);
        cmd.Parameters.AddWithValue("empresas", empresas.ToArray());

        var lista = new List<CfdiPropioDto>();
        using var dr = cmd.ExecuteReader();

        while (dr.Read())
        {
            lista.Add(new CfdiPropioDto(
                dr.GetInt64(0), dr.GetInt64(1), dr.GetString(2), dr.GetString(3), dr.GetString(4), dr.GetString(5), dr.GetString(6),
                dr.GetString(7), dr.GetDateTime(8), dr.GetDecimal(9), dr.GetString(10), dr.GetString(11)));
        }

        return lista;
    }

    /// <summary>Quita el aviso para todos los usuarios. Si alguien más ya lo había revisado no cambia nada.</summary>
    public void MarcarCfdiPropioRevisado(CfdiPropioDto cfdi, string usuario)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(
            "UPDATE cfdi SET propio_revisado_por = @usuario WHERE cfdi_id = @id AND propio_revisado_por IS NULL;", cn);
        cmd.Parameters.AddWithValue("usuario", usuario);
        cmd.Parameters.AddWithValue("id", cfdi.CfdiId);

        if (cmd.ExecuteNonQuery() > 0)
        {
            Bitacora.Registrar(TipoMovimiento.Cambio, "Resumen", "Marcar revisada una factura a sí misma",
                $"{cfdi.Serie} {cfdi.Folio} · {cfdi.Total:N2} {cfdi.Moneda} · {cfdi.Uuid}".Trim(), cfdi.EmpresaId);
        }
    }
}
