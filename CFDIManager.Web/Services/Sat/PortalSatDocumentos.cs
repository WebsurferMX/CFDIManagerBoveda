using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Constancia de situación fiscal y opinión de cumplimiento desde el portal del SAT con RFC, CIEC
/// y captcha, o con la e.firma sin captcha (<see cref="DescargarConFielAsync"/>). Cada documento tiene su propio
/// inicio de sesión (captcha nuevo por descarga).
/// </summary>
public sealed class PortalSatDocumentos : IDisposable
{
    public const string Constancia = "CONSTANCIA";
    public const string Opinion = "OPINION";

    // La constancia se genera en la aplicación de "Reimprime tus acuses del RFC" (botón Generar Constancia), la que el
    // portal de wwwmat carga en su marco como ConsultaTramite.jsf?idSessionBit=…; accesoC crea ese idSessionBit.
    // Otras entradas fallan: accesoC → IdcGeneraConstancia.jsf ("… ECOE3"), ConsultaTramite.jsf sin idSessionBit
    // ("Faltan datos en la sesión") y la página de wwwmat, que pasa por /app/seg y rechaza la entrega SAML2 (error.seg.0001).
    private const string UrlConstancia = "https://rfcampc.siat.sat.gob.mx/app/seg/cont/accesoC?url=/PTSC/IdcSiat/autc/ReimpresionTramite/ConsultaTramite.jsf";
    private const string UrlOpinion = "https://ptsc32d.clouda.sat.gob.mx/?/reporteOpinion32DContribuyente";

    /// <summary>Visor de comprobantes de nómina del patrón (login loginda, WS-Federation, id=ciec).</summary>
    public const string VisorNomina = "VISOR_NOMINA";
    private const string UrlVisorNomina = "https://ptscdanvisoret.clouda.sat.gob.mx/";

    /// <summary>Buzón Tributario (Mis comunicados y Mis notificaciones del portal wwwmat; login login.siat, mat-ptsc-totp).</summary>
    public const string Buzon = "BUZON";
    private const string UrlBuzon = "https://wwwmat.sat.gob.mx/app/seg/faces/pages/lanzador.jsf?url=/iniciar-expediente/mis-comunicados/&tipoLogeo=c&target=principal&hostServer=https://wwwmat.sat.gob.mx";
    private const string UrlBuzonNotificaciones = "https://wwwmat.sat.gob.mx/app/seg/faces/pages/lanzador.jsf?url=/iniciar-expediente/mis-notificaciones/&tipoLogeo=c&target=principal&hostServer=https://wwwmat.sat.gob.mx";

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

    private Uri Inicio => new(_documento switch { Opinion => UrlOpinion, VisorNomina => UrlVisorNomina, Buzon => UrlBuzon, _ => UrlConstancia });

    private string Prefijo => _documento switch { Opinion => "opinion", VisorNomina => "visor", Buzon => "buzon", _ => "constancia" };

    /// <summary>Sesión nueva para el documento (<see cref="Constancia"/>, <see cref="Opinion"/> o <see cref="VisorNomina"/>); regresa el captcha como data URI.</summary>
    public async Task<string> ObtenerCaptchaAsync(string documento, CancellationToken ct = default)
    {
        Respuesta r = await AbrirLoginAsync(documento, ct);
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
    public async Task<byte[]> DescargarAsync(string rfc, string ciec, string captcha, CancellationToken ct = default) =>
        await DocumentoAsync(await IniciarSesionAsync(rfc, ciec, captcha, ct), ct);

    /// <summary>
    /// Entra con la e.firma (sin captcha) y regresa el PDF del documento (<see cref="Constancia"/> u <see cref="Opinion"/>).
    /// El login firma "tokenuuid|RFC|número de certificado" con la llave (RSA-SHA1) como la página certform del SAT.
    /// </summary>
    public async Task<byte[]> DescargarConFielAsync(string documento, FielSat fiel, CancellationToken ct = default) =>
        await DocumentoAsync(await EntrarConFielAsync(documento, fiel, ct), ct);

    /// <summary>Login con la e.firma (sin captcha) hasta la aplicación del documento.</summary>
    private async Task<Respuesta> EntrarConFielAsync(string documento, FielSat fiel, CancellationToken ct)
    {
        Respuesta login = await AbrirLoginAsync(documento, ct);
        Diagnostico($"{Prefijo}-1-login.html", login);

        Uri urlFiel = BotonFiel(login)
            ?? throw new InvalidOperationException("El SAT no mostró la opción de e.firma; intenta de nuevo en unos minutos.");

        // La pantalla de e.firma no se pasa por SeguirFormulariosAsync: su certform (solo campos ocultos) se enviaría vacío.
        // Sin Referer (la página del login, como el clic del navegador) el SAT la responde vacía.
        Respuesta pantalla = await GetAsync(urlFiel, ct, referer: login.Url);

        for (int i = 0; i < 2 && !pantalla.Html.Contains("certform", StringComparison.OrdinalIgnoreCase); i++)
            pantalla = await GetAsync(urlFiel, ct, referer: login.Url);

        Diagnostico($"{Prefijo}-1-efirma.html", pantalla);

        var doc = new HtmlDocument();
        doc.LoadHtml(pantalla.Html);

        HtmlNode form = doc.DocumentNode.SelectSingleNode("//form[@id='certform' or @name='certform']")
            ?? throw new InvalidOperationException("El SAT no mostró la pantalla de e.firma; intenta de nuevo en unos minutos.");

        string uuid = HtmlEntity.DeEntitize(doc.DocumentNode.SelectSingleNode("//input[@id='tokenuuid']")?.GetAttributeValue("value", "") ?? "");

        if (uuid == "")
            throw new InvalidOperationException("La pantalla de e.firma del SAT no trae el identificador de sesión; intenta de nuevo.");

        string cadena = $"{uuid}|{fiel.Rfc}|{fiel.NumeroCertificado}";
        string firma = Base64(fiel.Firmar(cadena));

        Dictionary<string, string> campos = Campos(form, soloOcultos: true);
        campos["token"] = Base64($"{Base64(cadena)}#{firma}");
        campos["fert"] = fiel.VenceUtcTime;

        string accion = HtmlEntity.DeEntitize(form.GetAttributeValue("action", ""));
        Uri destino = accion == "" ? pantalla.Url : new Uri(pantalla.Url, accion);

        Respuesta r = await PostAsync(destino, campos, pantalla.Url, ct);
        Diagnostico($"{Prefijo}-2-login.html", r);

        if (!r.EsPdf && (r.Html.Contains("certform", StringComparison.OrdinalIgnoreCase) || TieneCaptcha(r.Html)))
            throw new InvalidOperationException(MotivoRechazoFiel(r.Html));

        return await EntrarAplicacionAsync(r, ct);

        static string Base64(string texto) => Convert.ToBase64String(Encoding.UTF8.GetBytes(texto));
    }

    /// <summary>
    /// Buzón Tributario con la e.firma: abre Mis comunicados y Mis notificaciones con la misma sesión y lee sus tablas.
    /// Cada pantalla (y sus marcos) queda en el diagnóstico (buzon-4-*, buzon-5-*) para ajustar la lectura.
    /// </summary>
    public async Task<BuzonTributarioSat> LeerBuzonConFielAsync(FielSat fiel, CancellationToken ct = default)
    {
        Respuesta comunicados = await EntrarConFielAsync(Buzon, fiel, ct);
        var buzon = new BuzonTributarioSat();

        comunicados = await PantallaBuzonAsync(comunicados, "mis-comunicados", Inicio, "buzon-4-comunicados", ct);
        buzon.Comunicados = await LeerTablasBuzonAsync(comunicados, "buzon-4-comunicados", ct);

        Respuesta notificaciones = await PantallaBuzonAsync(null, "mis-notificaciones", new Uri(UrlBuzonNotificaciones), "buzon-5-notificaciones", ct);
        buzon.Notificaciones = await LeerTablasBuzonAsync(notificaciones, "buzon-5-notificaciones", ct);

        buzon.Leido = DateTime.Now;
        return buzon;
    }

    /// <summary>La pantalla del buzón (ya con sesión): si la entrada no terminó en ella, se pide por el lanzador.</summary>
    private async Task<Respuesta> PantallaBuzonAsync(Respuesta? actual, string ruta, Uri lanzador, string diagnostico, CancellationToken ct)
    {
        Respuesta r = actual ?? await SeguirFormulariosAsync(await GetAsync(lanzador, ct), ct);

        if (!r.Url.AbsoluteUri.Contains(ruta, StringComparison.OrdinalIgnoreCase))
        {
            Diagnostico($"{diagnostico}-entrada.html", r);
            r = await SeguirFormulariosAsync(await GetAsync(new Uri($"https://wwwmat.sat.gob.mx/iniciar-expediente/{ruta}/"), ct, referer: r.Url), ct);
        }

        Diagnostico($"{diagnostico}.html", r);

        if (TieneCaptcha(r.Html) || r.Html.Contains("certform", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El SAT pidió iniciar sesión otra vez al abrir el Buzón Tributario. Intenta de nuevo.");

        return r;
    }

    /// <summary>
    /// Renglones de las tablas de la pantalla y de sus marcos (el portal carga las aplicaciones en iframes).
    /// También guarda los scripts propios de la aplicación para el diagnóstico.
    /// </summary>
    private async Task<List<RenglonBuzon>> LeerTablasBuzonAsync(Respuesta r, string diagnostico, CancellationToken ct)
    {
        List<RenglonBuzon> renglones = BuzonTributarioSat.LeerTablas(r.Html, r.Url);
        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        int n = 0;

        foreach (HtmlNode marco in doc.DocumentNode.SelectNodes("//iframe[@src]")?.Take(3) ?? Enumerable.Empty<HtmlNode>())
        {
            string src = HtmlEntity.DeEntitize(marco.GetAttributeValue("src", ""));

            if (src == "" || src.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || !Uri.TryCreate(r.Url, src, out Uri? url))
                continue;

            try
            {
                Respuesta m = await SeguirFormulariosAsync(await GetAsync(url, ct, referer: r.Url), ct);
                Diagnostico($"{diagnostico}-marco-{++n}.html", m);
                renglones.AddRange(BuzonTributarioSat.LeerTablas(m.Html, m.Url));
                await GuardarScriptsAsync(m, $"{diagnostico}-marco-{n}", ct);
            }
            catch (HttpRequestException)
            {
                // Un marco que no abre no impide leer los demás.
            }
        }

        await GuardarScriptsAsync(r, diagnostico, ct);
        return renglones;
    }

    /// <summary>Diagnóstico: los scripts propios de la pantalla (no los comunes del portal), para ver cómo pide sus datos.</summary>
    private async Task GuardarScriptsAsync(Respuesta r, string diagnostico, CancellationToken ct)
    {
        if (_carpetaDiagnostico is null || r.EsPdf)
            return;

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        List<Uri> scripts = (doc.DocumentNode.SelectNodes("//script[@src]") ?? Enumerable.Empty<HtmlNode>())
            .Select(s => Uri.TryCreate(r.Url, HtmlEntity.DeEntitize(s.GetAttributeValue("src", "")), out Uri? u) ? u : null)
            .OfType<Uri>()
            .Where(u => u.Host.EndsWith("sat.gob.mx", StringComparison.OrdinalIgnoreCase) && !u.AbsolutePath.StartsWith("/satys/", StringComparison.OrdinalIgnoreCase)
                        && !Regex.IsMatch(u.AbsolutePath, @"jquery|bootstrap|polyfill|datatables|moment", RegexOptions.IgnoreCase))
            .Distinct()
            .Take(6)
            .ToList();

        File.WriteAllLines(Path.Combine(_carpetaDiagnostico, $"{diagnostico}-scripts.txt"),
            (doc.DocumentNode.SelectNodes("//script[@src]") ?? Enumerable.Empty<HtmlNode>()).Select(s => s.GetAttributeValue("src", "")));

        int n = 0;

        foreach (Uri script in scripts)
        {
            try
            {
                Respuesta js = await GetAsync(script, ct, referer: r.Url);

                if (js.Bytes.Length < 3_000_000)
                    File.WriteAllText(Path.Combine(_carpetaDiagnostico, $"{diagnostico}-script-{++n}.js.txt"), $"// {script}\n{js.Html}");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                // Solo diagnóstico.
            }
        }
    }

    /// <summary>Sesión nueva hasta la pantalla de login del SAT (la del captcha, que también tiene el botón de e.firma).</summary>
    private async Task<Respuesta> AbrirLoginAsync(string documento, CancellationToken ct)
    {
        _http.Dispose();
        _http = CrearCliente();
        _documento = documento is Opinion or VisorNomina or Buzon ? documento : Constancia;
        _accionLogin = null;

        Respuesta r = await GetAsync(Inicio, ct);
        r = await SeguirFormulariosAsync(r, ct);

        // El login del SAT a veces responde vacío la primera vez (aún sin cookies): se vuelve a pedir.
        for (int i = 0; i < 2 && !TieneCaptcha(r.Html); i++)
        {
            r = await GetAsync(r.Url, ct);
            r = await SeguirFormulariosAsync(r, ct);
        }

        return r;
    }

    /// <summary>Destino del botón e.firma del login ($('#buttonFiel').click → location href); cambia según la aplicación.</summary>
    private static Uri? BotonFiel(Respuesta r)
    {
        int i = r.Html.IndexOf("#buttonFiel", StringComparison.OrdinalIgnoreCase);

        if (i < 0)
            return null;

        Match m = Regex.Match(r.Html[i..Math.Min(r.Html.Length, i + 4000)], @"attr\(\s*['""]href['""]\s*,\s*['""]([^'""]+)['""]");
        return m.Success && Uri.TryCreate(r.Url, HtmlEntity.DeEntitize(m.Groups[1].Value), out Uri? u) ? u : null;
    }

    private static string MotivoRechazoFiel(string html)
    {
        // La pantalla de e.firma regresa con var error = '…' (Certificado Revocado, Certificado Caduco…).
        Match m = Regex.Match(html, @"var\s+error\s*=\s*['""]([^'""]+)['""]");
        string motivo = m.Success ? HtmlEntity.DeEntitize(m.Groups[1].Value).Trim() : "";

        return motivo switch
        {
            "Certificado Revocado" => "El SAT no aceptó la e.firma: está revocada.",
            "Certificado Caduco" => "El SAT no aceptó la e.firma: ya no está vigente.",
            "" => "El SAT no aceptó la e.firma. Revisa que sea la vigente en Accesos SAT o usa el botón Captcha.",
            _ => $"El SAT no aceptó la e.firma: {motivo}"
        };
    }

    /// <summary>Con la sesión ya en la aplicación, el PDF del documento.</summary>
    private async Task<byte[]> DocumentoAsync(Respuesta r, CancellationToken ct)
    {
        if (r.EsPdf)
            return r.Bytes;

        if (_documento == Opinion)
            return await OpinionPdfAsync(r, ct);

        // La pantalla puede traer el PDF incrustado, una liga al PDF o un botón para generarlo.
        for (int paso = 0; paso < 3; paso++)
        {
            if (PdfIncrustado(r.Html) is byte[] incrustado)
                return incrustado;

            // "Reimprime tus acuses del RFC" carga la aplicación en un marco: se abre como lo hace el navegador.
            if (BotonGenerar(r.Html) is null && MarcoDeLaAplicacion(r) is Uri marco)
            {
                r = await SeguirFormulariosAsync(await GetAsync(marco, ct), ct);
                Diagnostico($"{Prefijo}-3-marco-{paso + 1}.html", r);

                if (r.EsPdf)
                    return r.Bytes;

                continue;
            }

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
    /// Visor de nómina del patrón: entra con el captcha, manda la consulta global del ejercicio (formulario ajax de
    /// Home/Inicio; responde con la pantalla Home/Constancia) y lee las tablas mes por mes de sueldos y asimilados.
    /// </summary>
    public async Task<VisorNominaSat> LeerVisorNominaAsync(string rfc, string ciec, string captcha, int ejercicio, CancellationToken ct = default)
    {
        if (_documento != VisorNomina)
            throw new InvalidOperationException("Pide primero el captcha del visor de nómina.");

        Respuesta r = await IniciarSesionAsync(rfc, ciec, captcha, ct);

        using var solicitud = new HttpRequestMessage(HttpMethod.Post, new Uri(r.Url, "/Home/ConsultaInformacion"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["TipoConsulta"] = "0", ["Ejercicio"] = ejercicio.ToString() })
        };
        solicitud.Headers.Referrer = r.Url;
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

        using HttpResponseMessage http = await _http.SendAsync(solicitud, ct);
        Respuesta consulta = await LeerAsync(http, solicitud.RequestUri!, ct);
        Diagnostico($"visor-4-consulta-{ejercicio}.html", consulta);

        VisorNominaSat visor = VisorNominaSat.Leer(consulta.Html, ejercicio);

        // Botón "Detalle anual" de la consulta y, dentro de él, el botón "Detalle mensual" y el PDF de cada pantalla.
        Respuesta? detalle = await FormularioVisorAsync(consulta, "DetalleAnualCFDIParametros", $"visor-5-detalle-{ejercicio}.html", ct);
        VisorNominaSat resultado = VisorNominaSat.Leer(consulta.Html, ejercicio, detalle?.Html ?? "", visor.Consultado);
        resultado.PdfAcumuladoAnual = await PdfAcumuladoAnualAsync(consulta, $"visor-6-acumulado-{ejercicio}.pdf", ct);
        if (detalle is null)
            return resultado;

        resultado.PdfDetalleAnual = await PdfVisorAsync(detalle, $"visor-6-detalle-{ejercicio}.pdf", ct);
        Respuesta? mensual = await FormularioVisorAsync(detalle, "DetalleMensualCFDIParametros", $"visor-7-mensual-{ejercicio}.html", ct);
        if (mensual is not null)
        {
            resultado.HtmlMensual = mensual.Html;
            resultado.PdfDetalleMensual = await PdfDetalleMensualAsync(mensual, $"visor-8-mensual-{ejercicio}.pdf", ct);
        }

        return resultado;
    }

    /// <summary>
    /// Botones "Detalle anual" y "Detalle mensual" del visor: formularios ajax con campos ocultos que cifra el SAT (rfc,
    /// ejercicio, periodo…); se reenvían tal cual. Null si no está el formulario o no se pudo abrir.
    /// </summary>
    private async Task<Respuesta?> FormularioVisorAsync(Respuesta origen, string accion, string diagnostico, CancellationToken ct)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(origen.Html);
        HtmlNode? form = doc.DocumentNode.SelectSingleNode($"//form[contains(@action,'{accion}')]");
        if (form is null)
            return null;

        try
        {
            var destino = new Uri(origen.Url, HtmlEntity.DeEntitize(form.GetAttributeValue("action", "")));
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, destino) { Content = new FormUrlEncodedContent(Campos(form, soloOcultos: true)) };
            solicitud.Headers.Referrer = origen.Url;
            solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

            using HttpResponseMessage http = await _http.SendAsync(solicitud, ct);
            Respuesta r = await LeerAsync(http, destino, ct);
            Diagnostico(diagnostico, r);
            return http.IsSuccessStatusCode && !r.EsPdf && !r.Url.AbsolutePath.Contains("/Error/", StringComparison.OrdinalIgnoreCase) ? r : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ícono PDF del "Acumulado Anual Total" (Home/Constancia, reporte "Vista anual acumulada"):
    /// onclick="descargaAcumuladoAnual({…JSON…}, ejercicio, ejercicioJson)" y la función hace
    /// $.redirect('/GeneraArchivo/GenerarConstanciaJSON', { documento }) si ejercicio ≥ ejercicioJson, si no
    /// '/GeneraArchivo/GenerarConstancia'. Null si el SAT no regresa un PDF.
    /// </summary>
    internal static (string Url, Dictionary<string, string> Campos)? SolicitudAcumuladoAnual(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        HtmlNode? icono = doc.DocumentNode.SelectSingleNode("//*[@id='acumuladoAnual'][@onclick]");
        if (icono is null)
            return null;

        Match llamada = Regex.Match(HtmlEntity.DeEntitize(icono.GetAttributeValue("onclick", "")),
            @"^\s*(\w+)\s*\(\s*(\{.*\})\s*,\s*(\d+)\s*,\s*(\d+)\s*\)", RegexOptions.Singleline);
        if (!llamada.Success)
            return null;

        // Cuerpo de la función: primer $.redirect para ejercicio ≥ ejercicioJson, segundo para los anteriores.
        Match funcion = Regex.Match(html, $@"{llamada.Groups[1].Value}\s*=\s*function\s*\([^)]*\)\s*\{{(.*?)\}};", RegexOptions.Singleline);
        var urls = Regex.Matches(funcion.Success ? funcion.Groups[1].Value : "", @"\$\.redirect\(\s*['""]([^'""]+)['""]")
            .Select(m => m.Groups[1].Value).ToList();
        if (urls.Count == 0)
            return null;
        bool json = int.Parse(llamada.Groups[3].Value) >= int.Parse(llamada.Groups[4].Value);
        string url = json || urls.Count == 1 ? urls[0] : urls[1];

        JsonNode? datos;
        try { datos = JsonNode.Parse(llamada.Groups[2].Value); }
        catch (JsonException) { return null; }
        if (datos is null)
            return null;

        return (url, new Dictionary<string, string>
        {
            ["documento"] = datos.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping })
        });
    }

    private Task<byte[]?> PdfAcumuladoAnualAsync(Respuesta pantalla, string diagnostico, CancellationToken ct) =>
        PedirPdfAsync(pantalla, SolicitudAcumuladoAnual(pantalla.Html), diagnostico, ct);

    /// <summary>Manda el formulario de un ícono PDF del visor (como $.redirect, POST normal) y regresa el PDF o null.</summary>
    private async Task<byte[]?> PedirPdfAsync(Respuesta pantalla, (string Url, Dictionary<string, string> Campos)? pedido, string diagnostico, CancellationToken ct)
    {
        if (pedido is not { } p)
            return null;

        try
        {
            var destino = new Uri(pantalla.Url, p.Url);
            using var solicitud = new HttpRequestMessage(HttpMethod.Post, destino) { Content = new FormUrlEncodedContent(p.Campos) };
            solicitud.Headers.Referrer = pantalla.Url;

            using HttpResponseMessage http = await _http.SendAsync(solicitud, ct);
            Respuesta r = await LeerAsync(http, destino, ct);
            Diagnostico(diagnostico, r);
            return r.EsPdf ? r.Bytes : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ícono PDF del "Detalle mensual": generarReporteMensual(false) arma var dcto = JSON.stringify({…datos del reporte…}) y
    /// hace $.redirect('/GeneraArchivo/GenerarDetalleMensual', { DatosReporte, esExcel, periodoInicial, periodoFinal,
    /// esRetenedor: true }). El periodo sale del mismo JSON. Null si el SAT no regresa un PDF.
    /// </summary>
    internal static (string Url, Dictionary<string, string> Campos)? SolicitudDetalleMensual(string html)
    {
        Match m = Regex.Match(html,
            @"function\s+generarReporteMensual\b.*?JSON\.stringify\((\{.*?\})\);?\s*\$\.redirect\(\s*['""]([^'""]+)['""]", RegexOptions.Singleline);
        if (!m.Success)
            return null;

        JsonNode? datos;
        try { datos = JsonNode.Parse(m.Groups[1].Value); }
        catch (JsonException) { return null; }
        if (datos is null)
            return null;

        string inicial = datos["PeriodoInicial"]?.ToJsonString() ?? "1", final = datos["PeriodoFinal"]?.ToJsonString() ?? "12";
        return (m.Groups[2].Value, new Dictionary<string, string>
        {
            ["DatosReporte"] = datos.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
            ["esExcel"] = "false",
            ["periodoInicial"] = inicial,
            ["periodoFinal"] = final,
            ["esRetenedor"] = "true"
        });
    }

    private Task<byte[]?> PdfDetalleMensualAsync(Respuesta pantalla, string diagnostico, CancellationToken ct) =>
        PedirPdfAsync(pantalla, SolicitudDetalleMensual(pantalla.Html), diagnostico, ct);

    /// <summary>
    /// Ícono PDF de una pantalla del visor: onclick="funcion({'Campo': 'valor cifrado', …})" y la función hace
    /// $.redirect('/GeneraArchivo/…', { documento: JSON.stringify(objeto) }, "POST"). Se manda lo mismo; null si el SAT no
    /// regresa un PDF.
    /// </summary>
    private async Task<byte[]?> PdfVisorAsync(Respuesta pantalla, string diagnostico, CancellationToken ct)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(pantalla.Html);

        foreach (HtmlNode icono in doc.DocumentNode.SelectNodes("//*[@onclick]") ?? Enumerable.Empty<HtmlNode>())
        {
            Match llamada = Regex.Match(HtmlEntity.DeEntitize(icono.GetAttributeValue("onclick", "")), @"^\s*(\w+)\s*\(\s*(\{.*\})\s*\)", RegexOptions.Singleline);
            if (!llamada.Success)
                continue;

            Match funcion = Regex.Match(pantalla.Html,
                $@"function\s+{llamada.Groups[1].Value}\s*\([^)]*\)\s*\{{[^}}]*?\$\.redirect\(\s*['""]([^'""]+)['""]\s*,\s*\{{\s*(\w+)\s*:", RegexOptions.Singleline);
            if (!funcion.Success)
                continue;

            // Mismo orden de campos que el objeto de la página; los valores van tal cual (ya vienen cifrados y codificados).
            var campos = new Dictionary<string, string>();
            foreach (Match par in Regex.Matches(llamada.Groups[2].Value, @"'([^']*)'\s*:\s*'([^']*)'"))
                campos[par.Groups[1].Value] = par.Groups[2].Value;
            string json = JsonSerializer.Serialize(campos, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

            try
            {
                var destino = new Uri(pantalla.Url, funcion.Groups[1].Value);
                using var solicitud = new HttpRequestMessage(HttpMethod.Post, destino)
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string> { [funcion.Groups[2].Value] = json })
                };
                solicitud.Headers.Referrer = pantalla.Url;

                using HttpResponseMessage http = await _http.SendAsync(solicitud, ct);
                Respuesta r = await LeerAsync(http, destino, ct);
                Diagnostico(diagnostico, r);
                if (r.EsPdf)
                    return r.Bytes;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
            }
        }

        return null;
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

        return await EntrarAplicacionAsync(r, ct);
    }

    /// <summary>Después del login (CIEC o e.firma), sigue la entrega de la sesión hasta la aplicación del documento.</summary>
    private async Task<Respuesta> EntrarAplicacionAsync(Respuesta r, CancellationToken ct)
    {
        // El SAT entrega la sesión a la aplicación con formularios que se envían solos.
        r = await SeguirFormulariosAsync(r, ct);

        if (!r.EsPdf && !EsDeLaAplicacion(r.Url))
        {
            r = await GetAsync(Inicio, ct);
            r = await SeguirFormulariosAsync(r, ct);
        }

        // accesoC puede rechazar la primera entrega SAML2 ("Existió un problema con tu autenticación", error.seg.0001);
        // con la sesión del SAT ya abierta se entra otra vez como lo haría el navegador al recargar.
        if (!r.EsPdf && r.Url.AbsolutePath.EndsWith("/Error.jsf", StringComparison.OrdinalIgnoreCase))
        {
            Diagnostico($"{Prefijo}-3-error.html", r);
            r = await SeguirFormulariosAsync(await GetAsync(Inicio, ct), ct);
        }

        Diagnostico($"{Prefijo}-3-aplicacion.html", r);

        if (!r.EsPdf && !EsDeLaAplicacion(r.Url))
            throw new InvalidOperationException("El SAT aceptó el inicio de sesión pero no abrió la aplicación. Intenta de nuevo.");

        return r;
    }

    public void Dispose() => _http.Dispose();

    // ---------- navegación ----------

    private sealed record Respuesta(byte[] Bytes, string Html, Uri Url, bool EsPdf);

    private async Task<Respuesta> GetAsync(Uri url, CancellationToken ct, Uri? referer = null)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Get, url);
        solicitud.Headers.Referrer = referer;

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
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
            // Cada página intermedia queda en el diagnóstico (formularios SAML, scripts que el navegador ejecuta).
            Diagnostico($"{Prefijo}-paso-{++_paso:00}.html", r);

            var doc = new HtmlDocument();
            doc.LoadHtml(r.Html);

            // Página que redirige por script (el login de la constancia: window.location.href='…/idff/sso?sid=0'; el portal:
            // lanzador.jsf antes del <html>): ese salto entrega la sesión a la aplicación y va antes que cualquier formulario.
            if (RedireccionScript(r) is Uri script)
            {
                r = await GetAsync(script, ct);
                continue;
            }

            // Los formularios que se envían solos (SAML, form_post) vienen en páginas cortas; en una página del portal
            // los formularios ocultos son del buscador o de favoritos.
            HtmlNode? form = r.Html.Length > 20000 ? null : doc.DocumentNode.SelectNodes("//form")?.FirstOrDefault(f => EsAutomatico(f, r.Html));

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

        string onclick = HtmlEntity.DeEntitize(boton.GetAttributeValue("onclick", ""));

        // Botón ajax de PrimeFaces ("Generar Constancia" de Reimpresión de acuses): manda la petición parcial y, al
        // terminar, el navegador abre en otra ventana la página que entrega el documento (window.open('…IdcGeneraConstancia.jsf')).
        if (onclick.Contains("PrimeFaces.ab", StringComparison.Ordinal) && nombre != "")
        {
            campos[nombre] = nombre;
            campos["javax.faces.partial.ajax"] = "true";
            campos["javax.faces.source"] = nombre;
            campos["javax.faces.partial.execute"] = "@all";

            using var solicitud = new HttpRequestMessage(HttpMethod.Post, destino) { Content = new FormUrlEncodedContent(campos) };
            solicitud.Headers.Referrer = r.Url;
            solicitud.Headers.Add("Faces-Request", "partial/ajax");
            solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

            using HttpResponseMessage http = await _http.SendAsync(solicitud, ct);
            Respuesta parcial = await LeerAsync(http, destino, ct);
            Diagnostico($"{Prefijo}-4-ajax.html", parcial);

            if (parcial.EsPdf)
                return parcial;

            Match ventana = Regex.Match(onclick, @"window\.open\(\s*['""]([^'""]+)['""]");

            return ventana.Success
                ? await SeguirFormulariosAsync(await GetAsync(new Uri(r.Url, ventana.Groups[1].Value), ct), ct)
                : parcial;
        }

        if (nombre != "")
            campos[nombre] = HtmlEntity.DeEntitize(boton.GetAttributeValue("value", ""));

        return await PostAsync(destino, campos, r.Url, ct);
    }

    /// <summary>
    /// Opinión de cumplimiento: la pantalla de ptsc32d es una aplicación Angular (single-spa) que pide el PDF por JSON con
    /// la sesión de cookies, como el componente del contribuyente: Autorizacion/ConsultarEncabezado (RfcUsuario, RfcCorto)
    /// y RespuestaCompleta/ObtenerRespuestaCompletaPdf (ContenidoBase64).
    /// </summary>
    private async Task<byte[]> OpinionPdfAsync(Respuesta r, CancellationToken ct)
    {
        JsonNode? encabezado = await JsonSatAsync(r.Url, "Autorizacion/ConsultarEncabezado",
            new JsonObject { ["IdCorrelacion"] = Guid.NewGuid().ToString() }, "opinion-4-encabezado.json", ct);

        string rfc = encabezado?["RfcUsuario"]?.GetValue<string>() ?? "";
        string rfcCorto = encabezado?["RfcCorto"]?.GetValue<string>() ?? "";

        if (rfc == "")
            throw new InvalidOperationException("El SAT abrió la opinión de cumplimiento pero no regresó el RFC de la sesión. Intenta de nuevo.");

        JsonNode? pdf = await JsonSatAsync(r.Url, "RespuestaCompleta/ObtenerRespuestaCompletaPdf", new JsonObject
        {
            ["canal"] = "G",
            ["curp"] = "",
            ["idCorrelacion"] = Guid.NewGuid().ToString(),
            ["ip"] = "127.0.0.1",
            ["rfc"] = rfc,
            ["tipoConsulta"] = "COMPLETA",
            ["tipoReporte"] = "32D",
            ["usuario"] = rfc,
            ["rfcCorto"] = rfcCorto
        }, "opinion-5-pdf.json", ct);

        string base64 = pdf?["ContenidoBase64"]?.GetValue<string>() ?? "";

        if (base64 != "")
        {
            byte[] bytes = Convert.FromBase64String(base64);

            if (EsPdf(bytes))
                return bytes;
        }

        string mensaje = pdf?["Respuesta"]?["Mensaje"]?.GetValue<string>() ?? "";
        throw new InvalidOperationException(mensaje != ""
            ? $"El SAT no generó la opinión de cumplimiento: {mensaje}"
            : "El SAT abrió la opinión de cumplimiento pero no entregó el PDF. Intenta de nuevo más tarde.");
    }

    /// <summary>POST JSON a un servicio del sitio (como HttpClient de Angular); guarda la respuesta en el diagnóstico.</summary>
    private async Task<JsonNode?> JsonSatAsync(Uri sitio, string ruta, JsonObject cuerpo, string diagnostico, CancellationToken ct)
    {
        Uri url = new(new Uri(sitio.GetLeftPart(UriPartial.Authority) + "/"), ruta);

        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(cuerpo.ToJsonString(), Encoding.UTF8, "application/json")
        };
        solicitud.Headers.Accept.ParseAdd("application/json");
        solicitud.Headers.Referrer = sitio;
        solicitud.Headers.TryAddWithoutValidation("Origin", sitio.GetLeftPart(UriPartial.Authority));

        using HttpResponseMessage http = await _http.SendAsync(solicitud, ct);
        Respuesta respuesta = await LeerAsync(http, url, ct);

        // El PDF en base64 no se guarda completo en el diagnóstico.
        Diagnostico(diagnostico, respuesta with { Html = Regex.Replace(respuesta.Html, @"(""ContenidoBase64""\s*:\s*"")([^""]{40})[^""]*", "$1$2…") });

        try
        {
            return JsonNode.Parse(respuesta.Html);
        }
        catch (JsonException)
        {
            return null;
        }
    }
    /// <summary>Iframe con una página de un sitio del SAT (no un PDF), o null.</summary>
    private Uri? MarcoDeLaAplicacion(Respuesta r)
    {
        if (r.EsPdf)
            return null;

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        return (doc.DocumentNode.SelectNodes("//iframe[@src]") ?? Enumerable.Empty<HtmlNode>())
            .Select(n => HtmlEntity.DeEntitize(n.GetAttributeValue("src", "")))
            .Where(s => s != "" && !s.StartsWith("about:", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                        && !s.Contains(".pdf", StringComparison.OrdinalIgnoreCase))
            .Select(s => Uri.TryCreate(r.Url, s, out Uri? u) ? u : null)
            .FirstOrDefault(u => u is not null && u.Host.EndsWith("sat.gob.mx", StringComparison.OrdinalIgnoreCase));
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

    // La constancia pasa de wwwmat a la aplicación del RFC (rfcampc) dentro de un marco: cualquier sitio del SAT cuenta.
    private bool EsDeLaAplicacion(Uri url) =>
        url.Host.Equals(Inicio.Host, StringComparison.OrdinalIgnoreCase) ||
        (_documento == Constancia && url.Host.EndsWith(".sat.gob.mx", StringComparison.OrdinalIgnoreCase) && !url.Host.StartsWith("login", StringComparison.OrdinalIgnoreCase));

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

    /// <summary>
    /// Destino de (top|window).location(.href) = '…' en una página corta, o antes del &lt;html&gt; de una página grande
    /// ("Reimprime tus acuses del RFC" manda primero a lanzador.jsf, que registra la sesión, y al volver muestra el marco). Null si no hay.
    /// </summary>
    private static Uri? RedireccionScript(Respuesta r)
    {
        if (r.EsPdf)
            return null;

        string texto = r.Html;

        if (texto.Length > 4000)
        {
            int inicio = Regex.Match(texto, @"<!doctype|<html", RegexOptions.IgnoreCase) is { Success: true } h ? h.Index : 0;
            texto = texto[..inicio];
        }

        Match m = Regex.Match(texto, @"(?:top|window|self|document)\.location(?:\.href)?\s*=\s*['""]([^'""]+)['""]", RegexOptions.IgnoreCase);
        return m.Success && Uri.TryCreate(r.Url, HtmlEntity.DeEntitize(m.Groups[1].Value), out Uri? u) ? u : null;
    }

    private static bool EsAutomatico(HtmlNode form, string html)
    {
        List<HtmlNode> inputs = form.SelectNodes(".//input[@name]")?.ToList() ?? [];

        // Un botón visible (fuera de noscript) es de una pantalla normal, como "Generar Constancia".
        if (form.SelectSingleNode(".//select|.//textarea|.//button[not(ancestor::noscript)]") is not null)
            return false;

        // Un formulario JSF (javax.faces.ViewState) es de la pantalla y el navegador no lo envía solo: en la constancia,
        // enviar "formName" hace perder la sesión ("NO SE OBTUVIERON TODOS LOS DATOS DE SESION … ECOE3").
        if (form.SelectSingleNode(".//input[@name='javax.faces.ViewState']") is not null)
            return false;

        // Con onsubmit lo envía la persona (favoritos, correo del portal), no la página.
        if (form.GetAttributeValue("onsubmit", "") != "")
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

            lock (_bitacora)
                File.WriteAllText(Path.Combine(_carpetaDiagnostico, $"{Path.GetFileNameWithoutExtension(nombre)}-saltos.txt"), string.Join("\n", _bitacora));
        }
        catch (IOException)
        {
            // El diagnóstico nunca debe interrumpir la descarga.
        }
    }

    // Saltos HTTP de la sesión para el diagnóstico (ver Redirecciones) y número de página intermedia guardada.
    private readonly List<string> _bitacora = [];
    private int _paso;

    private HttpClient CrearCliente()
    {
        var manejador = new HttpClientHandler
        {
            CookieContainer = new CookieContainer(),
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All
        };

        lock (_bitacora)
            _bitacora.Clear();

        _paso = 0;

        var cliente = new HttpClient(new Redirecciones(manejador, _bitacora)) { Timeout = TimeSpan.FromMinutes(3) };

        cliente.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0 Safari/537.36");
        cliente.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es-MX,es;q=0.9");

        return cliente;
    }
}
