using CFDIParser.Models;
using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

// CFDI de Retenciones e Información de Pagos: aparte de cfdi para que no entren en los totales de IVA, DIOT ni riesgo.
public partial class PostgreSqlRepository
{
    /// <summary>Tabla de retenciones. Idempotente; se llama al arrancar.</summary>
    public void AsegurarRetenciones()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS retenciones (
                retencion_id BIGSERIAL PRIMARY KEY,
                empresa_id BIGINT NOT NULL REFERENCES empresas (empresa_id) ON DELETE CASCADE,
                uuid TEXT NOT NULL,
                clasificacion TEXT NOT NULL,
                version TEXT NOT NULL DEFAULT '',
                folio TEXT NOT NULL DEFAULT '',
                fecha_expedicion TIMESTAMP NOT NULL,
                fecha_timbrado TIMESTAMP,
                clave TEXT NOT NULL DEFAULT '',
                descripcion TEXT NOT NULL DEFAULT '',
                rfc_emisor TEXT NOT NULL DEFAULT '',
                nombre_emisor TEXT NOT NULL DEFAULT '',
                rfc_receptor TEXT NOT NULL DEFAULT '',
                nombre_receptor TEXT NOT NULL DEFAULT '',
                curp_receptor TEXT NOT NULL DEFAULT '',
                receptor_extranjero BOOLEAN NOT NULL DEFAULT FALSE,
                mes_inicial INTEGER NOT NULL DEFAULT 0,
                mes_final INTEGER NOT NULL DEFAULT 0,
                ejercicio INTEGER NOT NULL DEFAULT 0,
                operacion NUMERIC(18,6) NOT NULL DEFAULT 0,
                gravado NUMERIC(18,6) NOT NULL DEFAULT 0,
                exento NUMERIC(18,6) NOT NULL DEFAULT 0,
                retenido NUMERIC(18,6) NOT NULL DEFAULT 0,
                isr_retenido NUMERIC(18,6) NOT NULL DEFAULT 0,
                iva_retenido NUMERIC(18,6) NOT NULL DEFAULT 0,
                ieps_retenido NUMERIC(18,6) NOT NULL DEFAULT 0,
                complemento TEXT NOT NULL DEFAULT '',
                -- De los metadatos del SAT; vacío = todavía no se descargan.
                estado_sat TEXT NOT NULL DEFAULT '',
                fecha_estado_sat TIMESTAMP,
                fecha_cancelacion TIMESTAMP,
                ruta_xml TEXT NOT NULL DEFAULT '',
                fecha_importacion TIMESTAMP NOT NULL DEFAULT NOW(),
                UNIQUE (empresa_id, uuid)
            );", cn);

        cmd.ExecuteNonQuery();
    }

    /// <summary>UUID (en mayúsculas) de las retenciones de la empresa.</summary>
    public HashSet<string> ObtenerUuidsRetenciones(long empresaId)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("SELECT uuid FROM retenciones WHERE empresa_id = @empresa_id", cn);
        cmd.Parameters.AddWithValue("empresa_id", empresaId);

        using NpgsqlDataReader dr = cmd.ExecuteReader();
        var uuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (dr.Read())
            uuids.Add(dr.GetString(0));
        return uuids;
    }

    public bool ExisteRetencion(long empresaId, string uuid)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM retenciones WHERE empresa_id = @empresa_id AND uuid = @uuid)", cn);
        cmd.Parameters.AddWithValue("empresa_id", empresaId);
        cmd.Parameters.AddWithValue("uuid", uuid.ToUpperInvariant());
        return (bool)cmd.ExecuteScalar()!;
    }

    /// <summary>Registra la retención o rehace sus datos con el XML; el estado del SAT se conserva.</summary>
    public void GuardarRetencion(long empresaId, RetencionDto r)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            INSERT INTO retenciones (
                empresa_id, uuid, clasificacion, version, folio, fecha_expedicion, fecha_timbrado, clave, descripcion,
                rfc_emisor, nombre_emisor, rfc_receptor, nombre_receptor, curp_receptor, receptor_extranjero,
                mes_inicial, mes_final, ejercicio, operacion, gravado, exento, retenido,
                isr_retenido, iva_retenido, ieps_retenido, complemento, ruta_xml)
            VALUES (
                @empresa_id, @uuid, @clasificacion, @version, @folio, @fecha_expedicion, @fecha_timbrado, @clave, @descripcion,
                @rfc_emisor, @nombre_emisor, @rfc_receptor, @nombre_receptor, @curp_receptor, @receptor_extranjero,
                @mes_inicial, @mes_final, @ejercicio, @operacion, @gravado, @exento, @retenido,
                @isr_retenido, @iva_retenido, @ieps_retenido, @complemento, @ruta_xml)
            ON CONFLICT (empresa_id, uuid) DO UPDATE SET
                clasificacion = EXCLUDED.clasificacion, version = EXCLUDED.version, folio = EXCLUDED.folio,
                fecha_expedicion = EXCLUDED.fecha_expedicion, fecha_timbrado = EXCLUDED.fecha_timbrado,
                clave = EXCLUDED.clave, descripcion = EXCLUDED.descripcion,
                rfc_emisor = EXCLUDED.rfc_emisor, nombre_emisor = EXCLUDED.nombre_emisor,
                rfc_receptor = EXCLUDED.rfc_receptor, nombre_receptor = EXCLUDED.nombre_receptor,
                curp_receptor = EXCLUDED.curp_receptor, receptor_extranjero = EXCLUDED.receptor_extranjero,
                mes_inicial = EXCLUDED.mes_inicial, mes_final = EXCLUDED.mes_final, ejercicio = EXCLUDED.ejercicio,
                operacion = EXCLUDED.operacion, gravado = EXCLUDED.gravado, exento = EXCLUDED.exento,
                retenido = EXCLUDED.retenido, isr_retenido = EXCLUDED.isr_retenido, iva_retenido = EXCLUDED.iva_retenido,
                ieps_retenido = EXCLUDED.ieps_retenido, complemento = EXCLUDED.complemento, ruta_xml = EXCLUDED.ruta_xml", cn);

        cmd.Parameters.AddWithValue("empresa_id", empresaId);
        cmd.Parameters.AddWithValue("uuid", r.Uuid);
        cmd.Parameters.AddWithValue("clasificacion", r.Clasificacion);
        cmd.Parameters.AddWithValue("version", r.Version);
        cmd.Parameters.AddWithValue("folio", r.Folio);
        cmd.Parameters.AddWithValue("fecha_expedicion", r.FechaExpedicion);
        cmd.Parameters.Add(new NpgsqlParameter("fecha_timbrado", NpgsqlDbType.Timestamp) { Value = (object?)r.FechaTimbrado ?? DBNull.Value });
        cmd.Parameters.AddWithValue("clave", r.Clave);
        cmd.Parameters.AddWithValue("descripcion", r.Descripcion);
        cmd.Parameters.AddWithValue("rfc_emisor", r.RfcEmisor);
        cmd.Parameters.AddWithValue("nombre_emisor", r.NombreEmisor);
        cmd.Parameters.AddWithValue("rfc_receptor", r.RfcReceptor);
        cmd.Parameters.AddWithValue("nombre_receptor", r.NombreReceptor);
        cmd.Parameters.AddWithValue("curp_receptor", r.CurpReceptor);
        cmd.Parameters.AddWithValue("receptor_extranjero", r.ReceptorExtranjero);
        cmd.Parameters.AddWithValue("mes_inicial", r.MesInicial);
        cmd.Parameters.AddWithValue("mes_final", r.MesFinal);
        cmd.Parameters.AddWithValue("ejercicio", r.Ejercicio);
        cmd.Parameters.AddWithValue("operacion", r.Operacion);
        cmd.Parameters.AddWithValue("gravado", r.Gravado);
        cmd.Parameters.AddWithValue("exento", r.Exento);
        cmd.Parameters.AddWithValue("retenido", r.Retenido);
        cmd.Parameters.AddWithValue("isr_retenido", r.IsrRetenido);
        cmd.Parameters.AddWithValue("iva_retenido", r.IvaRetenido);
        cmd.Parameters.AddWithValue("ieps_retenido", r.IepsRetenido);
        cmd.Parameters.AddWithValue("complemento", r.Complemento);
        cmd.Parameters.AddWithValue("ruta_xml", r.RutaXml);
        cmd.ExecuteNonQuery();
    }

    public List<RetencionDto> ObtenerRetenciones(long empresaId)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT retencion_id, uuid, clasificacion, version, folio, fecha_expedicion, fecha_timbrado, clave, descripcion,
                   rfc_emisor, nombre_emisor, rfc_receptor, nombre_receptor, curp_receptor, receptor_extranjero,
                   mes_inicial, mes_final, ejercicio, operacion, gravado, exento, retenido,
                   isr_retenido, iva_retenido, ieps_retenido, complemento, estado_sat, fecha_cancelacion, ruta_xml
            FROM retenciones
            WHERE empresa_id = @empresa_id
            ORDER BY fecha_expedicion DESC, retencion_id DESC", cn);
        cmd.Parameters.AddWithValue("empresa_id", empresaId);

        using NpgsqlDataReader dr = cmd.ExecuteReader();
        var lista = new List<RetencionDto>();

        while (dr.Read())
        {
            lista.Add(new RetencionDto
            {
                RetencionId = dr.GetInt64(0),
                Uuid = dr.GetString(1),
                Clasificacion = dr.GetString(2),
                Version = dr.GetString(3),
                Folio = dr.GetString(4),
                FechaExpedicion = dr.GetDateTime(5),
                FechaTimbrado = dr.IsDBNull(6) ? null : dr.GetDateTime(6),
                Clave = dr.GetString(7),
                Descripcion = dr.GetString(8),
                RfcEmisor = dr.GetString(9),
                NombreEmisor = dr.GetString(10),
                RfcReceptor = dr.GetString(11),
                NombreReceptor = dr.GetString(12),
                CurpReceptor = dr.GetString(13),
                ReceptorExtranjero = dr.GetBoolean(14),
                MesInicial = dr.GetInt32(15),
                MesFinal = dr.GetInt32(16),
                Ejercicio = dr.GetInt32(17),
                Operacion = dr.GetDecimal(18),
                Gravado = dr.GetDecimal(19),
                Exento = dr.GetDecimal(20),
                Retenido = dr.GetDecimal(21),
                IsrRetenido = dr.GetDecimal(22),
                IvaRetenido = dr.GetDecimal(23),
                IepsRetenido = dr.GetDecimal(24),
                Complemento = dr.GetString(25),
                EstadoSat = dr.GetString(26),
                FechaCancelacion = dr.IsDBNull(27) ? null : dr.GetDateTime(27),
                RutaXml = dr.GetString(28)
            });
        }

        return lista;
    }

    /// <summary>
    /// Pasa a las retenciones el estado de unos metadatos del SAT pedidos en <paramref name="consultado"/>; no pisa
    /// uno más reciente. Regresa cuántas actualizó.
    /// </summary>
    public int AplicarEstadoRetenciones(long empresaId, DateTime consultado,
        IReadOnlyCollection<(string Uuid, string Estado, DateTime? Cancelacion)> estados)
    {
        if (estados.Count == 0)
            return 0;

        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            UPDATE retenciones r
            SET estado_sat = m.estado, fecha_cancelacion = m.cancelacion, fecha_estado_sat = @consultado
            FROM unnest(@uuids, @estados, @cancelaciones) AS m (uuid, estado, cancelacion)
            WHERE r.empresa_id = @empresa_id AND r.uuid = m.uuid
              AND (r.fecha_estado_sat IS NULL OR r.fecha_estado_sat < @consultado)", cn);

        cmd.Parameters.AddWithValue("empresa_id", empresaId);
        cmd.Parameters.Add(new NpgsqlParameter("consultado", NpgsqlDbType.Timestamp) { Value = DateTime.SpecifyKind(consultado, DateTimeKind.Unspecified) });
        cmd.Parameters.AddWithValue("uuids", estados.Select(e => e.Uuid.ToUpperInvariant()).ToArray());
        cmd.Parameters.AddWithValue("estados", estados.Select(e => e.Estado).ToArray());
        cmd.Parameters.Add(new NpgsqlParameter("cancelaciones", NpgsqlDbType.Array | NpgsqlDbType.Timestamp) { Value = estados.Select(e => e.Cancelacion).ToArray() });
        return cmd.ExecuteNonQuery();
    }
}
