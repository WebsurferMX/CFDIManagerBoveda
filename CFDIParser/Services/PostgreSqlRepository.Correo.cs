using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

// Configuración del servidor SMTP (la del sistema y la de cada usuario) y bitácora de correos enviados
// (CorreoService en la web).
public partial class PostgreSqlRepository
{
    /// <summary>Tablas de correo. Idempotente; se llama al arrancar.</summary>
    public void AsegurarCorreo()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS configuracion_correo (
                configuracion_id INTEGER PRIMARY KEY DEFAULT 1 CHECK (configuracion_id = 1),
                servidor TEXT NOT NULL DEFAULT '',
                puerto INTEGER NOT NULL DEFAULT 587,
                seguridad TEXT NOT NULL DEFAULT 'AUTO',
                usuario TEXT NOT NULL DEFAULT '',
                password TEXT,
                remitente_email TEXT NOT NULL DEFAULT '',
                remitente_nombre TEXT NOT NULL DEFAULT 'CFDI Manager',
                url_aplicacion TEXT NOT NULL DEFAULT '',
                habilitado BOOLEAN NOT NULL DEFAULT FALSE,
                fecha_actualizacion TIMESTAMP NOT NULL DEFAULT NOW()
            );

            CREATE TABLE IF NOT EXISTS correos_enviados (
                correo_id BIGSERIAL PRIMARY KEY,
                fecha TIMESTAMP NOT NULL DEFAULT NOW(),
                tipo TEXT NOT NULL,
                destinatarios TEXT NOT NULL,
                asunto TEXT NOT NULL,
                adjuntos TEXT NOT NULL DEFAULT '',
                enviado BOOLEAN NOT NULL,
                error TEXT NOT NULL DEFAULT '',
                enviado_por TEXT NOT NULL DEFAULT '',
                empresa_id BIGINT
            );

            CREATE INDEX IF NOT EXISTS ix_correos_enviados_fecha ON correos_enviados (fecha DESC);

            -- Cuenta con la que envía cada usuario; sin fila (o deshabilitada) usa la del sistema.
            CREATE TABLE IF NOT EXISTS usuario_correo (
                usuario_id BIGINT PRIMARY KEY REFERENCES usuarios (usuario_id) ON DELETE CASCADE,
                servidor TEXT NOT NULL DEFAULT '',
                puerto INTEGER NOT NULL DEFAULT 587,
                seguridad TEXT NOT NULL DEFAULT 'AUTO',
                usuario TEXT NOT NULL DEFAULT '',
                password TEXT,
                remitente_email TEXT NOT NULL DEFAULT '',
                remitente_nombre TEXT NOT NULL DEFAULT '',
                habilitado BOOLEAN NOT NULL DEFAULT FALSE,
                mensaje_html TEXT NOT NULL DEFAULT '',
                copia TEXT NOT NULL DEFAULT '',
                firma_html TEXT NOT NULL DEFAULT '',
                fecha_actualizacion TIMESTAMP NOT NULL DEFAULT NOW()
            );

            ALTER TABLE correos_enviados ADD COLUMN IF NOT EXISTS usuario_id BIGINT;
            ALTER TABLE correos_enviados ADD COLUMN IF NOT EXISTS remitente TEXT NOT NULL DEFAULT '';
            CREATE INDEX IF NOT EXISTS ix_correos_enviados_usuario ON correos_enviados (usuario_id, fecha DESC);

            -- Microsoft 365 sin contraseña (OAuth): autenticacion = 'M365' y el refresh token cifrado.
            ALTER TABLE configuracion_correo ADD COLUMN IF NOT EXISTS autenticacion TEXT NOT NULL DEFAULT 'PASSWORD';
            ALTER TABLE configuracion_correo ADD COLUMN IF NOT EXISTS oauth_token TEXT;
            ALTER TABLE usuario_correo ADD COLUMN IF NOT EXISTS autenticacion TEXT NOT NULL DEFAULT 'PASSWORD';
            ALTER TABLE usuario_correo ADD COLUMN IF NOT EXISTS oauth_token TEXT;", cn);

        cmd.ExecuteNonQuery();
    }

    public ConfiguracionCorreoDto ObtenerConfiguracionCorreo()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("SELECT * FROM configuracion_correo WHERE configuracion_id = 1", cn);
        using var dr = cmd.ExecuteReader();

        if (!dr.Read())
            return new ConfiguracionCorreoDto();

        return new ConfiguracionCorreoDto
        {
            Servidor = dr["servidor"].ToString() ?? "",
            Puerto = Convert.ToInt32(dr["puerto"]),
            Seguridad = dr["seguridad"].ToString() ?? "AUTO",
            Usuario = dr["usuario"].ToString() ?? "",
            Password = dr["password"] as string,
            RemitenteEmail = dr["remitente_email"].ToString() ?? "",
            RemitenteNombre = dr["remitente_nombre"].ToString() ?? "",
            UrlAplicacion = dr["url_aplicacion"].ToString() ?? "",
            Habilitado = Convert.ToBoolean(dr["habilitado"]),
            Autenticacion = dr["autenticacion"].ToString() ?? "PASSWORD",
            OAuthToken = dr["oauth_token"] as string,
            FechaActualizacion = Convert.ToDateTime(dr["fecha_actualizacion"])
        };
    }

    public void GuardarConfiguracionCorreo(ConfiguracionCorreoDto c)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            INSERT INTO configuracion_correo (configuracion_id, servidor, puerto, seguridad, usuario, password,
                                              remitente_email, remitente_nombre, url_aplicacion, habilitado, fecha_actualizacion)
            VALUES (1, @servidor, @puerto, @seguridad, @usuario, @password,
                    @remitente_email, @remitente_nombre, @url_aplicacion, @habilitado, NOW())
            ON CONFLICT (configuracion_id) DO UPDATE SET
                servidor = EXCLUDED.servidor,
                puerto = EXCLUDED.puerto,
                seguridad = EXCLUDED.seguridad,
                usuario = EXCLUDED.usuario,
                password = EXCLUDED.password,
                remitente_email = EXCLUDED.remitente_email,
                remitente_nombre = EXCLUDED.remitente_nombre,
                url_aplicacion = EXCLUDED.url_aplicacion,
                habilitado = EXCLUDED.habilitado,
                fecha_actualizacion = NOW()", cn);

        cmd.Parameters.AddWithValue("servidor", c.Servidor ?? "");
        cmd.Parameters.AddWithValue("puerto", c.Puerto);
        cmd.Parameters.AddWithValue("seguridad", c.Seguridad ?? "AUTO");
        cmd.Parameters.AddWithValue("usuario", c.Usuario ?? "");
        cmd.Parameters.AddWithValue("password", (object?)c.Password ?? DBNull.Value);
        cmd.Parameters.AddWithValue("remitente_email", c.RemitenteEmail ?? "");
        cmd.Parameters.AddWithValue("remitente_nombre", c.RemitenteNombre ?? "");
        cmd.Parameters.AddWithValue("url_aplicacion", c.UrlAplicacion ?? "");
        cmd.Parameters.AddWithValue("habilitado", c.Habilitado);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Correo", "Guardar cuenta de correo del sistema", empresaId: 0);
    }

    public void RegistrarCorreoEnviado(CorreoEnviadoDto correo)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            INSERT INTO correos_enviados (tipo, destinatarios, asunto, adjuntos, enviado, error, enviado_por, empresa_id, usuario_id, remitente)
            VALUES (@tipo, @destinatarios, @asunto, @adjuntos, @enviado, @error, @enviado_por, @empresa_id, @usuario_id, @remitente)", cn);

        cmd.Parameters.AddWithValue("tipo", correo.Tipo);
        cmd.Parameters.AddWithValue("destinatarios", correo.Destinatarios);
        cmd.Parameters.AddWithValue("asunto", correo.Asunto);
        cmd.Parameters.AddWithValue("adjuntos", correo.Adjuntos ?? "");
        cmd.Parameters.AddWithValue("enviado", correo.Enviado);
        cmd.Parameters.AddWithValue("error", correo.Error ?? "");
        cmd.Parameters.AddWithValue("enviado_por", correo.EnviadoPor ?? "");
        cmd.Parameters.AddWithValue("empresa_id", (object?)correo.EmpresaId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("usuario_id", (object?)correo.UsuarioId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("remitente", correo.Remitente ?? "");
        cmd.ExecuteNonQuery();
    }

    /// <summary>Últimos envíos; con usuarioId, solo los de ese usuario.</summary>
    public List<CorreoEnviadoDto> ObtenerCorreosEnviados(int cantidad, long? usuarioId = null)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(
            "SELECT * FROM correos_enviados WHERE @usuario_id::bigint IS NULL OR usuario_id = @usuario_id ORDER BY fecha DESC LIMIT @cantidad", cn);
        cmd.Parameters.AddWithValue("cantidad", cantidad);
        cmd.Parameters.AddWithValue("usuario_id", (object?)usuarioId ?? DBNull.Value);

        using var dr = cmd.ExecuteReader();
        var resultado = new List<CorreoEnviadoDto>();

        while (dr.Read())
        {
            resultado.Add(new CorreoEnviadoDto
            {
                CorreoId = Convert.ToInt64(dr["correo_id"]),
                Fecha = Convert.ToDateTime(dr["fecha"]),
                Tipo = dr["tipo"].ToString() ?? "",
                Destinatarios = dr["destinatarios"].ToString() ?? "",
                Asunto = dr["asunto"].ToString() ?? "",
                Adjuntos = dr["adjuntos"].ToString() ?? "",
                Enviado = Convert.ToBoolean(dr["enviado"]),
                Error = dr["error"].ToString() ?? "",
                EnviadoPor = dr["enviado_por"].ToString() ?? "",
                EmpresaId = dr["empresa_id"] is DBNull ? null : Convert.ToInt64(dr["empresa_id"]),
                UsuarioId = dr["usuario_id"] is DBNull ? null : Convert.ToInt64(dr["usuario_id"]),
                Remitente = dr["remitente"].ToString() ?? ""
            });
        }

        return resultado;
    }

    /// <summary>Cuenta de correo del usuario (vacía si no la ha configurado).</summary>
    public ConfiguracionCorreoUsuarioDto ObtenerCorreoUsuario(long usuarioId)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand("SELECT * FROM usuario_correo WHERE usuario_id = @usuario_id", cn);
        cmd.Parameters.AddWithValue("usuario_id", usuarioId);
        using var dr = cmd.ExecuteReader();

        if (!dr.Read())
            return new ConfiguracionCorreoUsuarioDto { UsuarioId = usuarioId, RemitenteNombre = "" };

        return new ConfiguracionCorreoUsuarioDto
        {
            UsuarioId = usuarioId,
            Servidor = dr["servidor"].ToString() ?? "",
            Puerto = Convert.ToInt32(dr["puerto"]),
            Seguridad = dr["seguridad"].ToString() ?? "AUTO",
            Usuario = dr["usuario"].ToString() ?? "",
            Password = dr["password"] as string,
            RemitenteEmail = dr["remitente_email"].ToString() ?? "",
            RemitenteNombre = dr["remitente_nombre"].ToString() ?? "",
            Habilitado = Convert.ToBoolean(dr["habilitado"]),
            Autenticacion = dr["autenticacion"].ToString() ?? "PASSWORD",
            OAuthToken = dr["oauth_token"] as string,
            MensajeHtml = dr["mensaje_html"].ToString() ?? "",
            Copia = dr["copia"].ToString() ?? "",
            FirmaHtml = dr["firma_html"].ToString() ?? "",
            FechaActualizacion = Convert.ToDateTime(dr["fecha_actualizacion"])
        };
    }

    /// <summary>Guarda el servidor y el remitente del usuario (no toca su mensaje, copia y firma).</summary>
    public void GuardarCorreoUsuario(long usuarioId, ConfiguracionCorreoDto c)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            INSERT INTO usuario_correo (usuario_id, servidor, puerto, seguridad, usuario, password,
                                        remitente_email, remitente_nombre, habilitado, fecha_actualizacion)
            VALUES (@usuario_id, @servidor, @puerto, @seguridad, @usuario, @password,
                    @remitente_email, @remitente_nombre, @habilitado, NOW())
            ON CONFLICT (usuario_id) DO UPDATE SET
                servidor = EXCLUDED.servidor,
                puerto = EXCLUDED.puerto,
                seguridad = EXCLUDED.seguridad,
                usuario = EXCLUDED.usuario,
                password = EXCLUDED.password,
                remitente_email = EXCLUDED.remitente_email,
                remitente_nombre = EXCLUDED.remitente_nombre,
                habilitado = EXCLUDED.habilitado,
                fecha_actualizacion = NOW()", cn);

        cmd.Parameters.AddWithValue("usuario_id", usuarioId);
        cmd.Parameters.AddWithValue("servidor", c.Servidor ?? "");
        cmd.Parameters.AddWithValue("puerto", c.Puerto);
        cmd.Parameters.AddWithValue("seguridad", c.Seguridad ?? "AUTO");
        cmd.Parameters.AddWithValue("usuario", c.Usuario ?? "");
        cmd.Parameters.AddWithValue("password", (object?)c.Password ?? DBNull.Value);
        cmd.Parameters.AddWithValue("remitente_email", c.RemitenteEmail ?? "");
        cmd.Parameters.AddWithValue("remitente_nombre", c.RemitenteNombre ?? "");
        cmd.Parameters.AddWithValue("habilitado", c.Habilitado);
        cmd.ExecuteNonQuery();
        Bitacora.Registrar(TipoMovimiento.Cambio, "Correo", "Guardar Mi correo", empresaId: 0);
    }

    /// <summary>Guarda el mensaje, la copia y la firma del usuario (vacíos: usa los del sistema).</summary>
    public void GuardarMensajeCorreoUsuario(long usuarioId, string mensajeHtml, string copia, string firmaHtml)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            INSERT INTO usuario_correo (usuario_id, mensaje_html, copia, firma_html, fecha_actualizacion)
            VALUES (@usuario_id, @mensaje_html, @copia, @firma_html, NOW())
            ON CONFLICT (usuario_id) DO UPDATE SET
                mensaje_html = EXCLUDED.mensaje_html,
                copia = EXCLUDED.copia,
                firma_html = EXCLUDED.firma_html,
                fecha_actualizacion = NOW()", cn);

        cmd.Parameters.AddWithValue("usuario_id", usuarioId);
        cmd.Parameters.AddWithValue("mensaje_html", mensajeHtml ?? "");
        cmd.Parameters.AddWithValue("copia", copia ?? "");
        cmd.Parameters.AddWithValue("firma_html", firmaHtml ?? "");
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Conecta (autenticacion "M365" con su refresh token cifrado) o desconecta ("PASSWORD", sin token) la cuenta del
    /// sistema (usuarioId null) o la del usuario. Guardar el resto de la cuenta no toca estos campos.
    /// </summary>
    public void GuardarAutenticacionCorreo(long? usuarioId, string autenticacion, string? token)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(usuarioId is null
            ? @"INSERT INTO configuracion_correo (configuracion_id, autenticacion, oauth_token) VALUES (1, @autenticacion, @token)
                ON CONFLICT (configuracion_id) DO UPDATE SET autenticacion = EXCLUDED.autenticacion,
                    oauth_token = EXCLUDED.oauth_token, fecha_actualizacion = NOW()"
            : @"INSERT INTO usuario_correo (usuario_id, autenticacion, oauth_token) VALUES (@usuario_id, @autenticacion, @token)
                ON CONFLICT (usuario_id) DO UPDATE SET autenticacion = EXCLUDED.autenticacion,
                    oauth_token = EXCLUDED.oauth_token, fecha_actualizacion = NOW()", cn);

        cmd.Parameters.AddWithValue("usuario_id", (object?)usuarioId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("autenticacion", autenticacion);
        cmd.Parameters.AddWithValue("token", (object?)token ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Reemplaza el refresh token renovado al enviar, solo si sigue guardado el anterior (si entretanto se desconectó
    /// o se volvió a conectar, no se toca).
    /// </summary>
    public void RenovarTokenCorreo(long? usuarioId, string anterior, string nuevo)
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(usuarioId is null
            ? "UPDATE configuracion_correo SET oauth_token = @nuevo WHERE configuracion_id = 1 AND oauth_token = @anterior"
            : "UPDATE usuario_correo SET oauth_token = @nuevo WHERE usuario_id = @usuario_id AND oauth_token = @anterior", cn);

        cmd.Parameters.AddWithValue("usuario_id", (object?)usuarioId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("anterior", anterior);
        cmd.Parameters.AddWithValue("nuevo", nuevo);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Usuarios con su cuenta de correo (Configuración → Usuarios y Herramientas → Correo).</summary>
    public Dictionary<long, string> ObtenerRemitentesUsuarios()
    {
        using var cn = new NpgsqlConnection(_connectionString);
        cn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT usuario_id, remitente_email FROM usuario_correo
            WHERE habilitado AND servidor <> '' AND remitente_email <> ''", cn);
        using var dr = cmd.ExecuteReader();
        var resultado = new Dictionary<long, string>();

        while (dr.Read())
            resultado[dr.GetInt64(0)] = dr.GetString(1);

        return resultado;
    }
}
