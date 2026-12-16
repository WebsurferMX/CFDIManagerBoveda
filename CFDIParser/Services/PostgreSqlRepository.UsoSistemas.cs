using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

/// <summary>Con qué sistemas externos trabaja una empresa.</summary>
public sealed record UsoSistemas(bool Sinube, bool NominaX);

public enum SistemaExterno { Sinube, NominaX }

public partial class PostgreSqlRepository
{
    /// <summary>
    /// Columnas empresas.usa_sinube y usa_nominax. Las empresas sin definir (NULL) toman el valor de lo que ya tienen:
    /// SINUBE, si hay contraseña guardada (salvo que la prueba la haya rechazado y nunca se haya subido nada);
    /// NominaX, si hay nombre capturado o catálogo de trabajadores. Idempotente; va después de AsegurarSinube y AsegurarNominaX.
    /// </summary>
    public void AsegurarUsoSistemas()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            ALTER TABLE empresas ADD COLUMN IF NOT EXISTS usa_sinube BOOLEAN;
            ALTER TABLE empresas ADD COLUMN IF NOT EXISTS usa_nominax BOOLEAN;

            UPDATE empresas e
            SET usa_sinube = EXISTS (
                SELECT 1 FROM empresas_sinube s
                WHERE s.empresa_id = e.empresa_id
                  AND COALESCE(s.password, '') <> ''
                  AND NOT (COALESCE(s.resultado_prueba, '') LIKE 'ERROR%'
                           AND s.resultado_prueba NOT LIKE '%No se pudo comunicar%'
                           AND NOT EXISTS (SELECT 1 FROM sinube_envios v
                                           WHERE v.empresa_id = e.empresa_id AND v.estatus IN ('OK', 'EXISTE'))))
            WHERE usa_sinube IS NULL;

            UPDATE empresas e
            SET usa_nominax = EXISTS (SELECT 1 FROM nominax_empresas n WHERE n.rfc_patron = e.rfc)
                           OR EXISTS (SELECT 1 FROM nomina_empleados t WHERE t.rfc_patron = e.rfc)
            WHERE usa_nominax IS NULL;", conn);

        cmd.ExecuteNonQuery();
    }

    public Dictionary<long, UsoSistemas> ObtenerUsoSistemas()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(
            "SELECT empresa_id, COALESCE(usa_sinube, FALSE), COALESCE(usa_nominax, FALSE) FROM empresas;", conn);

        var usos = new Dictionary<long, UsoSistemas>();

        using NpgsqlDataReader dr = cmd.ExecuteReader();

        while (dr.Read())
            usos[dr.GetInt64(0)] = new UsoSistemas(dr.GetBoolean(1), dr.GetBoolean(2));

        return usos;
    }

    public UsoSistemas ObtenerUsoSistemas(long empresaId) =>
        ObtenerUsoSistemas().GetValueOrDefault(empresaId) ?? new UsoSistemas(false, false);

    /// <summary>Los accesos guardados no se borran al desmarcar: al volver a marcar siguen ahí.</summary>
    public void GuardarUsoSistema(long empresaId, SistemaExterno sistema, bool usa)
    {
        string columna = sistema == SistemaExterno.Sinube ? "usa_sinube" : "usa_nominax";

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand($"UPDATE empresas SET {columna} = @usa WHERE empresa_id = @empresa_id;", conn);
        cmd.Parameters.AddWithValue("usa", usa);
        cmd.Parameters.AddWithValue("empresa_id", empresaId);

        if (cmd.ExecuteNonQuery() == 0)
            throw new InvalidOperationException("La empresa ya no existe.");

        string nombre = sistema == SistemaExterno.Sinube ? "SINUBE" : "NominaX";
        Bitacora.Registrar(TipoMovimiento.Cambio, nombre, $"{(usa ? "Marcar" : "Desmarcar")} uso de {nombre}", usa ? "Sí lo usa" : "No lo usa", empresaId);
    }
}
