using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

/// <summary>Renglón de la bitácora de movimientos.</summary>
public sealed class MovimientoDto
{
    public long MovimientoId { get; set; }
    public DateTime Fecha { get; set; }
    public long? UsuarioId { get; set; }
    public string Usuario { get; set; } = "";
    public string Equipo { get; set; } = "";
    public long? EmpresaId { get; set; }
    public string Rfc { get; set; } = "";
    public string Tipo { get; set; } = "";
    public string Modulo { get; set; } = "";
    public string Accion { get; set; } = "";
    public string Detalle { get; set; } = "";
    public bool Correcto { get; set; } = true;
    public string Error { get; set; } = "";
}

/// <summary>Filtro de la pantalla; las fechas son días completos y los textos vacíos no filtran.</summary>
public sealed record FiltroMovimientos(DateTime Desde, DateTime Hasta, string Usuario = "", string Tipo = "", string Texto = "", bool SoloErrores = false);

public sealed record ResumenMovimientos(int Total, int Salidas, int Usuarios, int Errores);

// Bitácora de movimientos: solo se agrega y se consulta; no hay método para cambiar ni borrar renglones.
// Guarda nombre de usuario y RFC como texto, para que sigan ahí aunque el usuario o la empresa se eliminen.
public partial class PostgreSqlRepository
{
    public void AsegurarBitacora()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("""
            CREATE TABLE IF NOT EXISTS bitacora_movimientos (
                movimiento_id BIGSERIAL PRIMARY KEY,
                fecha TIMESTAMP NOT NULL DEFAULT NOW(),
                usuario_id BIGINT,
                usuario TEXT NOT NULL,
                equipo TEXT NOT NULL DEFAULT '',
                empresa_id BIGINT,
                rfc TEXT NOT NULL DEFAULT '',
                tipo TEXT NOT NULL,
                modulo TEXT NOT NULL,
                accion TEXT NOT NULL,
                detalle TEXT NOT NULL DEFAULT '',
                correcto BOOLEAN NOT NULL DEFAULT TRUE,
                error TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS ix_bitacora_movimientos_fecha ON bitacora_movimientos (fecha DESC);
            CREATE INDEX IF NOT EXISTS ix_bitacora_movimientos_usuario ON bitacora_movimientos (usuario, fecha DESC);
            """, cn);
        cmd.ExecuteNonQuery();
    }

    public void AgregarMovimiento(MovimientoDto m)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("""
            INSERT INTO bitacora_movimientos (usuario_id, usuario, equipo, empresa_id, rfc, tipo, modulo, accion, detalle, correcto, error)
            VALUES (@usuario_id, @usuario, @equipo, @empresa_id,
                    COALESCE((SELECT rfc FROM empresas WHERE empresa_id = @empresa_id), ''),
                    @tipo, @modulo, @accion, @detalle, @correcto, @error);
            """, cn);

        cmd.Parameters.Add(new NpgsqlParameter("usuario_id", NpgsqlDbType.Bigint) { Value = (object?)m.UsuarioId ?? DBNull.Value });
        cmd.Parameters.AddWithValue("usuario", m.Usuario);
        cmd.Parameters.AddWithValue("equipo", m.Equipo);
        cmd.Parameters.Add(new NpgsqlParameter("empresa_id", NpgsqlDbType.Bigint) { Value = (object?)m.EmpresaId ?? DBNull.Value });
        cmd.Parameters.AddWithValue("tipo", m.Tipo);
        cmd.Parameters.AddWithValue("modulo", m.Modulo);
        cmd.Parameters.AddWithValue("accion", m.Accion);
        // PostgreSQL no acepta el carácter nulo en texto (puede venir en la respuesta de un portal).
        cmd.Parameters.AddWithValue("detalle", m.Detalle.Replace("\0", ""));
        cmd.Parameters.AddWithValue("correcto", m.Correcto);
        cmd.Parameters.AddWithValue("error", m.Error.Replace("\0", ""));
        cmd.ExecuteNonQuery();
    }

    private const string FiltroBitacora = """
        WHERE fecha >= @desde AND fecha < @hasta
          AND (@usuario = '' OR usuario = @usuario)
          AND (@tipo = '' OR tipo = @tipo)
          AND (NOT @solo_errores OR NOT correcto)
          AND (@texto = '' OR CONCAT_WS(' ', usuario, rfc, modulo, accion, detalle, error, equipo) ILIKE @texto)
        """;

    private static void AgregarFiltroBitacora(NpgsqlCommand cmd, FiltroMovimientos f)
    {
        string texto = f.Texto.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        cmd.Parameters.AddWithValue("desde", f.Desde.Date);
        cmd.Parameters.AddWithValue("hasta", f.Hasta.Date.AddDays(1));
        cmd.Parameters.AddWithValue("usuario", f.Usuario);
        cmd.Parameters.AddWithValue("tipo", f.Tipo);
        cmd.Parameters.AddWithValue("solo_errores", f.SoloErrores);
        cmd.Parameters.AddWithValue("texto", texto == "" ? "" : $"%{texto}%");
    }

    /// <summary>Movimientos del más reciente al más antiguo; antesDe es el último id ya mostrado (0 = desde el primero).</summary>
    public List<MovimientoDto> ObtenerMovimientos(FiltroMovimientos filtro, int limite, long antesDe = 0)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand($"""
            SELECT movimiento_id, fecha, usuario_id, usuario, equipo, empresa_id, rfc, tipo, modulo, accion, detalle, correcto, error
            FROM bitacora_movimientos
            {FiltroBitacora}
              AND (@antes_de = 0 OR movimiento_id < @antes_de)
            ORDER BY movimiento_id DESC
            LIMIT @limite;
            """, cn);
        AgregarFiltroBitacora(cmd, filtro);
        cmd.Parameters.AddWithValue("antes_de", antesDe);
        cmd.Parameters.AddWithValue("limite", limite);

        using var dr = cmd.ExecuteReader();
        var lista = new List<MovimientoDto>();

        while (dr.Read())
        {
            lista.Add(new MovimientoDto
            {
                MovimientoId = dr.GetInt64(0),
                Fecha = dr.GetDateTime(1),
                UsuarioId = dr.IsDBNull(2) ? null : dr.GetInt64(2),
                Usuario = dr.GetString(3),
                Equipo = dr.GetString(4),
                EmpresaId = dr.IsDBNull(5) ? null : dr.GetInt64(5),
                Rfc = dr.GetString(6),
                Tipo = dr.GetString(7),
                Modulo = dr.GetString(8),
                Accion = dr.GetString(9),
                Detalle = dr.GetString(10),
                Correcto = dr.GetBoolean(11),
                Error = dr.GetString(12)
            });
        }

        return lista;
    }

    public ResumenMovimientos ObtenerResumenMovimientos(FiltroMovimientos filtro)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand($"""
            SELECT COUNT(*)::int, (COUNT(*) FILTER (WHERE tipo = 'SALIDA'))::int,
                   COUNT(DISTINCT usuario_id)::int, (COUNT(*) FILTER (WHERE NOT correcto))::int
            FROM bitacora_movimientos
            {FiltroBitacora};
            """, cn);
        AgregarFiltroBitacora(cmd, filtro);

        using var dr = cmd.ExecuteReader();
        dr.Read();
        return new ResumenMovimientos(dr.GetInt32(0), dr.GetInt32(1), dr.GetInt32(2), dr.GetInt32(3));
    }

    /// <summary>Nombres que aparecen en la bitácora, también los de usuarios ya eliminados.</summary>
    public List<string> ObtenerUsuariosBitacora()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("SELECT DISTINCT usuario FROM bitacora_movimientos ORDER BY usuario;", cn);
        using var dr = cmd.ExecuteReader();
        var lista = new List<string>();
        while (dr.Read()) lista.Add(dr.GetString(0));
        return lista;
    }
}
