namespace CFDIParser.Models;

// Servidor SMTP del sistema (un solo registro, Herramientas → Correo del sistema); la base de la cuenta de cada usuario.
public class ConfiguracionCorreoDto
{
    public string Servidor { get; set; } = "";

    public int Puerto { get; set; } = 587;

    /// <summary>AUTO, SSL, STARTTLS o NINGUNA.</summary>
    public string Seguridad { get; set; } = "AUTO";

    public string Usuario { get; set; } = "";

    /// <summary>Cifrada con Data Protection (prefijo "dp:").</summary>
    public string? Password { get; set; }

    public string RemitenteEmail { get; set; } = "";

    public string RemitenteNombre { get; set; } = "CFDI Manager";

    /// <summary>Dirección con la que los usuarios abren la aplicación; va en los correos de bienvenida.</summary>
    public string UrlAplicacion { get; set; } = "";

    public bool Habilitado { get; set; }

    public DateTime? FechaActualizacion { get; set; }

    /// <summary>PASSWORD (usuario y contraseña) o M365 (Conectar con Microsoft 365, sin contraseña).</summary>
    public string Autenticacion { get; set; } = "PASSWORD";

    /// <summary>Con M365: refresh token de Microsoft, cifrado con Data Protection (prefijo "dp:").</summary>
    public string? OAuthToken { get; set; }

    public bool UsaMicrosoft365 => Autenticacion == "M365" && !string.IsNullOrEmpty(OAuthToken);

    public bool EstaConfigurado =>
        Habilitado &&
        !string.IsNullOrWhiteSpace(Servidor) &&
        !string.IsNullOrWhiteSpace(RemitenteEmail);
}

// Bitácora de correos enviados.
public class CorreoEnviadoDto
{
    public long CorreoId { get; set; }

    public DateTime Fecha { get; set; }

    public string Tipo { get; set; } = "";

    public string Destinatarios { get; set; } = "";

    public string Asunto { get; set; } = "";

    public string Adjuntos { get; set; } = "";

    public bool Enviado { get; set; }

    public string Error { get; set; } = "";

    public string EnviadoPor { get; set; } = "";

    public long? EmpresaId { get; set; }

    /// <summary>Usuario que lo mandó desde la aplicación (null: envío del sistema).</summary>
    public long? UsuarioId { get; set; }

    /// <summary>Correo con el que salió.</summary>
    public string Remitente { get; set; } = "";
}

// Cuenta de correo de un usuario: servidor y remitente propios, más su mensaje, copia y firma.
public class ConfiguracionCorreoUsuarioDto : ConfiguracionCorreoDto
{
    public long UsuarioId { get; set; }

    public string MensajeHtml { get; set; } = "";

    public string Copia { get; set; } = "";

    public string FirmaHtml { get; set; } = "";
}
