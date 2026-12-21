using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CFDIParser.Services;
using Microsoft.AspNetCore.DataProtection;

namespace CFDIManager.Web.Services.Indicadores;

/// <summary>Un renglón de la lista "Indicadores" de la intranet: lo que muestran la tarjeta y la cinta.</summary>
public sealed record IndicadorIntranet(string Clave, int Orden, string Grupo, string Nombre, string Valor, string Detalle, decimal? Cambio);

/// <summary>Datos de conexión a la intranet; el secreto nunca sale de aquí descifrado hacia la pantalla.</summary>
public sealed record ConexionIntranet(string Inquilino, string Cliente, string Sitio, bool TieneSecreto);

/// <summary>
/// Publica los indicadores económicos en la lista "Indicadores" del sitio de SharePoint de la intranet, por Microsoft Graph
/// con una aplicación de Entra ID (credenciales de cliente). Se llama al terminar cada descarga de
/// <see cref="IndicadoresEconomicosService"/>, así la intranet cambia en cuanto cambian los indicadores. La lista se crea
/// sola la primera vez; cada indicador es un elemento cuyo Título es su clave (USD, CAD, EUR, INPC, INFLACION, SM_GENERAL,
/// SM_FRONTERA). Sin configuración no hace nada.
/// </summary>
public sealed class IntranetSharePointService(IHttpClientFactory http, IServiceScopeFactory scopes, IDataProtectionProvider proteccion)
{
    public const string NombreLista = "Indicadores";

    private const string ClaveInquilino = "intranet.inquilino";
    private const string ClaveCliente = "intranet.cliente";
    private const string ClaveSecreto = "intranet.secreto";
    private const string ClaveSitio = "intranet.sitio";
    private const string Graph = "https://graph.microsoft.com/v1.0";

    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");
    private readonly IDataProtector _protector = proteccion.CreateProtector("CFDIManager.Intranet");

    public ConexionIntranet Conexion()
    {
        using IServiceScope scope = scopes.CreateScope();
        PostgreSqlRepository repo = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
        return new ConexionIntranet(
            repo.ObtenerConfiguracionApp(ClaveInquilino) ?? "",
            repo.ObtenerConfiguracionApp(ClaveCliente) ?? "",
            repo.ObtenerConfiguracionApp(ClaveSitio) ?? "",
            !string.IsNullOrEmpty(repo.ObtenerConfiguracionApp(ClaveSecreto)));
    }

    public bool Configurada
    {
        get
        {
            ConexionIntranet c = Conexion();
            return c.Inquilino != "" && c.Cliente != "" && c.Sitio != "" && c.TieneSecreto;
        }
    }

    /// <summary>Guarda la conexión; un secreto vacío conserva el guardado.</summary>
    public void Guardar(string inquilino, string cliente, string sitio, string secreto)
    {
        using IServiceScope scope = scopes.CreateScope();
        PostgreSqlRepository repo = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
        repo.GuardarConfiguracionApp(ClaveInquilino, inquilino.Trim());
        repo.GuardarConfiguracionApp(ClaveCliente, cliente.Trim());
        repo.GuardarConfiguracionApp(ClaveSitio, sitio.Trim().TrimEnd('/'));

        if (!string.IsNullOrWhiteSpace(secreto))
            repo.GuardarConfiguracionApp(ClaveSecreto, _protector.Protect(secreto.Trim()));
    }

    private string? Secreto()
    {
        using IServiceScope scope = scopes.CreateScope();
        string? cifrado = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerConfiguracionApp(ClaveSecreto);

        if (string.IsNullOrEmpty(cifrado))
            return null;

        try
        {
            return _protector.Unprotect(cifrado);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            return null;
        }
    }

    /// <summary>Los indicadores vigentes hoy, con el mismo formato que la cinta del Dashboard de riesgo.</summary>
    public static List<IndicadorIntranet> Renglones(IndicadoresGuardados datos, DateTime hoy)
    {
        List<ValorIndicador> Serie(string s) => datos.Series.GetValueOrDefault(s) ?? [];
        ValorIndicador? Ultimo(string s, DateTime hasta) => Serie(s).Where(v => v.Fecha <= hasta).MaxBy(v => v.Fecha);

        List<IndicadorIntranet> renglones = [];
        (string Clave, string Nombre)[] monedas =
        [
            (IndicadoresEconomicosService.Usd, "Dólar estadounidense"),
            (IndicadoresEconomicosService.Cad, "Dólar canadiense"),
            (IndicadoresEconomicosService.Eur, "Euro")
        ];

        foreach ((string clave, string nombre) in monedas)
        {
            ValorIndicador? v = Ultimo(clave, hoy);

            if (v is null)
                continue;

            ValorIndicador? previo = Ultimo(clave, v.Fecha.AddDays(-1));
            renglones.Add(new IndicadorIntranet(clave, renglones.Count + 1, "Tipo de cambio DOF", nombre, v.Valor.ToString("N4", Mx),
                "Publicado el " + v.Fecha.ToString("dd/MM/yyyy"), previo is null ? null : v.Valor - previo.Valor));
        }

        if (Ultimo(IndicadoresEconomicosService.Inpc, hoy) is ValorIndicador inpc)
        {
            ValorIndicador? mesAnterior = Serie(IndicadoresEconomicosService.Inpc).FirstOrDefault(v => v.Fecha == inpc.Fecha.AddMonths(-1));
            renglones.Add(new IndicadorIntranet("INPC", renglones.Count + 1, "INPC e inflación", "INPC", inpc.Valor.ToString("N3", Mx),
                Mx.TextInfo.ToTitleCase(inpc.Fecha.ToString("MMMM yyyy", Mx)), mesAnterior is null ? null : inpc.Valor - mesAnterior.Valor));

            ValorIndicador? anioAnterior = Serie(IndicadoresEconomicosService.Inpc).FirstOrDefault(v => v.Fecha == inpc.Fecha.AddYears(-1));

            if (anioAnterior is not null)
            {
                decimal inflacion = (inpc.Valor - anioAnterior.Valor) / anioAnterior.Valor * 100;
                renglones.Add(new IndicadorIntranet("INFLACION", renglones.Count + 1, "INPC e inflación", "Inflación anual",
                    inflacion.ToString("N2", Mx) + " %", "Contra " + anioAnterior.Fecha.ToString("MMMM yyyy", Mx), null));
            }
        }

        SalarioMinimo sm = IndicadoresEconomicosService.SalarioVigente(hoy);
        string grupoSm = "Salarios mínimos " + sm.Desde.Year;
        renglones.Add(new IndicadorIntranet("SM_GENERAL", renglones.Count + 1, grupoSm, "Resto del país (General)", sm.General.ToString("C2", Mx), "Diario", null));
        renglones.Add(new IndicadorIntranet("SM_FRONTERA", renglones.Count + 1, grupoSm, "Zona Libre de la Frontera Norte", sm.Frontera.ToString("C2", Mx), "Diario", null));
        return renglones;
    }

    /// <summary>Crea o actualiza un elemento por indicador. Devuelve false si no hay conexión configurada.</summary>
    public async Task<bool> PublicarAsync(IndicadoresGuardados datos, CancellationToken ct = default)
    {
        ConexionIntranet conexion = Conexion();

        if (conexion.Inquilino == "" || conexion.Cliente == "" || conexion.Sitio == "" || Secreto() is not string secreto)
            return false;

        HttpClient cliente = http.CreateClient();
        cliente.Timeout = TimeSpan.FromSeconds(60);
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            await TokenAsync(cliente, conexion.Inquilino, conexion.Cliente, secreto, ct));

        Uri sitio = new(conexion.Sitio);
        JsonNode sitioGraph = await EnviarAsync(cliente, HttpMethod.Get, $"{Graph}/sites/{sitio.Host}:{sitio.AbsolutePath}", null, ct);
        string sitioId = sitioGraph["id"]!.GetValue<string>();
        string listaId = await ListaAsync(cliente, sitioId, ct);
        string elementos = $"{Graph}/sites/{sitioId}/lists/{listaId}/items";

        Dictionary<string, string> existentes = [];
        string? pagina = elementos + "?expand=fields(select=Title)&$top=200";

        while (pagina is not null)
        {
            JsonNode respuesta = await EnviarAsync(cliente, HttpMethod.Get, pagina, null, ct);

            foreach (JsonNode? e in respuesta["value"]!.AsArray())
            {
                if (e?["fields"]?["Title"]?.GetValue<string>() is string titulo)
                    existentes[titulo] = e["id"]!.GetValue<string>();
            }

            pagina = respuesta["@odata.nextLink"]?.GetValue<string>();
        }

        string actualizado = (datos.Actualizado ?? DateTime.Now).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

        foreach (IndicadorIntranet r in Renglones(datos, DateTime.Today))
        {
            JsonObject campos = new()
            {
                ["Title"] = r.Clave,
                ["Orden"] = r.Orden,
                ["Grupo"] = r.Grupo,
                ["Nombre"] = r.Nombre,
                ["Valor"] = r.Valor,
                ["Detalle"] = r.Detalle,
                ["Cambio"] = r.Cambio is decimal c ? JsonValue.Create((double)c) : null,
                ["Actualizado"] = actualizado
            };

            if (existentes.TryGetValue(r.Clave, out string? id))
                await EnviarAsync(cliente, HttpMethod.Patch, $"{elementos}/{id}/fields", campos, ct);
            else
                await EnviarAsync(cliente, HttpMethod.Post, elementos, new JsonObject { ["fields"] = campos }, ct);
        }

        // Serie completa del INPC para la calculadora de actualización y recargos de la intranet: Indicadores/inpc.json en
        // la biblioteca de documentos del sitio (la pueden leer todos los usuarios de la intranet).
        List<ValorIndicador> inpc = datos.Series.GetValueOrDefault(IndicadoresEconomicosService.Inpc) ?? [];
        if (inpc.Count > 0)
        {
            JsonObject serie = new()
            {
                ["actualizado"] = actualizado,
                ["inpc"] = new JsonArray(inpc.OrderBy(v => v.Fecha)
                    .Select(v => (JsonNode)new JsonObject { ["mes"] = v.Fecha.ToString("yyyy-MM", CultureInfo.InvariantCulture), ["valor"] = (double)v.Valor })
                    .ToArray())
            };
            await EnviarAsync(cliente, HttpMethod.Put, $"{Graph}/sites/{sitioId}/drive/root:/Indicadores/inpc.json:/content", serie, ct);
        }

        return true;
    }

    /// <summary>
    /// Cliente de Graph ya autenticado con la app de la intranet y el Id del sitio, para otros envíos (p. ej. los
    /// pendientes de cada contador). null si no hay conexión configurada.
    /// </summary>
    internal async Task<(HttpClient Cliente, string SitioId)?> GraphAsync(CancellationToken ct)
    {
        ConexionIntranet conexion = Conexion();

        if (conexion.Inquilino == "" || conexion.Cliente == "" || conexion.Sitio == "" || Secreto() is not string secreto)
            return null;

        HttpClient cliente = http.CreateClient();
        cliente.Timeout = TimeSpan.FromSeconds(60);
        cliente.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            await TokenAsync(cliente, conexion.Inquilino, conexion.Cliente, secreto, ct));

        Uri sitio = new(conexion.Sitio);
        JsonNode sitioGraph = await EnviarAsync(cliente, HttpMethod.Get, $"{Graph}/sites/{sitio.Host}:{sitio.AbsolutePath}", null, ct);
        return (cliente, sitioGraph["id"]!.GetValue<string>());
    }

    /// <summary>Petición a Graph con el mismo manejo de errores que los indicadores.</summary>
    internal static Task<JsonNode> GraphEnviarAsync(HttpClient cliente, HttpMethod metodo, string url, JsonNode? cuerpo, CancellationToken ct) =>
        EnviarAsync(cliente, metodo, url, cuerpo, ct);

    /// <summary>La lista "Indicadores" del sitio; si no existe la crea con sus columnas.</summary>
    private static async Task<string> ListaAsync(HttpClient cliente, string sitioId, CancellationToken ct)
    {
        JsonNode listas = await EnviarAsync(cliente, HttpMethod.Get, $"{Graph}/sites/{sitioId}/lists?$select=id,displayName&$top=200", null, ct);

        foreach (JsonNode? l in listas["value"]!.AsArray())
        {
            if (string.Equals(l?["displayName"]?.GetValue<string>(), NombreLista, StringComparison.OrdinalIgnoreCase))
                return l!["id"]!.GetValue<string>();
        }

        JsonObject nueva = new()
        {
            ["displayName"] = NombreLista,
            ["description"] = "Indicadores económicos que publica CFDI Manager para la intranet. No editar a mano: se sobrescriben en cada descarga.",
            ["list"] = new JsonObject { ["template"] = "genericList" },
            ["columns"] = new JsonArray(
                new JsonObject { ["name"] = "Orden", ["number"] = new JsonObject() },
                new JsonObject { ["name"] = "Grupo", ["text"] = new JsonObject() },
                new JsonObject { ["name"] = "Nombre", ["text"] = new JsonObject() },
                new JsonObject { ["name"] = "Valor", ["text"] = new JsonObject() },
                new JsonObject { ["name"] = "Detalle", ["text"] = new JsonObject() },
                new JsonObject { ["name"] = "Cambio", ["number"] = new JsonObject() },
                new JsonObject { ["name"] = "Actualizado", ["dateTime"] = new JsonObject { ["format"] = "dateTime" } })
        };

        JsonNode creada = await EnviarAsync(cliente, HttpMethod.Post, $"{Graph}/sites/{sitioId}/lists", nueva, ct);
        return creada["id"]!.GetValue<string>();
    }

    private static async Task<string> TokenAsync(HttpClient cliente, string inquilino, string clienteId, string secreto, CancellationToken ct)
    {
        using FormUrlEncodedContent cuerpo = new(new Dictionary<string, string>
        {
            ["client_id"] = clienteId,
            ["client_secret"] = secreto,
            ["scope"] = "https://graph.microsoft.com/.default",
            ["grant_type"] = "client_credentials"
        });

        using HttpResponseMessage respuesta = await cliente.PostAsync(
            $"https://login.microsoftonline.com/{Uri.EscapeDataString(inquilino)}/oauth2/v2.0/token", cuerpo, ct);
        string texto = await respuesta.Content.ReadAsStringAsync(ct);

        if (!respuesta.IsSuccessStatusCode)
            throw new InvalidOperationException("Entra ID rechazó las credenciales: " + Mensaje(texto, "error_description"));

        return JsonNode.Parse(texto)!["access_token"]!.GetValue<string>();
    }

    private static async Task<JsonNode> EnviarAsync(HttpClient cliente, HttpMethod metodo, string url, JsonNode? cuerpo, CancellationToken ct)
    {
        using HttpRequestMessage pedido = new(metodo, url);

        if (cuerpo is not null)
            pedido.Content = new StringContent(cuerpo.ToJsonString(), Encoding.UTF8, "application/json");

        using HttpResponseMessage respuesta = await cliente.SendAsync(pedido, ct);
        string texto = await respuesta.Content.ReadAsStringAsync(ct);

        if (!respuesta.IsSuccessStatusCode)
            throw new InvalidOperationException($"SharePoint respondió {(int)respuesta.StatusCode}: {Mensaje(texto, null)}");

        return string.IsNullOrWhiteSpace(texto) ? new JsonObject() : JsonNode.Parse(texto)!;
    }

    /// <summary>El mensaje legible de un error de Graph ({"error":{"message"}}) o de Entra ID ({"error_description"}).</summary>
    private static string Mensaje(string texto, string? campo)
    {
        try
        {
            JsonNode? n = JsonNode.Parse(texto);
            string? m = campo is null ? n?["error"]?["message"]?.GetValue<string>() : n?[campo]?.GetValue<string>();

            if (!string.IsNullOrWhiteSpace(m))
                return m.Split('\n')[0].Trim();
        }
        catch (JsonException)
        {
        }

        return texto.Length > 200 ? texto[..200] : texto;
    }
}
