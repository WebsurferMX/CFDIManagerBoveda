using CFDIParser.Models;
using CFDIParser.Services;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.AspNetCore.DataProtection;
using MimeKit;

namespace CFDIManager.Web.Services.Correo;

public sealed record AdjuntoCorreo(string Nombre, string TipoContenido, byte[] Contenido);

/// <summary>Imagen dentro del cuerpo del correo; el HTML la referencia con src="cid:{Cid}".</summary>
public sealed record ImagenEnLinea(string Cid, string Nombre, byte[] Contenido, string TipoContenido = "image/png");

public sealed class MensajeCorreo
{
    public string Tipo { get; init; } = "General";

    public IReadOnlyList<string> Para { get; init; } = [];

    public IReadOnlyList<string> Cc { get; init; } = [];

    public string Asunto { get; init; } = "";

    public string CuerpoHtml { get; init; } = "";

    public string CuerpoTexto { get; init; } = "";

    public IReadOnlyList<AdjuntoCorreo> Adjuntos { get; init; } = [];

    public IReadOnlyList<ImagenEnLinea> Imagenes { get; init; } = [];

    /// <summary>Usuario que envía (bitácora).</summary>
    public string EnviadoPor { get; init; } = "";

    /// <summary>
    /// Usuario de la aplicación que envía: sale con su cuenta (Mi correo) si la tiene configurada, si no con la del
    /// sistema. null: envío del sistema (bienvenidas, contraseñas, cierre de mes).
    /// </summary>
    public long? UsuarioId { get; init; }

    public long? EmpresaId { get; init; }
}

// Envío de correos. Cada usuario envía con su propia cuenta (Mi correo); los envíos del sistema y los de usuarios sin
// cuenta propia salen por la cuenta del sistema (Herramientas → Correo). Todo envío, exitoso o no, queda en la tabla
// correos_enviados.
public sealed class CorreoService(PostgreSqlRepository repo, IDataProtectionProvider proteccion, Microsoft365OAuthService m365)
{
    private const string Prefijo = "dp:";

    /// <summary>Límite de adjuntos de la mayoría de los servidores (Gmail y Outlook: 20–25 MB).</summary>
    public const long LimiteAdjuntosBytes = 20L * 1024 * 1024;

    private readonly IDataProtector _protector = proteccion.CreateProtector("CFDIManager.Smtp");

    /// <summary>Cuenta del sistema (usuarioId null) o la del usuario.</summary>
    public ConfiguracionCorreoDto ObtenerConfiguracion(long? usuarioId = null) =>
        usuarioId is long id ? repo.ObtenerCorreoUsuario(id) : repo.ObtenerConfiguracionCorreo();

    public ConfiguracionCorreoUsuarioDto ObtenerCorreoUsuario(long usuarioId) => repo.ObtenerCorreoUsuario(usuarioId);

    /// <summary>Cuenta con la que saldría un envío del usuario: la suya si está lista, si no la del sistema.</summary>
    public (ConfiguracionCorreoDto Cuenta, bool Propia) CuentaDeEnvio(long? usuarioId)
    {
        if (usuarioId is long id)
        {
            ConfiguracionCorreoUsuarioDto propia = repo.ObtenerCorreoUsuario(id);

            if (propia.EstaConfigurado)
                return (propia, true);
        }

        return (repo.ObtenerConfiguracionCorreo(), false);
    }

    public const string ClavePie = "correo_pie";

    /// <summary>Pie de todos los correos (vacío: el de omisión de la plantilla).</summary>
    public string ObtenerPie() => repo.ObtenerConfiguracionApp(ClavePie) ?? "";

    public void GuardarPie(string pie) => repo.GuardarConfiguracionApp(ClavePie, (pie ?? "").Trim());

    // Mensaje, copia y firma del sistema (Herramientas → Correo), con formato como en CFDISender; cada usuario puede
    // poner los suyos en Mi correo (vacíos: se usan los del sistema).
    public const string ClaveMensaje = "correo_mensaje_html";
    public const string ClaveCopia = "correo_cc";
    public const string ClaveFirma = "correo_firma_html";

    /// <summary>Mensaje con que abre la ventana de envío (HTML saneado; vacío: el de cada pantalla).</summary>
    public string ObtenerMensaje(long? usuarioId = null) =>
        DelUsuario(usuarioId, u => u.MensajeHtml) ?? repo.ObtenerConfiguracionApp(ClaveMensaje) ?? "";

    /// <summary>Copia (CC) que se pone en cada envío desde la ventana de envío.</summary>
    public string ObtenerCopia(long? usuarioId = null) =>
        DelUsuario(usuarioId, u => u.Copia) ?? repo.ObtenerConfiguracionApp(ClaveCopia) ?? "";

    /// <summary>Firma de los correos (HTML saneado; vacío: el pie en texto).</summary>
    public string ObtenerFirma(long? usuarioId = null) =>
        DelUsuario(usuarioId, u => u.FirmaHtml) ?? repo.ObtenerConfiguracionApp(ClaveFirma) ?? "";

    /// <summary>Valor propio del usuario, o null si no tiene (se usa el del sistema).</summary>
    private string? DelUsuario(long? usuarioId, Func<ConfiguracionCorreoUsuarioDto, string> campo) =>
        usuarioId is long id && campo(repo.ObtenerCorreoUsuario(id)) is { Length: > 0 } valor ? valor : null;

    /// <summary>Guarda el mensaje, la copia y la firma del sistema (usuarioId null) o los del usuario.</summary>
    public void GuardarMensajeCopiaFirma(string mensajeHtml, string copia, string firmaHtml, long? usuarioId = null)
    {
        string cc = string.Join(", ", SepararCorreos(copia));
        string mensaje = HtmlCorreo.Sanitizar(mensajeHtml);
        string firma = HtmlCorreo.Sanitizar(firmaHtml);

        if (usuarioId is long id)
        {
            repo.GuardarMensajeCorreoUsuario(id, mensaje, cc, firma);
            return;
        }

        repo.GuardarConfiguracionApp(ClaveMensaje, mensaje);
        repo.GuardarConfiguracionApp(ClaveCopia, cc);
        repo.GuardarConfiguracionApp(ClaveFirma, firma);
    }

    /// <summary>La cuenta del sistema (o, con usuarioId, la del usuario o la del sistema) está lista para enviar.</summary>
    public bool EstaConfigurado(long? usuarioId = null)
    {
        try
        {
            return CuentaDeEnvio(usuarioId).Cuenta.EstaConfigurado;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Guarda la cuenta del sistema (usuarioId null) o la del usuario; con passwordNueva vacía se conserva la
    /// contraseña guardada.
    /// </summary>
    public void GuardarConfiguracion(ConfiguracionCorreoDto configuracion, string? passwordNueva, long? usuarioId = null)
    {
        if (!string.IsNullOrEmpty(passwordNueva))
            configuracion.Password = Prefijo + _protector.Protect(passwordNueva);
        else
            configuracion.Password = ObtenerConfiguracion(usuarioId).Password;

        if (usuarioId is long id)
            repo.GuardarCorreoUsuario(id, configuracion);
        else
            repo.GuardarConfiguracionCorreo(configuracion);
    }

    /// <summary>
    /// Conecta la cuenta con Microsoft 365 (sin contraseña): Office 365 por STARTTLS 587 con la cuenta autorizada como
    /// usuario y, si no hay, como remitente; guarda la cuenta y el permiso cifrado.
    /// </summary>
    public void ConectarMicrosoft365(ConfiguracionCorreoDto configuracion, ConexionM365 conexion, long? usuarioId = null)
    {
        if (string.IsNullOrWhiteSpace(conexion.Cuenta))
            throw new InvalidOperationException("Microsoft no devolvió la cuenta autorizada (falta el permiso email/openid en el registro de la aplicación).");

        configuracion.Servidor = "smtp.office365.com";
        configuracion.Puerto = 587;
        configuracion.Seguridad = "STARTTLS";
        configuracion.Usuario = conexion.Cuenta;
        configuracion.Habilitado = true;

        if (string.IsNullOrWhiteSpace(configuracion.RemitenteEmail))
            configuracion.RemitenteEmail = conexion.Cuenta;

        if (string.IsNullOrWhiteSpace(configuracion.RemitenteNombre))
            configuracion.RemitenteNombre = conexion.Nombre;

        GuardarConfiguracion(configuracion, null, usuarioId);
        repo.GuardarAutenticacionCorreo(usuarioId, "M365", Prefijo + _protector.Protect(conexion.RefreshToken));
    }

    /// <summary>Quita la conexión con Microsoft 365; la cuenta vuelve a usuario y contraseña.</summary>
    public void DesconectarMicrosoft365(long? usuarioId = null) =>
        repo.GuardarAutenticacionCorreo(usuarioId, "PASSWORD", null);

    public static bool EsCorreoValido(string? correo) =>
        !string.IsNullOrWhiteSpace(correo) &&
        MailboxAddress.TryParse(correo.Trim(), out MailboxAddress? direccion) &&
        direccion.Address.Contains('@');

    /// <summary>Separa "a@x.com; b@y.com, c@z.com" en direcciones; lanza si alguna no es válida.</summary>
    public static List<string> SepararCorreos(string? texto)
    {
        List<string> correos = (texto ?? "")
            .Split([',', ';', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? invalido = correos.FirstOrDefault(c => !EsCorreoValido(c));

        if (invalido is not null)
            throw new InvalidOperationException($"La dirección '{invalido}' no es un correo válido.");

        return correos;
    }

    /// <summary>Envía el mensaje. Con configuracionPrueba se usa esa configuración en vez de la guardada.</summary>
    public async Task EnviarAsync(
        MensajeCorreo mensaje,
        ConfiguracionCorreoDto? configuracionPrueba = null,
        string? passwordPrueba = null,
        CancellationToken cancelacion = default)
    {
        ConfiguracionCorreoDto configuracion = configuracionPrueba ?? CuentaDeEnvio(mensaje.UsuarioId).Cuenta;
        string? error = null;

        try
        {
            if (configuracionPrueba is null && !configuracion.EstaConfigurado)
                throw new InvalidOperationException(mensaje.UsuarioId is null
                    ? "El envío de correos no está configurado. Configúralo en Herramientas → Correo."
                    : "No tienes correo para enviar: configúralo en Mi correo (menú de tu usuario).");

            if (mensaje.Para.Count == 0)
                throw new InvalidOperationException("Indica al menos un destinatario.");

            if (mensaje.Adjuntos.Sum(a => (long)a.Contenido.Length) > LimiteAdjuntosBytes)
                throw new InvalidOperationException("Los adjuntos superan 20 MB; reduce el periodo del reporte.");

            string? password = !string.IsNullOrEmpty(passwordPrueba)
                ? passwordPrueba
                : DescifrarPassword(configuracion.Password);

            using MimeMessage correo = CrearMensaje(configuracion, mensaje);
            using var cliente = new SmtpClient { Timeout = 60_000 };

            await cliente.ConnectAsync(configuracion.Servidor, configuracion.Puerto, OpcionSeguridad(configuracion.Seguridad), cancelacion);

            if (configuracion.UsaMicrosoft365)
                await cliente.AuthenticateAsync(new SaslMechanismOAuth2(configuracion.Usuario, await TokenMicrosoft365Async(configuracion, cancelacion)), cancelacion);
            else if (!string.IsNullOrWhiteSpace(configuracion.Usuario))
                await cliente.AuthenticateAsync(configuracion.Usuario, password ?? "", cancelacion);

            await cliente.SendAsync(correo, cancelacion);
            await cliente.DisconnectAsync(true, cancelacion);
        }
        catch (AuthenticationException)
        {
            error = configuracion.UsaMicrosoft365
                ? "Microsoft 365 rechazó el envío con la cuenta conectada: el buzón debe tener activado SMTP autenticado (Centro de administración de Exchange → buzón → Administrar aplicaciones de correo)."
                : "El servidor rechazó el usuario o la contraseña del correo.";
            throw new InvalidOperationException(error);
        }
        catch (Exception ex) when (ex is SmtpCommandException or SmtpProtocolException or System.Net.Sockets.SocketException or SslHandshakeException)
        {
            error = $"No se pudo enviar el correo: {ex.Message}";
            throw new InvalidOperationException(error, ex);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            throw;
        }
        finally
        {
            Registrar(mensaje, configuracion.RemitenteEmail, error);
        }
    }

    private static readonly Lazy<byte[]?> LogoCorreo = new(() =>
    {
        using Stream? s = typeof(CorreoService).Assembly.GetManifestResourceStream("CFDIManager.Web.Correo.logo-correo.png");
        if (s is null) return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    });

    private static MimeMessage CrearMensaje(ConfiguracionCorreoDto configuracion, MensajeCorreo mensaje)
    {
        var correo = new MimeMessage();

        correo.From.Add(new MailboxAddress(configuracion.RemitenteNombre, configuracion.RemitenteEmail));
        correo.To.AddRange(mensaje.Para.Select(MailboxAddress.Parse));
        correo.Cc.AddRange(mensaje.Cc.Select(MailboxAddress.Parse));
        correo.Subject = mensaje.Asunto;

        // Imágenes pegadas en el mensaje o la firma (data:image/…): van en línea (CID), como las ven Outlook y Gmail.
        (string htmlCuerpo, List<ImagenEnLinea> pegadas) = HtmlCorreo.ImagenesEnLinea(mensaje.CuerpoHtml);

        var cuerpo = new BodyBuilder
        {
            HtmlBody = htmlCuerpo,
            TextBody = mensaje.CuerpoTexto
        };

        foreach (ImagenEnLinea imagen in mensaje.Imagenes.Concat(pegadas))
        {
            MimeEntity recurso = cuerpo.LinkedResources.Add(imagen.Nombre, imagen.Contenido, ContentType.Parse(imagen.TipoContenido));
            recurso.ContentId = imagen.Cid;
        }

        // Logo del encabezado de la plantilla (incrustado en el ensamblado).
        if (mensaje.CuerpoHtml.Contains("cid:" + PlantillaCorreo.CidLogo) && LogoCorreo.Value is { } logo)
        {
            MimeEntity recurso = cuerpo.LinkedResources.Add("logo.png", logo, ContentType.Parse("image/png"));
            recurso.ContentId = PlantillaCorreo.CidLogo;
        }

        foreach (AdjuntoCorreo adjunto in mensaje.Adjuntos)
            cuerpo.Attachments.Add(adjunto.Nombre, adjunto.Contenido, ContentType.Parse(adjunto.TipoContenido));

        correo.Body = cuerpo.ToMessageBody();
        return correo;
    }

    private static SecureSocketOptions OpcionSeguridad(string seguridad) => seguridad switch
    {
        "SSL" => SecureSocketOptions.SslOnConnect,
        "STARTTLS" => SecureSocketOptions.StartTls,
        "NINGUNA" => SecureSocketOptions.None,
        _ => SecureSocketOptions.Auto
    };

    /// <summary>
    /// Token de acceso de la cuenta conectada con Microsoft 365. Microsoft rota el refresh token en cada uso: el nuevo
    /// se guarda en la cuenta de donde salió (la del usuario o la del sistema).
    /// </summary>
    private async Task<string> TokenMicrosoft365Async(ConfiguracionCorreoDto configuracion, CancellationToken cancelacion)
    {
        string guardado = configuracion.OAuthToken!;
        string refresh;

        try
        {
            refresh = DescifrarPassword(guardado) ?? "";
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException("No se pudo leer la conexión con Microsoft 365 (cambiaron las llaves de cifrado). Vuelve a dar clic en Conectar con Microsoft 365.");
        }
        (string acceso, string nuevo) = await m365.RenovarAsync(refresh, cancelacion);

        if (nuevo != refresh)
        {
            long? dueno = configuracion is ConfiguracionCorreoUsuarioDto u ? u.UsuarioId : null;
            string cifrado = Prefijo + _protector.Protect(nuevo);
            repo.RenovarTokenCorreo(dueno, guardado, cifrado);
            configuracion.OAuthToken = cifrado;
        }

        return acceso;
    }

    private string? DescifrarPassword(string? guardada)
    {
        if (string.IsNullOrEmpty(guardada) || !guardada.StartsWith(Prefijo))
            return guardada;

        try
        {
            return _protector.Unprotect(guardada[Prefijo.Length..]);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            throw new InvalidOperationException(
                "No se pudo leer la contraseña del correo (cambiaron las llaves de cifrado). Captúrala de nuevo en Mi correo o en Herramientas → Correo del sistema.");
        }
    }

    private void Registrar(MensajeCorreo mensaje, string remitente, string? error)
    {
        // Solo asunto, destinatarios y nombres de adjuntos: el cuerpo puede llevar una contraseña temporal.
        Bitacora.Registrar(TipoMovimiento.Salida, "Correo", "Enviar correo",
            $"{mensaje.Tipo}: {mensaje.Asunto} · Para: {string.Join(", ", mensaje.Para.Concat(mensaje.Cc))}" +
            (mensaje.Adjuntos.Count > 0 ? $" · Adjuntos: {string.Join(", ", mensaje.Adjuntos.Select(a => a.Nombre))}" : "") +
            $" · Desde: {remitente}", mensaje.EmpresaId, error);

        try
        {
            repo.RegistrarCorreoEnviado(new CorreoEnviadoDto
            {
                Tipo = mensaje.Tipo,
                Destinatarios = string.Join(", ", mensaje.Para.Concat(mensaje.Cc)),
                Asunto = mensaje.Asunto,
                Adjuntos = string.Join(", ", mensaje.Adjuntos.Select(a => a.Nombre)),
                Enviado = error is null,
                Error = error ?? "",
                EnviadoPor = mensaje.EnviadoPor,
                EmpresaId = mensaje.EmpresaId,
                UsuarioId = mensaje.UsuarioId,
                Remitente = remitente ?? ""
            });
        }
        catch (Exception)
        {
            // La bitácora no debe ocultar el resultado del envío.
        }
    }
}
