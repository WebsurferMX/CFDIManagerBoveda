using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

public partial class PostgreSqlRepository
{
    /// <summary>Cuenta de NominaX (una sola fila) y el nombre de cada empresa en NominaX.</summary>
    public void AsegurarNominaX()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS nominax_cuenta (
                id INT PRIMARY KEY DEFAULT 1 CHECK (id = 1),
                usuario VARCHAR(200) NOT NULL DEFAULT '',
                password TEXT NOT NULL DEFAULT '',
                actualizado TIMESTAMP NOT NULL DEFAULT NOW()
            );
            CREATE TABLE IF NOT EXISTS nominax_empresas (
                rfc_patron VARCHAR(13) PRIMARY KEY,
                nombre_nominax VARCHAR(300) NOT NULL,
                actualizado TIMESTAMP NOT NULL DEFAULT NOW()
            );", conn);
        cmd.ExecuteNonQuery();
    }

    public NominaXCuentaDto? ObtenerCuentaNominaX()
    {
        AsegurarNominaX();
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand("SELECT usuario, password FROM nominax_cuenta WHERE id = 1", conn);
        using NpgsqlDataReader r = cmd.ExecuteReader();
        return r.Read() ? new NominaXCuentaDto { Usuario = r.GetString(0), Password = r.GetString(1) } : null;
    }

    public void GuardarCuentaNominaX(NominaXCuentaDto cuenta)
    {
        AsegurarNominaX();
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            INSERT INTO nominax_cuenta (id, usuario, password, actualizado) VALUES (1, @usuario, @password, NOW())
            ON CONFLICT (id) DO UPDATE SET usuario = EXCLUDED.usuario, password = EXCLUDED.password, actualizado = NOW();", conn);
        cmd.Parameters.AddWithValue("usuario", cuenta.Usuario.Trim());
        cmd.Parameters.AddWithValue("password", cuenta.Password);
        cmd.ExecuteNonQuery();
    }

    public string? ObtenerNombreEmpresaNominaX(string rfcPatron)
    {
        AsegurarNominaX();
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand("SELECT nombre_nominax FROM nominax_empresas WHERE rfc_patron = @rfc", conn);
        cmd.Parameters.AddWithValue("rfc", rfcPatron.Trim().ToUpperInvariant());
        return cmd.ExecuteScalar() as string;
    }

    public void GuardarNombreEmpresaNominaX(string rfcPatron, string nombre)
    {
        AsegurarNominaX();
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand(@"
            INSERT INTO nominax_empresas (rfc_patron, nombre_nominax, actualizado) VALUES (@rfc, @nombre, NOW())
            ON CONFLICT (rfc_patron) DO UPDATE SET nombre_nominax = EXCLUDED.nombre_nominax, actualizado = NOW();", conn);
        cmd.Parameters.AddWithValue("rfc", rfcPatron.Trim().ToUpperInvariant());
        cmd.Parameters.AddWithValue("nombre", nombre.Trim());
        cmd.ExecuteNonQuery();
    }

    public void BorrarNombreEmpresaNominaX(string rfcPatron)
    {
        AsegurarNominaX();
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using var cmd = new NpgsqlCommand("DELETE FROM nominax_empresas WHERE rfc_patron = @rfc", conn);
        cmd.Parameters.AddWithValue("rfc", rfcPatron.Trim().ToUpperInvariant());
        cmd.ExecuteNonQuery();
    }
}
