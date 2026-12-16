using Npgsql;

namespace CFDIParser.Services;

/// <summary>
/// CFDI entre empresas del mismo grupo: el mismo UUID se registra una vez por empresa
/// (emitido en una, recibido en la otra).
/// </summary>
public partial class PostgreSqlRepository
{
    /// <summary>
    /// Cambia la unicidad del UUID de global a por empresa. Idempotente: crea primero el
    /// índice único (empresa_id, uuid) y luego quita UNIQUE (uuid), en una transacción.
    /// </summary>
    public void AsegurarUuidPorEmpresa()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using NpgsqlTransaction tx = conn.BeginTransaction();

        using var cmd = new NpgsqlCommand(@"
            CREATE UNIQUE INDEX IF NOT EXISTS ux_cfdi_empresa_uuid ON cfdi (empresa_id, uuid);
            CREATE INDEX IF NOT EXISTS ix_cfdi_uuid ON cfdi (uuid);
            ALTER TABLE cfdi DROP CONSTRAINT IF EXISTS cfdi_uuid_key;", conn, tx);

        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    /// <summary>
    /// CFDI registrados en una empresa cuyo emisor o receptor es otra empresa activa
    /// que todavía no lo tiene registrado. Primero ubica a las empresas como persona fiscal y luego busca sus CFDI por
    /// emisor y por receptor: comparar cada CFDI contra todas las empresas tardaba 27 s (el límite es de 30).
    /// </summary>
    public List<(long EmpresaDestinoId, string RutaXml, string Uuid)> ObtenerIntercompaniasPendientes()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            WITH destino AS (
                SELECT e.empresa_id, p.persona_id
                FROM empresas e
                INNER JOIN personas_fiscales p ON UPPER(TRIM(p.rfc)) = UPPER(TRIM(e.rfc))
                WHERE e.activa
            ),
            pares AS (
                SELECT d.empresa_id, c.cfdi_id
                FROM destino d
                INNER JOIN cfdi c ON c.emisor_id = d.persona_id AND c.empresa_id <> d.empresa_id
                WHERE c.receptor_id IS NOT NULL
                UNION
                SELECT d.empresa_id, c.cfdi_id
                FROM destino d
                INNER JOIN cfdi c ON c.receptor_id = d.persona_id AND c.empresa_id <> d.empresa_id
                WHERE c.emisor_id IS NOT NULL
            )
            SELECT DISTINCT ON (destino.empresa_id, UPPER(c.uuid))
                   destino.empresa_id, c.ruta_xml, c.uuid
            FROM pares destino
            INNER JOIN cfdi c ON c.cfdi_id = destino.cfdi_id
            WHERE COALESCE(c.ruta_xml, '') <> ''
              AND NOT EXISTS (
                  SELECT 1 FROM cfdi ya
                  WHERE ya.empresa_id = destino.empresa_id AND UPPER(ya.uuid) = UPPER(c.uuid))
            ORDER BY destino.empresa_id, UPPER(c.uuid), c.cfdi_id;", conn);

        var lista = new List<(long, string, string)>();

        using NpgsqlDataReader dr = cmd.ExecuteReader();

        while (dr.Read())
        {
            lista.Add((dr.GetInt64(0), RutaXmlLocal.Resolver(dr.GetString(1)), dr.GetString(2)));
        }

        return lista;
    }
}
