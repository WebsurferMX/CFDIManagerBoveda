using System.Text;
using System.Text.Json;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Correo;

/// <summary>Código que el usuario escribe en microsoft.com/devicelogin para autorizar el envío.</summary>
public sealed record CodigoDispositivoM365(string CodigoUsuario, string Liga, string CodigoDispositivo, int Intervalo, DateTime Vence);

/// <summary>Resultado de la autorización: la cuenta de Microsoft y el refresh token (sin cifrar).</summary>
public sealed record ConexionM365(string Cuenta, string Nombre, string RefreshToken);

/// <summary>
/// "Conectar con Microsoft 365": envío por SMTP con OAuth 2.0 en lugar de contraseña, para cuentas con MFA sin
/// contraseña de aplicación. Usa el flujo de código de dispositivo (device code) porque la aplicación se abre por
/// http://IP y Entra ID solo acepta redirecciones https (salvo localhost). Requiere un registro de aplicación en Entra
/// ID (cliente público, permiso delegado SMTP.Send) cuyo Tenant ID y Client ID se capturan en Herramientas → Correo del
/// sistema.
/// </summary>
public sealed class Microsoft365OAuthService(IHttpClientFactory http, PostgreSqlRepository repo)
{
    public const string ClaveTenant = "correo_m365_tenant";
    public const string ClaveCliente = "correo_m365_cliente";

    private const string Alcance = "offline_access https://outlook.office.com/SMTP.Send openid profile email";

    public string Tenant => repo.ObtenerConfiguracionApp(ClaveTenant) ?? "";

    public string Cliente => repo.ObtenerConfiguracionApp(ClaveCliente) ?? "";

    /// <summary>El Administrador ya capturó el registro de la aplicación.</summary>
    public bool EstaDisponible => !string.IsNullOrWhiteSpace(Cliente) && !string.IsNullOrWhiteSpace(Tenant);

    public void GuardarAplicacion(string tenant, string cliente)
    {
        tenant = (tenant ?? "").Trim();
        cliente = (cliente ?? "").Trim();

        if (cliente != "" && !Guid.TryParse(cliente, out _))
            throw new InvalidOperationException("El Client ID (Id. de aplicación) debe ser un GUID, p. ej. 1a2b3c4d-....");

        if (cliente != "" && tenant == "")
            throw new InvalidOperationException("Escribe también el Tenant ID (Id. de directorio) o el dominio de la empresa.");

        if (tenant.Any(c => !(char.IsLetterOrDigit(c) || c is '-' or '.')))
            throw new InvalidOperationException("El Tenant ID debe ser el GUID del inquilino o su dominio (empresa.com).");

        repo.GuardarConfiguracionApp(ClaveTenant, tenant);
        repo.GuardarConfiguracionApp(ClaveCliente, cliente);
    }

    private string Base => $"https://login.microsoftonline.com/{Uri.EscapeDataString(Tenant.Trim())}/oauth2/v2.0";

    /// <summary>Pide el código que el usuario escribe en la página de Microsoft.</summary>
    public async Task<CodigoDispositivoM365> IniciarAsync(CancellationToken ct = default)
    {
        if (!EstaDisponible)
            throw new InvalidOperationException("Falta registrar la aplicación de Microsoft 365 en Herramientas → Correo del sistema.");

        JsonElement r = await PostAsync("devicecode", new() { ["client_id"] = Cliente.Trim(), ["scope"] = Alcance }, ct);

        if (Texto(r, "error") is { } error)
            throw new InvalidOperationException(Explicar(error, Texto(r, "error_description")));

        return new CodigoDispositivoM365(
            Texto(r, "user_code") ?? "",
            Texto(r, "verification_uri") ?? "https://microsoft.com/devicelogin",
            Texto(r, "device_code") ?? "",
            r.TryGetProperty("interval", out JsonElement i) ? Math.Max(i.GetInt32(), 1) : 5,
            DateTime.Now.AddSeconds(r.TryGetProperty("expires_in", out JsonElement e) ? e.GetInt32() : 900));
    }

    /// <summary>Espera a que el usuario autorice en Microsoft (consulta cada "interval" segundos hasta que venza).</summary>
    public async Task<ConexionM365> EsperarAsync(CodigoDispositivoM365 codigo, CancellationToken ct)
    {
        int intervalo = codigo.Intervalo;

        while (DateTime.Now < codigo.Vence)
        {
            await Task.Delay(TimeSpan.FromSeconds(intervalo), ct);

            JsonElement r = await PostAsync("token", new()
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = Cliente.Trim(),
                ["device_code"] = codigo.CodigoDispositivo
            }, ct);

            switch (Texto(r, "error"))
            {
                case null:
                    string refresh = Texto(r, "refresh_token")
                        ?? throw new InvalidOperationException("Microsoft no devolvió el permiso permanente (falta offline_access en el registro de la aplicación).");
                    (string cuenta, string nombre) = LeerIdToken(Texto(r, "id_token"));
                    return new ConexionM365(cuenta, nombre, refresh);

                case "authorization_pending":
                    continue;

                case "slow_down":
                    intervalo += 5;
                    continue;

                case string error:
                    throw new InvalidOperationException(Explicar(error, Texto(r, "error_description")));
            }
        }

        throw new InvalidOperationException("El código venció sin que se autorizara. Vuelve a dar clic en Conectar con Microsoft 365.");
    }

    /// <summary>Token de acceso para SMTP y el refresh token renovado (Microsoft lo rota en cada uso).</summary>
    public async Task<(string AccessToken, string RefreshToken)> RenovarAsync(string refreshToken, CancellationToken ct = default)
    {
        if (!EstaDisponible)
            throw new InvalidOperationException("Se borró el registro de la aplicación de Microsoft 365 (Herramientas → Correo del sistema).");

        JsonElement r = await PostAsync("token", new()
        {
            ["grant_type"] = "refresh_token",
            ["client_id"] = Cliente.Trim(),
            ["refresh_token"] = refreshToken,
            ["scope"] = Alcance
        }, ct);

        if (Texto(r, "error") is { } error)
            throw new InvalidOperationException(error == "invalid_grant"
                ? "Microsoft 365 ya no acepta la conexión (se revocó, cambió la contraseña o venció). Vuelve a dar clic en Conectar con Microsoft 365."
                : Explicar(error, Texto(r, "error_description")));

        return (Texto(r, "access_token") ?? "", Texto(r, "refresh_token") ?? refreshToken);
    }

    private async Task<JsonElement> PostAsync(string ruta, Dictionary<string, string> campos, CancellationToken ct)
    {
        using HttpClient cliente = http.CreateClient();
        cliente.Timeout = TimeSpan.FromSeconds(30);

        using HttpResponseMessage respuesta = await cliente.PostAsync($"{Base}/{ruta}", new FormUrlEncodedContent(campos), ct);
        string json = await respuesta.Content.ReadAsStringAsync(ct);

        try
        {
            return JsonDocument.Parse(json).RootElement.Clone();
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"Microsoft respondió {(int)respuesta.StatusCode} sin datos válidos.");
        }
    }

    private static string? Texto(JsonElement e, string propiedad) =>
        e.TryGetProperty(propiedad, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>Cuenta y nombre del id_token (solo se decodifica; viene directo de Microsoft por HTTPS).</summary>
    private static (string Cuenta, string Nombre) LeerIdToken(string? idToken)
    {
        string[] partes = (idToken ?? "").Split('.');

        if (partes.Length < 2)
            return ("", "");

        string b64 = partes[1].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');

        using JsonDocument doc = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b64)));
        JsonElement c = doc.RootElement;

        string cuenta = Texto(c, "preferred_username") ?? Texto(c, "email") ?? Texto(c, "upn") ?? "";
        return (cuenta, Texto(c, "name") ?? "");
    }

    // Errores de Entra ID más comunes, en español; el resto con el código y la primera línea de Microsoft.
    private static string Explicar(string error, string? descripcion)
    {
        string codigo = descripcion?.Split(':', 2)[0].Trim() ?? "";

        return (error, codigo) switch
        {
            ("authorization_declined", _) => "Se rechazó la autorización en la página de Microsoft.",
            ("expired_token", _) => "El código venció sin que se autorizara. Vuelve a dar clic en Conectar con Microsoft 365.",
            (_, "AADSTS700016") => "Microsoft no encuentra la aplicación: revisa el Client ID y el Tenant ID en Herramientas → Correo del sistema.",
            (_, "AADSTS50059" or "AADSTS90002") => "Microsoft no encuentra el inquilino: revisa el Tenant ID en Herramientas → Correo del sistema.",
            (_, "AADSTS7000218") => "En el registro de la aplicación falta activar \"Permitir flujos de clientes públicos\".",
            (_, "AADSTS65001") => "Falta el consentimiento del administrador para el permiso SMTP.Send en el registro de la aplicación.",
            (_, "AADSTS53003") => "Una directiva de acceso condicional de la empresa bloqueó el inicio de sesión con código.",
            _ => $"Microsoft respondió {error}: {(descripcion ?? "").Split('\n', '\r')[0].Split(" Trace ID:")[0]}"
        };
    }
}
