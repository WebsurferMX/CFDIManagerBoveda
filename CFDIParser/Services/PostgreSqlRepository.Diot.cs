using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

public partial class PostgreSqlRepository
{
    /// <summary>
    /// CFDI recibidos no cancelados para calcular la DIOT de [desde, hasta): facturas que no son PPD y notas de crédito
    /// emitidas en el periodo, y complementos de pago emitidos desde el inicio del periodo hasta
    /// <paramref name="hastaPagos"/> (el complemento puede llegar meses después del pago; la fecha de pago se lee del XML).
    /// </summary>
    public List<DiotComprobanteDto> ObtenerComprobantesDiot(long empresaId, DateTime desde, DateTime hasta, DateTime hastaPagos)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT c.cfdi_id, c.uuid, c.tipo_cfdi, COALESCE(c.serie, ''), COALESCE(c.folio, ''), c.fecha_emision,
                   emisor.rfc, emisor.nombre, COALESCE(c.metodo_pago, ''), COALESCE(c.moneda, ''), c.tipo_cambio,
                   COALESCE(iva.base, 0), COALESCE(iva.importe, 0), COALESCE(c.ruta_xml, '')
            FROM cfdi c
            INNER JOIN personas_fiscales emisor ON emisor.persona_id = c.emisor_id
            LEFT JOIN LATERAL (
                SELECT SUM(g.base) AS base, SUM(g.importe) AS importe
                FROM cfdi_impuestos_globales g
                WHERE g.cfdi_id = c.cfdi_id AND g.tipo = 'TRASLADO' AND g.impuesto = '002' AND g.tasa = 0.16
            ) iva ON TRUE
            WHERE c.empresa_id = @empresa
              AND c.clasificacion = 'RECIBIDO'
              AND COALESCE(c.estado_sat, '') NOT ILIKE 'cancel%'
              AND (
                    (c.tipo_cfdi = 'I' AND COALESCE(c.metodo_pago, '') <> 'PPD' AND c.fecha_emision >= @desde AND c.fecha_emision < @hasta)
                 OR (c.tipo_cfdi = 'E' AND c.fecha_emision >= @desde AND c.fecha_emision < @hasta)
                 OR (c.tipo_cfdi = 'P' AND c.fecha_emision >= @desde AND c.fecha_emision < @hasta_pagos)
              );", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("desde", desde);
        cmd.Parameters.AddWithValue("hasta", hasta);
        cmd.Parameters.AddWithValue("hasta_pagos", hastaPagos);

        var lista = new List<DiotComprobanteDto>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            lista.Add(new DiotComprobanteDto
            {
                CfdiId = dr.GetInt64(0),
                Uuid = dr.GetString(1).ToUpperInvariant(),
                Tipo = dr.GetString(2).Trim(),
                Serie = dr.GetString(3),
                Folio = dr.GetString(4),
                FechaEmision = dr.GetDateTime(5),
                RfcEmisor = dr.GetString(6).Trim().ToUpperInvariant(),
                NombreEmisor = dr.GetString(7),
                MetodoPago = dr.GetString(8),
                Moneda = dr.GetString(9),
                TipoCambio = dr.IsDBNull(10) ? null : dr.GetDecimal(10),
                Base16 = dr.GetDecimal(11),
                Iva16 = dr.GetDecimal(12),
                RutaXml = dr.GetString(13)
            });
        }

        return lista;
    }

    /// <summary>Tabla del catálogo de proveedores de SINUBE para la DIOT (copia local de la última lectura).</summary>
    public void AsegurarDiot()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS diot_proveedores (
                empresa_id BIGINT NOT NULL,
                rfc TEXT NOT NULL,
                razon_social TEXT NOT NULL DEFAULT '',
                tipo_tercero TEXT NOT NULL DEFAULT '',
                tipo_operacion TEXT NOT NULL DEFAULT '',
                tipo_tercero_sinube TEXT NOT NULL DEFAULT '',
                tipo_operacion_sinube TEXT NOT NULL DEFAULT '',
                actualizado TIMESTAMP NOT NULL DEFAULT NOW(),
                PRIMARY KEY (empresa_id, rfc)
            );
            ALTER TABLE diot_proveedores ADD COLUMN IF NOT EXISTS id_fiscal TEXT NOT NULL DEFAULT '';
            ALTER TABLE diot_proveedores ADD COLUMN IF NOT EXISTS nombre_extranjero TEXT NOT NULL DEFAULT '';
            ALTER TABLE diot_proveedores ADD COLUMN IF NOT EXISTS pais_residencia TEXT NOT NULL DEFAULT '';", conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Reemplaza el catálogo de la empresa con lo leído de SINUBE (todo o nada).</summary>
    public void ReemplazarProveedoresDiot(long empresaId, IEnumerable<DiotProveedorCatalogoDto> proveedores)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var tx = conn.BeginTransaction();

        using (var borrar = new NpgsqlCommand("DELETE FROM diot_proveedores WHERE empresa_id = @empresa;", conn, tx))
        {
            borrar.Parameters.AddWithValue("empresa", empresaId);
            borrar.ExecuteNonQuery();
        }

        using var insertar = new NpgsqlCommand(@"
            INSERT INTO diot_proveedores (empresa_id, rfc, razon_social, tipo_tercero, tipo_operacion,
                                          tipo_tercero_sinube, tipo_operacion_sinube, id_fiscal, nombre_extranjero, pais_residencia, actualizado)
            VALUES (@empresa, @rfc, @razon, @tercero, @operacion, @tercero_sinube, @operacion_sinube, @id_fiscal, @nombre_ext, @pais, NOW())
            ON CONFLICT (empresa_id, rfc) DO NOTHING;", conn, tx);
        var pRfc = insertar.Parameters.Add("rfc", NpgsqlTypes.NpgsqlDbType.Text);
        var pRazon = insertar.Parameters.Add("razon", NpgsqlTypes.NpgsqlDbType.Text);
        var pTercero = insertar.Parameters.Add("tercero", NpgsqlTypes.NpgsqlDbType.Text);
        var pOperacion = insertar.Parameters.Add("operacion", NpgsqlTypes.NpgsqlDbType.Text);
        var pTerceroSinube = insertar.Parameters.Add("tercero_sinube", NpgsqlTypes.NpgsqlDbType.Text);
        var pOperacionSinube = insertar.Parameters.Add("operacion_sinube", NpgsqlTypes.NpgsqlDbType.Text);
        var pIdFiscal = insertar.Parameters.Add("id_fiscal", NpgsqlTypes.NpgsqlDbType.Text);
        var pNombreExt = insertar.Parameters.Add("nombre_ext", NpgsqlTypes.NpgsqlDbType.Text);
        var pPais = insertar.Parameters.Add("pais", NpgsqlTypes.NpgsqlDbType.Text);
        insertar.Parameters.AddWithValue("empresa", empresaId);

        foreach (DiotProveedorCatalogoDto p in proveedores)
        {
            pRfc.Value = p.Rfc;
            pRazon.Value = p.RazonSocial;
            pTercero.Value = p.TipoTercero;
            pOperacion.Value = p.TipoOperacion;
            pTerceroSinube.Value = p.TipoTerceroSinube;
            pOperacionSinube.Value = p.TipoOperacionSinube;
            pIdFiscal.Value = p.IdFiscal;
            pNombreExt.Value = p.NombreExtranjero;
            pPais.Value = p.PaisResidencia;
            insertar.ExecuteNonQuery();
        }

        tx.Commit();
        Bitacora.Registrar(TipoMovimiento.Cambio, "DIOT", "Guardar catálogo de proveedores", empresaId: empresaId);
    }

    public List<DiotProveedorCatalogoDto> ObtenerProveedoresDiot(long empresaId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT rfc, razon_social, tipo_tercero, tipo_operacion, tipo_tercero_sinube, tipo_operacion_sinube, actualizado,
                   id_fiscal, nombre_extranjero, pais_residencia
            FROM diot_proveedores WHERE empresa_id = @empresa ORDER BY razon_social, rfc;", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);

        var lista = new List<DiotProveedorCatalogoDto>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            lista.Add(new DiotProveedorCatalogoDto
            {
                Rfc = dr.GetString(0),
                RazonSocial = dr.GetString(1),
                TipoTercero = dr.GetString(2),
                TipoOperacion = dr.GetString(3),
                TipoTerceroSinube = dr.GetString(4),
                TipoOperacionSinube = dr.GetString(5),
                Actualizado = dr.GetDateTime(6),
                IdFiscal = dr.GetString(7),
                NombreExtranjero = dr.GetString(8),
                PaisResidencia = dr.GetString(9)
            });
        }

        return lista;
    }

    /// <summary>Ruta del XML de facturas recibidas no canceladas, por UUID (las que pagan los complementos del mes).</summary>
    public Dictionary<string, string> ObtenerRutasRecibidosPorUuid(long empresaId, IEnumerable<string> uuids)
    {
        string[] lista = uuids.Select(u => u.Trim().ToUpperInvariant()).Where(u => u.Length > 0).Distinct().ToArray();
        var rutas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (lista.Length == 0)
            return rutas;

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT UPPER(uuid), COALESCE(ruta_xml, '') FROM cfdi
            WHERE empresa_id = @empresa AND clasificacion = 'RECIBIDO' AND UPPER(uuid) = ANY(@uuids)
              AND COALESCE(estado_sat, '') NOT ILIKE 'cancel%';", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("uuids", lista);

        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            rutas.TryAdd(dr.GetString(0), dr.GetString(1));

        return rutas;
    }

    /// <summary>CFDI recibidos por UUID, cancelados incluidos (conciliación DIOT contra las pólizas de SINUBE).</summary>
    public Dictionary<string, DiotCfdiUuidDto> ObtenerRecibidosPorUuid(long empresaId, IEnumerable<string> uuids)
    {
        string[] lista = uuids.Select(u => u.Trim().ToUpperInvariant()).Where(u => u.Length > 0).Distinct().ToArray();
        var resultado = new Dictionary<string, DiotCfdiUuidDto>(StringComparer.OrdinalIgnoreCase);
        if (lista.Length == 0)
            return resultado;

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT UPPER(uuid), COALESCE(tipo_cfdi, ''), COALESCE(metodo_pago, ''), fecha_emision, COALESCE(total, 0),
                   COALESCE(estado_sat, '') ILIKE 'cancel%'
            FROM cfdi
            WHERE empresa_id = @empresa AND clasificacion = 'RECIBIDO' AND UPPER(uuid) = ANY(@uuids);", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("uuids", lista);

        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            resultado.TryAdd(dr.GetString(0), new DiotCfdiUuidDto
            {
                Uuid = dr.GetString(0),
                Tipo = dr.GetString(1),
                MetodoPago = dr.GetString(2),
                FechaEmision = dr.GetDateTime(3),
                Total = dr.GetDecimal(4),
                Cancelado = dr.GetBoolean(5)
            });
        }

        return resultado;
    }

    /// <summary>Metadatos del SAT de CFDI recibidos, por UUID (para los que no tienen XML en la bóveda).</summary>
    public Dictionary<string, DiotMetadatoUuidDto> ObtenerMetadatosRecibidosPorUuid(long empresaId, IEnumerable<string> uuids)
    {
        string[] lista = uuids.Select(u => u.Trim().ToUpperInvariant()).Where(u => u.Length > 0).Distinct().ToArray();
        var resultado = new Dictionary<string, DiotMetadatoUuidDto>(StringComparer.OrdinalIgnoreCase);
        if (lista.Length == 0)
            return resultado;

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT UPPER(uuid), nombre_emisor, fecha_emision, monto, estatus ILIKE 'cancel%', fecha_cancelacion
            FROM sat_metadatos
            WHERE empresa_id = @empresa AND recibido AND UPPER(uuid) = ANY(@uuids);", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("uuids", lista);

        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            resultado.TryAdd(dr.GetString(0), new DiotMetadatoUuidDto
            {
                Uuid = dr.GetString(0),
                NombreEmisor = dr.GetString(1),
                FechaEmision = dr.GetDateTime(2),
                Monto = dr.GetDecimal(3),
                Cancelado = dr.GetBoolean(4),
                FechaCancelacion = dr.IsDBNull(5) ? null : dr.GetDateTime(5)
            });
        }

        return resultado;
    }

    /// <summary>CFDI recibidos (de cualquier tipo) emitidos en [desde, hasta): para saber si la bóveda tiene el mes.</summary>
    public int ContarRecibidos(long empresaId, DateTime desde, DateTime hasta)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT COUNT(*) FROM cfdi
            WHERE empresa_id = @empresa AND clasificacion = 'RECIBIDO' AND fecha_emision >= @desde AND fecha_emision < @hasta;", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("desde", desde);
        cmd.Parameters.AddWithValue("hasta", hasta);
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    /// <summary>CFDI de la bóveda por tipo de comprobante (I, E, N, P, T), emitidos o recibidos, en [desde, hasta).</summary>
    public Dictionary<string, int> ContarBovedaPorTipo(long empresaId, bool emitidos, DateTime desde, DateTime hasta)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT UPPER(TRIM(COALESCE(tipo_cfdi, ''))), COUNT(*) FROM cfdi
            WHERE empresa_id = @empresa AND (clasificacion = @clasificacion OR (tipo_cfdi = 'T' AND emisor_id = receptor_id))
              AND fecha_emision >= @desde AND fecha_emision < @hasta
            GROUP BY 1;", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("clasificacion", emitidos ? "EMITIDO" : "RECIBIDO");
        cmd.Parameters.AddWithValue("desde", desde);
        cmd.Parameters.AddWithValue("hasta", hasta);

        var conteo = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        using var dr = cmd.ExecuteReader();

        while (dr.Read())
        {
            conteo[dr.GetString(0)] = Convert.ToInt32(dr[1]);
        }

        return conteo;
    }
}
