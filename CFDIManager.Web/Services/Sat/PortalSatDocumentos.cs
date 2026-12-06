using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Constancia de situación fiscal y opinión de cumplimiento desde el portal del SAT con RFC, CIEC
/// y captcha: la segunda opción cuando el SAT Móvil no responde. Cada documento tiene su propio
/// inicio de sesión (captcha nuevo por descarga).
/// </summary>
public sealed class PortalSatDocumentos : IDisposable
{
    public const string Constancia = "CONSTANCIA";
    public const string Opinion = "OPINION";

    private const string UrlConstancia = "https://rfcampc.siat.sat.gob.mx/app/seg/cont/accesoC?url=/PTSC/IdcSiat/IdcGeneraConstancia.jsf";
    private const string UrlOpinion = "https://ptsc32d.clouda.sat.gob.mx/?/reporteOpinion32DContribuyente";

    /// <summary>Visor de comprobantes de nómina del patrón (login loginda, WS-Federation, id=ciec).</summary>
    public const string VisorNomina = "VISOR_NOMINA";
    private const string UrlVisorNomina = "https://ptscdanvisoret.clouda.sat.gob.mx/";

    private HttpClient _http;
    private readonly string? _carpetaDiagnostico;

    private string _documento = Constancia;
    private Uri? _accionLogin;
    private Dictionary<string, string> _camposLogin = new();

    public PortalSatDocumentos(string? carpetaDiagnostico = null)
    {
        _http = CrearCliente();
        _carpetaDiagnostico = carpetaDiagnostico;
    }

    private Uri Inicio => new(_documento switch { Opinion => UrlOpinion, VisorNomina => UrlVisorNomina, _ => UrlConstancia });

    private string Prefijo => _documento switch { Opinion => "opinion", VisorNomina => "visor", _ => "constancia" };

    /// <summary>Sesión nueva para el documento (<see cref="Constancia"/>, <see cref="Opinion"/> o <see cref="VisorNomina"/>); regresa el captcha como data URI.</summary>
    public async Task<string> ObtenerCaptchaAsync(string documento, CancellationToken ct = default)
    {
        _http.Dispose();
        _http = CrearCliente();
        _documento = documento is Opinion or VisorNomina ? documento : Constancia;
        _accionLogin = null;

        Respuesta r = await GetAsync(Inicio, ct);
        r = await SeguirFormulariosAsync(r, ct);

        // El login del SAT a veces responde vacío la primera vez (aún sin cookies): se vuelve a pedir.
        for (int i = 0; i < 2 && !TieneCaptcha(r.Html); i++)
        {
            r = await GetAsync(r.Url, ct);
            r = await SeguirFormulariosAsync(r, ct);
        }

        Diagnostico($"{Prefijo}-1-captcha.html", r);

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        HtmlNode? img =
            doc.DocumentNode.SelectSingleNode("//*[@id='divCaptcha']//img") ??
            doc.DocumentNode.SelectSingleNode("//img[contains(translate(@alt,'CAPTCHA','captcha'),'captcha') or contains(translate(@src,'CAPTCHA','captcha'),'captcha') or starts-with(@src,'data:image')]");

        string src = HtmlEntity.DeEntitize(img?.GetAttributeValue("src", "") ?? "");

        if (src == "")
            throw new InvalidOperationException("El SAT no mostró el captcha; intenta de nuevo en unos minutos.");

        HtmlNode? form =
            doc.DocumentNode.SelectSingleNode("//form[.//input[@name='Ecom_Password']]") ??
            doc.DocumentNode.SelectSingleNode("//form[.//input[@name='userCaptcha']]") ??
            doc.DocumentNode.SelectSingleNode("//form");

        // El formulario del login no trae action: se manda a la misma dirección.
        string accion = HtmlEntity.DeEntitize(form?.GetAttributeValue("action", "") ?? "");
        _accionLogin = accion == "" ? r.Url : new Uri(r.Url, accion);
        _camposLogin = form is null ? new() : Campos(form, soloOcultos: true);

        if (src.StartsWith("data:image", StringComparison.OrdinalIgnoreCase))
            return src;

        byte[] imagen = await _http.GetByteArrayAsync(new Uri(r.Url, src), ct);
        return $"data:image/jpeg;base64,{Convert.ToBase64String(imagen)}";
    }

    /// <summary>Inicia sesión con el captcha de <see cref="ObtenerCaptchaAsync"/> y regresa el PDF del documento.</summary>
    public async Task<byte[]> DescargarAsync(string rfc, string ciec, string captcha, CancellationToken ct = default)
    {
        Respuesta r = await IniciarSesionAsync(rfc, ciec, captcha, ct);

        if (r.EsPdf)
            return r.Bytes;

        // La pantalla puede traer el PDF incrustado, una liga al PDF o un botón para generarlo.
        for (int paso = 0; paso < 3; paso++)
        {
            if (PdfIncrustado(r.Html) is byte[] incrustado)
                return incrustado;

            if (await PdfLigadoAsync(r, ct) is byte[] ligado)
                return ligado;

            if (BotonGenerar(r.Html) is not (HtmlNode form, HtmlNode boton))
                break;

            r = await EnviarBotonAsync(r, form, boton, ct);
            Diagnostico($"{Prefijo}-4-generar-{paso + 1}.html", r);

            if (r.EsPdf)
                return r.Bytes;
        }

        throw new InvalidOperationException(_documento == Opinion
            ? "El SAT abrió la opinión de cumplimiento pero no entregó el PDF. Intenta de nuevo más tarde."
            : "El SAT abrió la constancia pero no entregó el PDF. Intenta de nuevo más tarde.");
    }

    /// <summary>
    /// Exploración del visor de nómina del patrón (paso previo a leer el ISR enterado): entra con el captcha y guarda en
    /// el diagnóstico la pantalla de la aplicación, sus scripts y las páginas que liga dentro del mismo sitio. Regresa un
    /// resumen de lo guardado. No guarda la CIEC.
    /// </summary>
    public async Task<string> ExplorarVisorNominaAsync(string rfc, string ciec, string captcha, int ejercicio, CancellationToken ct = default)
    {
        if (_documento != VisorNomina)
            throw new InvalidOperationException("Pide primero el captcha del visor de nómina.");

        Respuesta r = await IniciarSesionAsync(rfc, ciec, captcha, ct);
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { r.Url.AbsoluteUri };

        // Consulta global del ejercicio (formulario de Home/Inicio, se manda por ajax).
        var consulta = new Uri(r.Url, "/Home/ConsultaInformacion");
        Respuesta global = await PostAjaxAsync(consulta, new() { ["TipoConsulta"] = "0", ["Ejercicio"] = ejercicio.ToString() }, r.Url, ct);
        Diagnostico($"visor-6-consulta-{ejercicio}.txt", global);

        int guardados = await GuardarRecursosAsync(global, "visor-7", vistos, ct);

        // Si la respuesta manda a otra página (JSON con url o redirect), se abre y se guardan sus recursos.
        foreach (Match m in Regex.Matches(global.Html, @"[""'](/[A-Za-z][\w/]*)[""']"))
        {
            if (!Uri.TryCreate(r.Url, m.Groups[1].Value, out Uri? url) || !EsSegura(url) || !vistos.Add(url.AbsoluteUri) || guardados >= 60)
                continue;

            Respuesta pagina = await GetAsync(url, ct);
            Diagnostico($"visor-8-{++guardados:00}-{NombreArchivo(url)}.txt", pagina);
            guardados += await GuardarRecursosAsync(pagina, "visor-9", vistos, ct);
        }

        return $"Visor del SAT leído ({ejercicio}): {guardados} pantallas y scripts guardados para el siguiente paso.";
    }

    /// <summary>Guarda los scripts propios (no de terceros) que trae la página.</summary>
    private async Task<int> GuardarRecursosAsync(Respuesta r, string prefijo, HashSet<string> vistos, CancellationToken ct)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);
        int guardados = 0;

        foreach (HtmlNode n in doc.DocumentNode.SelectNodes("//script[@src]|//iframe[@src]") ?? Enumerable.Empty<HtmlNode>())
        {
            string liga = HtmlEntity.DeEntitize(n.GetAttributeValue("src", ""));
            if (guardados >= 30 || liga == "" || liga.Contains("3rdparty", StringComparison.OrdinalIgnoreCase) || liga.Contains("jquery", StringComparison.OrdinalIgnoreCase) ||
                !Uri.TryCreate(r.Url, liga, out Uri? url) || !EsSegura(url) || !vistos.Add(url.AbsoluteUri))
                continue;

            try
            {
                Diagnostico($"{prefijo}-{++guardados:00}-{NombreArchivo(url)}.txt", await GetAsync(url, ct));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Se sigue con los demás.
            }
        }

        return guardados;
    }

    // Del mismo sitio y sin cerrar la sesión.
    private bool EsSegura(Uri url) =>
        EsDeLaAplicacion(url) && !url.AbsolutePath.Contains("logout", StringComparison.OrdinalIgnoreCase) &&
        !url.AbsolutePath.Contains("salir", StringComparison.OrdinalIgnoreCase);

    private static string NombreArchivo(Uri url)
    {
        string nombre = Regex.Replace(url.PathAndQuery.Trim('/'), @"[^\w.-]+", "_");
        return nombre == "" ? "raiz" : nombre.Length > 80 ? nombre[..80] : nombre;
    }

    private async Task<Respuesta> PostAjaxAsync(Uri url, Dictionary<string, string> campos, Uri referer, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(campos) };
        solicitud.Headers.Referrer = referer;
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        return await LeerAsync(r, url, ct);
    }

    /// <summary>Manda RFC, CIEC y captcha y sigue los formularios hasta la aplicación del documento.</summary>
    private async Task<Respuesta> IniciarSesionAsync(string rfc, string ciec, string captcha, CancellationToken ct)
    {
        if (_accionLogin is null)
            throw new InvalidOperationException("Pide primero el captcha.");

        Uri accion = _accionLogin;
        _accionLogin = null; // cada captcha sirve una vez

        var campos = new Dictionary<string, string>(_camposLogin)
        {
            ["option"] = "credential",
            ["Ecom_User_ID"] = rfc.Trim().ToUpperInvariant(),
            ["Ecom_Password"] = ciec,
            ["userCaptcha"] = captcha.Trim().ToUpperInvariant(),
            ["submit"] = "Enviar"
        };

        Respuesta r = await PostAsync(accion, campos, accion, ct);
        Diagnostico($"{Prefijo}-2-login.html", r);

        if (!r.EsPdf && (r.Html.Contains("Ecom_Password", StringComparison.OrdinalIgnoreCase) || TieneCaptcha(r.Html)))
            throw new InvalidOperationException(MotivoRechazo(r.Html));

        // El SAT entrega la sesión a la aplicación con formularios que se envían solos.
        r = await SeguirFormulariosAsync(r, ct);

        if (!r.EsPdf && !EsDeLaAplicacion(r.Url))
        {
            r = await GetAsync(Inicio, ct);
            r = await SeguirFormulariosAsync(r, ct);
        }

        Diagnostico($"{Prefijo}-3-aplicacion.html", r);

        if (!r.EsPdf && !EsDeLaAplicacion(r.Url))
            throw new InvalidOperationException("El SAT aceptó la contraseña pero no abrió la aplicación. Intenta de nuevo.");

        return r;
    }

    public void Dispose() => _http.Dispose();

    // ---------- navegación ----------

    private sealed record Respuesta(byte[] Bytes, string Html, Uri Url, bool EsPdf);

    private async Task<Respuesta> GetAsync(Uri url, CancellationToken ct)
    {
        using HttpResponseMessage r = await _http.GetAsync(url, ct);
        return await LeerAsync(r, url, ct);
    }

    private async Task<Respuesta> PostAsync(Uri url, Dictionary<string, string> campos, Uri referer, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(campos) };
        solicitud.Headers.Referrer = referer;

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        return await LeerAsync(r, url, ct);
    }

    private static async Task<Respuesta> LeerAsync(HttpResponseMessage r, Uri url, CancellationToken ct)
    {
        byte[] bytes = await r.Content.ReadAsByteArrayAsync(ct);
        bool pdf = EsPdf(bytes);
        return new Respuesta(bytes, pdf ? "" : Encoding.UTF8.GetString(bytes), r.RequestMessage?.RequestUri ?? url, pdf);
    }

    /// <summary>Envía los formularios que la página manda sola (SAML, OAuth form_post). Se detiene en el captcha, un PDF o una página normal.</summary>
    private async Task<Respuesta> SeguirFormulariosAsync(Respuesta r, CancellationToken ct)
    {
        for (int i = 0; i < 8 && !r.EsPdf && !TieneCaptcha(r.Html); i++)
        {
            var doc = new HtmlDocument();
            doc.LoadHtml(r.Html);

            HtmlNode? form = doc.DocumentNode.SelectNodes("//form")?.FirstOrDefault(f => EsAutomatico(f, r.Html));

            if (form is null)
                break;

            string accion = HtmlEntity.DeEntitize(form.GetAttributeValue("action", ""));
            Uri destino = accion == "" ? r.Url : new Uri(r.Url, accion);

            r = form.GetAttributeValue("method", "get").Equals("post", StringComparison.OrdinalIgnoreCase)
                ? await PostAsync(destino, Campos(form, soloOcultos: true), r.Url, ct)
                : await GetAsync(ConQuery(destino, Campos(form, soloOcultos: true)), ct);
        }

        return r;
    }

    private async Task<Respuesta> EnviarBotonAsync(Respuesta r, HtmlNode form, HtmlNode boton, CancellationToken ct)
    {
        string accion = HtmlEntity.DeEntitize(form.GetAttributeValue("action", ""));
        Uri destino = accion == "" ? r.Url : new Uri(r.Url, accion);

        Dictionary<string, string> campos = Campos(form, soloOcultos: false);
        string nombre = HtmlEntity.DeEntitize(boton.GetAttributeValue("name", ""));

        if (nombre != "")
            campos[nombre] = HtmlEntity.DeEntitize(boton.GetAttributeValue("value", ""));

        return await PostAsync(destino, campos, r.Url, ct);
    }

    /// <summary>Iframe, embed, object o liga de la página que entregue un PDF.</summary>
    private async Task<byte[]?> PdfLigadoAsync(Respuesta r, CancellationToken ct)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        var ligas = new List<string>();

        foreach (HtmlNode n in doc.DocumentNode.SelectNodes("//iframe[@src]|//embed[@src]|//object[@data]") ?? Enumerable.Empty<HtmlNode>())
            ligas.Add(HtmlEntity.DeEntitize(n.GetAttributeValue("src", n.GetAttributeValue("data", ""))));

        foreach (HtmlNode a in doc.DocumentNode.SelectNodes("//a[@href]") ?? Enumerable.Empty<HtmlNode>())
        {
            string href = HtmlEntity.DeEntitize(a.GetAttributeValue("href", ""));
            string texto = (a.InnerText + " " + href).ToLowerInvariant();

            if (texto.Contains("pdf") || texto.Contains("descarg") || texto.Contains("imprimir"))
                ligas.Add(href);
        }

        foreach (string liga in ligas.Distinct())
        {
            if (liga == "" || liga.StartsWith('#') || liga.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (liga.StartsWith("data:application/pdf", StringComparison.OrdinalIgnoreCase))
                return PdfIncrustado(liga);

            if (!Uri.TryCreate(r.Url, liga, out Uri? url) || !EsDeLaAplicacion(url))
                continue;

            Respuesta ligado = await GetAsync(url, ct);

            if (ligado.EsPdf)
                return ligado.Bytes;

            if (PdfIncrustado(ligado.Html) is byte[] pdf)
                return pdf;
        }

        return null;
    }

    // ---------- lectura de páginas ----------

    private bool EsDeLaAplicacion(Uri url) => url.Host.Equals(Inicio.Host, StringComparison.OrdinalIgnoreCase);

    private static bool TieneCaptcha(string html) =>
        html.Contains("divCaptcha", StringComparison.OrdinalIgnoreCase) || html.Contains("userCaptcha", StringComparison.OrdinalIgnoreCase);

    private static bool EsPdf(byte[] bytes)
    {
        int limite = Math.Min(bytes.Length - 4, 1024);

        for (int i = 0; i < limite; i++)
        {
            if (bytes[i] == '%' && bytes[i + 1] == 'P' && bytes[i + 2] == 'D' && bytes[i + 3] == 'F')
                return true;

            if (bytes[i] is not ((byte)' ' or (byte)'\r' or (byte)'\n' or (byte)'\t' or 0xEF or 0xBB or 0xBF))
                return false;
        }

        return false;
    }

    /// <summary>PDF en base64 dentro de la página (data URI o variable de script).</summary>
    private static byte[]? PdfIncrustado(string html)
    {
        foreach (Match m in Regex.Matches(html, @"JVBERi0[A-Za-z0-9+/=\\\r\n]{200,}"))
        {
            string base64 = Regex.Replace(m.Value.Replace("\\/", "/").Replace("\\n", "").Replace("\\r", ""), @"[^A-Za-z0-9+/=]", "");
            base64 = base64.TrimEnd('=');
            base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');

            try
            {
                byte[] pdf = Convert.FromBase64String(base64);

                if (EsPdf(pdf))
                    return pdf;
            }
            catch (FormatException)
            {
                // No era base64 completo: se busca otro.
            }
        }

        return null;
    }

    /// <summary>El formulario y el botón que generan el documento ("Generar Constancia", "Descargar"…).</summary>
    private static (HtmlNode Form, HtmlNode Boton)? BotonGenerar(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        foreach (string palabra in new[] { "generar", "descargar", "consultar", "imprimir" })
        {
            foreach (HtmlNode boton in doc.DocumentNode.SelectNodes("//form//button|//form//input[@type='submit' or @type='button']") ?? Enumerable.Empty<HtmlNode>())
            {
                string texto = (boton.InnerText + " " + boton.GetAttributeValue("value", "")).ToLowerInvariant();

                if (!texto.Contains(palabra))
                    continue;

                HtmlNode? form = boton.Ancestors("form").FirstOrDefault();

                if (form is not null)
                    return (form, boton);
            }
        }

        return null;
    }

    private static bool EsAutomatico(HtmlNode form, string html)
    {
        List<HtmlNode> inputs = form.SelectNodes(".//input[@name]")?.ToList() ?? [];

        // Un botón visible (fuera de noscript) es de una pantalla normal, como "Generar Constancia".
        if (form.SelectSingleNode(".//select|.//textarea|.//button[not(ancestor::noscript)]") is not null)
            return false;

        if (inputs.Count == 0)
            return html.Contains(".submit()", StringComparison.OrdinalIgnoreCase);

        return inputs.All(i => i.GetAttributeValue("type", "text").ToLowerInvariant() is "hidden" or "submit");
    }

    /// <summary>Campos del formulario como los mandaría el navegador (sin botones).</summary>
    private static Dictionary<string, string> Campos(HtmlNode form, bool soloOcultos)
    {
        var campos = new Dictionary<string, string>();

        foreach (HtmlNode input in form.SelectNodes(".//input[@name]") ?? Enumerable.Empty<HtmlNode>())
        {
            string tipo = input.GetAttributeValue("type", "text").ToLowerInvariant();
            string nombre = HtmlEntity.DeEntitize(input.GetAttributeValue("name", ""));
            string valor = HtmlEntity.DeEntitize(input.GetAttributeValue("value", ""));

            if (tipo == "hidden")
                campos[nombre] = valor;
            else if (!soloOcultos && tipo is "text" or "email" or "number" or "date")
                campos[nombre] = valor;
            else if (!soloOcultos && tipo is "checkbox" or "radio" && input.Attributes["checked"] is not null)
                campos[nombre] = valor == "" ? "on" : valor;
        }

        if (!soloOcultos)
        {
            foreach (HtmlNode select in form.SelectNodes(".//select[@name]") ?? Enumerable.Empty<HtmlNode>())
            {
                HtmlNode? opcion = select.SelectSingleNode(".//option[@selected]") ?? select.SelectSingleNode(".//option");
                campos[HtmlEntity.DeEntitize(select.GetAttributeValue("name", ""))] =
                    HtmlEntity.DeEntitize(opcion?.GetAttributeValue("value", opcion.InnerText) ?? "");
            }
        }

        return campos;
    }

    private static Uri ConQuery(Uri url, Dictionary<string, string> campos)
    {
        if (campos.Count == 0)
            return url;

        string query = string.Join("&", campos.Select(c => $"{Uri.EscapeDataString(c.Key)}={Uri.EscapeDataString(c.Value)}"));
        return new Uri(url.GetLeftPart(UriPartial.Path) + "?" + query);
    }

    private static string MotivoRechazo(string html)
    {
        if (html.Contains("contraseña son incorrectos", StringComparison.OrdinalIgnoreCase) ||
            html.Contains("contrase&ntilde;a son incorrectos", StringComparison.OrdinalIgnoreCase))
        {
            return "El RFC o la contraseña (CIEC) son incorrectos.";
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        string? mensaje = doc.DocumentNode
            .SelectNodes("//*[@id='msgError' or contains(@class,'error') or contains(@class,'alert')]")?
            .Select(n => Regex.Replace(HtmlEntity.DeEntitize(n.InnerText), @"\s+", " ").Trim())
            .FirstOrDefault(t => t.Length is > 3 and < 300);

        return string.IsNullOrWhiteSpace(mensaje)
            ? "El SAT no aceptó el inicio de sesión: revisa el captcha e intenta de nuevo."
            : $"El SAT no aceptó el inicio de sesión: {mensaje}";
    }

    private void Diagnostico(string nombre, Respuesta r)
    {
        if (_carpetaDiagnostico is null)
            return;

        try
        {
            Directory.CreateDirectory(_carpetaDiagnostico);

            if (r.EsPdf)
                File.WriteAllText(Path.Combine(_carpetaDiagnostico, nombre), $"<!-- {r.Url} -->\nPDF de {r.Bytes.Length:N0} bytes");
            else
                File.WriteAllText(Path.Combine(_carpetaDiagnostico, nombre), $"<!-- {r.Url} -->\n{r.Html}");
        }
        catch (IOException)
        {
            // El diagnóstico nunca debe interrumpir la descarga.
        }
    }

    private static HttpClient CrearCliente()
    {
        var manejador = new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All
        };

        var cliente = new HttpClient(manejador) { Timeout = TimeSpan.FromMinutes(3) };

        cliente.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
        cliente.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es-MX,es;q=0.9");

        return cliente;
    }
}
