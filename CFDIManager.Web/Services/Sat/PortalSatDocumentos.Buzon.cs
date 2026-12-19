using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Buzón Tributario (Mis comunicados y Mis notificaciones) con la sesión de la e.firma.
/// Las dos pantallas del portal (wwwmat …/iniciar-expediente/…) cargan la aplicación en el iframe #iframetoload, que
/// entrega la sesión con formularios SAML:
/// - Comunicados: el marco, sus dos formularios y el marco otra vez; cada mensaje es un tr id="msgN" con su renglón
///   "detalleMsgN" (detalle y liga al PDF).
/// - Notificaciones: el marco (SAMLRequest → SAMLResponse) abre principalNotificaciones.jsf (agr.siat, JSF/PrimeFaces):
///   un árbol de carpetas; al elegir cada carpeta (petición ajax "select") llega su tabla de notificadas o pendientes.
///   El PDF de cada acto se pide con la acción ajax del renglón y se baja de PdfReportServlet.
/// </summary>
public sealed partial class PortalSatDocumentos
{
    private const string UrlMisComunicados = "https://wwwmat.sat.gob.mx/iniciar-expediente/mis-comunicados/";
    private const string UrlMisNotificaciones = "https://wwwmat.sat.gob.mx/iniciar-expediente/mis-notificaciones/";
    private const string UrlNotificacionesJsf = "https://agr.siat.sat.gob.mx/PTSC/notificacionElectronica/faces/Pages/principalNotificaciones.jsf";
    private const string UrlNotificacionesPdf = "https://agr.siat.sat.gob.mx/PTSC/notificacionElectronica/PdfReportServlet";
    private const string ArbolNotificaciones = "form:accordionPanelId:0:docTree";


    /// <summary>
    /// Entra con la e.firma y lee comunicados y notificaciones; los PDF que falten se bajan a
    /// <paramref name="carpetaPdf"/>\comunicados y \notificaciones (los que ya están no se vuelven a pedir).
    /// </summary>
    public async Task<BuzonTributarioSat> LeerBuzonConFielAsync(FielSat fiel, string carpetaPdf, IProgress<string>? progreso, CancellationToken ct = default)
    {
        progreso?.Report("Entrando al SAT con la e.firma…");
        await EntrarConFielAsync(Buzon, fiel, ct);

        var buzon = new BuzonTributarioSat();

        progreso?.Report("Leyendo comunicados…");
        buzon.Comunicados = await LeerComunicadosAsync(Path.Combine(carpetaPdf, BuzonTributarioSat.CarpetaComunicados), ct);

        progreso?.Report("Leyendo notificaciones…");
        buzon.Notificaciones = await LeerNotificacionesAsync(Path.Combine(carpetaPdf, BuzonTributarioSat.CarpetaNotificaciones), progreso, ct);

        buzon.Leido = DateTime.Now;
        return buzon;
    }

    // ---------- Comunicados ----------

    private async Task<List<ComunicadoBuzon>> LeerComunicadosAsync(string carpeta, CancellationToken ct)
    {
        Uri marco = await MarcoBuzonAsync(UrlMisComunicados, "buzon-4-comunicados", ct);

        Respuesta r = await GetAsync(marco, ct);
        Diagnostico("buzon-4-comunicados-marco.html", r);

        // El marco entrega la sesión con dos formularios; después se vuelve a pedir y ya trae los mensajes.
        if (!TieneComunicados(r.Html))
        {
            for (int i = 0; i < 2 && PrimerFormulario(r) is (Uri accion, Dictionary<string, string> campos); i++)
            {
                r = await PostAsync(accion, campos, r.Url, ct);
                Diagnostico($"buzon-4-comunicados-sesion-{i + 1}.html", r);
            }

            r = await GetAsync(marco, ct);
            Diagnostico("buzon-4-comunicados-lista.html", r);
        }

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        var comunicados = new List<ComunicadoBuzon>();

        foreach (HtmlNode tr in doc.DocumentNode.SelectNodes("//tr[starts-with(@id,'msg')]") ?? Enumerable.Empty<HtmlNode>())
        {
            string id = tr.GetAttributeValue("id", "");
            List<HtmlNode> celdas = tr.SelectNodes(".//td//table//tr//td")?.ToList() ?? [];
            string mensaje = Texto(celdas.Count > 1 ? celdas[1] : tr);

            HtmlNode? detalle = doc.DocumentNode.SelectSingleNode($"//*[@id='detalle{char.ToUpperInvariant(id[0])}{id[1..]}']");
            string href = HtmlEntity.DeEntitize(detalle?.SelectSingleNode(".//a[@href]")?.GetAttributeValue("href", "") ?? "");

            Match fecha = Regex.Match(mensaje, @"(\d{2})/([a-z]{3})/(\d{4}) (\d{2}):(\d{2})", RegexOptions.IgnoreCase);
            Match texto = Regex.Match(mensaje, @"\d{2}/[a-z]{3}/\d{4} \d{2}:\d{2} hrs\.? (.+)", RegexOptions.IgnoreCase);

            // El detalle es una tabla con una celda de margen (3%) y otra con el contenido; esa se guarda con formato.
            HtmlNode? celda = detalle?.SelectSingleNode(".//td");
            HtmlNode? contenido = celda?.SelectSingleNode("./table//tr[1]/td[last()]") ?? celda;

            var comunicado = new ComunicadoBuzon
            {
                Fecha = fecha.Success ? FechaComunicado(fecha) : null,
                Texto = texto.Success ? texto.Groups[1].Value.Trim() : mensaje,
                // El SAT pega el UUID con "emitido(s)": se separa.
                Detalle = Regex.Replace(celda is not null ? Texto(celda) : "",
                    @"([a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})(?=emitid[ao]s?\b)", "$1 ", RegexOptions.IgnoreCase),
                DetalleHtml = HtmlBuzon.Limpiar(contenido)
            };

            if (href != "" && !href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(r.Url, href, out Uri? pdf))
            {
                string archivo = $"{Huella($"{comunicado.Fecha:yyyyMMddHHmm}|{comunicado.Texto}|{comunicado.Detalle}")}.pdf";
                comunicado.Archivo = await BajarPdfAsync(carpeta, archivo, () => GetAsync(pdf, ct, referer: r.Url), ct)
                    ? $"{BuzonTributarioSat.CarpetaComunicados}/{archivo}"
                    : null;
            }

            comunicados.Add(comunicado);
        }

        return comunicados;
    }

    private static bool TieneComunicados(string html) =>
        Regex.IsMatch(html, @"<tr[^>]+id\s*=\s*[""']msg", RegexOptions.IgnoreCase);

    private static DateTime? FechaComunicado(Match m)
    {
        string[] meses = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
        int mes = Array.IndexOf(meses, m.Groups[2].Value.ToLowerInvariant()) + 1;

        return mes == 0 ? null : new DateTime(int.Parse(m.Groups[3].Value), mes, int.Parse(m.Groups[1].Value),
            int.Parse(m.Groups[4].Value), int.Parse(m.Groups[5].Value), 0);
    }

    // ---------- Notificaciones ----------

    private sealed record CarpetaArbol(string Llave, string Ruta);

    private sealed record AccionNotificacion(string Nombre, string Origen, string Actualiza);

    private async Task<List<NotificacionBuzon>> LeerNotificacionesAsync(string carpeta, IProgress<string>? progreso, CancellationToken ct)
    {
        Uri marco = await MarcoBuzonAsync(UrlMisNotificaciones, "buzon-5-notificaciones", ct);

        Respuesta r = await GetAsync(marco, ct);
        Diagnostico("buzon-5-notificaciones-marco.html", r);

        // SAMLRequest y SAMLResponse: formularios ocultos que el navegador envía solo.
        for (int i = 0; i < 4 && FormularioSaml(r) is (Uri accion, Dictionary<string, string> campos); i++)
        {
            r = await PostAsync(accion, campos, r.Url, ct);
            Diagnostico($"buzon-5-notificaciones-saml-{i + 1}.html", r);
        }

        string viewState = ViewState(r.Html)
            ?? throw new InvalidOperationException("El SAT no abrió Mis notificaciones del Buzón Tributario. Intenta de nuevo.");

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        var carpetas = new List<CarpetaArbol>();
        HtmlNode? raiz = doc.DocumentNode.SelectSingleNode($"//*[@id='{ArbolNotificaciones}']/ul[contains(@class,'ui-tree-container')]");

        foreach (HtmlNode li in raiz?.SelectNodes("./li") ?? Enumerable.Empty<HtmlNode>())
            LeerCarpeta(li, "", carpetas);

        var notificaciones = new List<NotificacionBuzon>();
        int n = 0;

        foreach (CarpetaArbol c in carpetas)
        {
            ct.ThrowIfCancellationRequested();
            progreso?.Report($"Leyendo notificaciones: {c.Ruta}…");

            (List<(NotificacionBuzon Notificacion, List<AccionNotificacion> Acciones)> renglones, viewState) =
                await ElegirCarpetaAsync(c.Llave, viewState, $"buzon-5-carpeta-{++n}", ct);

            foreach ((NotificacionBuzon notificacion, List<AccionNotificacion> acciones) in renglones)
            {
                notificacion.Carpeta = c.Ruta;

                for (int i = 0; i < acciones.Count; i++)
                {
                    AccionNotificacion accion = acciones[i];
                    string archivo = $"{Huella($"{notificacion.Folio}|{notificacion.Fecha}|{notificacion.Acto}|{accion.Nombre}")}.pdf";

                    bool bajado = await BajarPdfAsync(carpeta, archivo, async () =>
                    {
                        // Como en el navegador: la carpeta elegida y luego la acción del renglón; el PDF sale del servlet.
                        (_, viewState) = await ElegirCarpetaAsync(c.Llave, viewState, null, ct);
                        await AccionNotificacionAsync(accion, c.Llave, viewState, ct);
                        return await GetAsync(new Uri(UrlNotificacionesPdf), ct, referer: new Uri(UrlNotificacionesJsf + "?showMessages=false"));
                    }, ct);

                    if (bajado)
                        notificacion.Documentos.Add(new DocumentoBuzon(accion.Nombre, $"{BuzonTributarioSat.CarpetaNotificaciones}/{archivo}"));
                }

                notificaciones.Add(notificacion);
            }
        }

        return notificaciones;
    }

    /// <summary>Nodo del árbol de carpetas; se consultan las que tienen "_" en data-rowkey (las de segundo nivel en adelante).</summary>
    private static void LeerCarpeta(HtmlNode li, string padre, List<CarpetaArbol> carpetas)
    {
        string llave = HtmlEntity.DeEntitize(li.GetAttributeValue("data-rowkey", ""));
        string nombre = Texto(li.SelectSingleNode("./span[contains(@class,'ui-treenode-content')]//span[contains(@class,'ui-treenode-label')]") ?? li);
        nombre = Regex.Replace(nombre, @"[:(].*$", "").Trim();
        string ruta = padre == "" ? nombre : $"{padre}/{nombre}";

        if (llave.Contains('_'))
            carpetas.Add(new CarpetaArbol(llave, ruta));

        foreach (HtmlNode hijo in li.SelectNodes("./ul[contains(@class,'ui-treenode-children')]/li") ?? Enumerable.Empty<HtmlNode>())
            LeerCarpeta(hijo, ruta, carpetas);
    }

    /// <summary>Elige una carpeta del árbol (ajax "select") y lee su tabla de notificadas o de pendientes.</summary>
    private async Task<(List<(NotificacionBuzon, List<AccionNotificacion>)> Renglones, string ViewState)> ElegirCarpetaAsync(
        string llave, string viewState, string? diagnostico, CancellationToken ct)
    {
        Respuesta r = await PostAjaxAsync(new Dictionary<string, string>
        {
            ["javax.faces.partial.ajax"] = "true",
            ["javax.faces.source"] = ArbolNotificaciones,
            ["javax.faces.partial.execute"] = ArbolNotificaciones,
            ["javax.faces.partial.render"] = "form:accordionPanelId:0:contenidoTab",
            ["javax.faces.behavior.event"] = "select",
            ["javax.faces.partial.event"] = "select",
            [$"{ArbolNotificaciones}_instantSelection"] = llave,
            ["form"] = "form",
            ["certificado_state_1"] = "../certificate_state_1.jsf",
            [$"{ArbolNotificaciones}_selection"] = llave,
            ["form:accordionPanelId:0:pendientes_scrollState"] = "0,0",
            ["form:accordionPanelId_active"] = "0",
            ["javax.faces.ViewState"] = viewState
        }, ct);

        if (diagnostico is not null)
            Diagnostico($"{diagnostico}.xml", r);

        var renglones = new List<(NotificacionBuzon, List<AccionNotificacion>)>();

        foreach (string bloque in Regex.Matches(r.Html, @"<!\[CDATA\[(.*?)\]\]>", RegexOptions.Singleline).Select(m => m.Groups[1].Value))
        {
            var doc = new HtmlDocument();
            doc.LoadHtml(bloque);

            HtmlNodeCollection? notificadas = doc.DocumentNode.SelectNodes("//*[@id='form:accordionPanelId:0:notificadasTable_data']/tr");
            HtmlNodeCollection? pendientes = doc.DocumentNode.SelectNodes("//*[@id='form:accordionPanelId:0:pendientes_data']/tr");

            // Notificadas: folio, autoridad, acto y fecha en las columnas 2 a 5; las acciones en el menú de la 6.
            foreach (HtmlNode tr in notificadas ?? Enumerable.Empty<HtmlNode>())
            {
                List<HtmlNode> td = tr.SelectNodes("./td")?.ToList() ?? [];

                if (td.Count < 6)
                    continue;

                List<AccionNotificacion> acciones = (td[5].SelectNodes(".//a[@id]") ?? Enumerable.Empty<HtmlNode>())
                    .Select(a => Accion(a, Texto(a.SelectSingleNode(".//span") ?? a)))
                    .ToList();

                renglones.Add((Notificacion(td[1], td[2], td[3], td[4]), acciones));
            }

            // Pendientes: folio, autoridad, acto y fecha en las columnas 1 a 4; aviso y acto en las siguientes.
            foreach (HtmlNode tr in notificadas is null ? pendientes ?? Enumerable.Empty<HtmlNode>() : Enumerable.Empty<HtmlNode>())
            {
                List<HtmlNode> td = tr.SelectNodes("./td")?.ToList() ?? [];

                if (td.Count < 6)
                    continue;

                List<AccionNotificacion> acciones = td.Skip(4)
                    .Select(c => c.SelectSingleNode(".//a[@id]"))
                    .OfType<HtmlNode>()
                    .Select((a, i) => Accion(a, i == 0 ? "Aviso de notificación" : "Acto administrativo"))
                    .ToList();

                renglones.Add((Notificacion(td[0], td[1], td[2], td[3]), acciones));
            }
        }

        return (renglones, ViewStateParcial(r.Html) ?? viewState);

        static NotificacionBuzon Notificacion(HtmlNode folio, HtmlNode autoridad, HtmlNode acto, HtmlNode fecha) => new()
        {
            Folio = Texto(folio),
            Autoridad = Texto(autoridad),
            Acto = Texto(acto),
            Fecha = Texto(fecha)
        };

        static AccionNotificacion Accion(HtmlNode a, string nombre)
        {
            Match m = Regex.Match(HtmlEntity.DeEntitize(a.GetAttributeValue("onclick", "")), @"update\s*:\s*'([^']+)'");
            return new AccionNotificacion(nombre == "" ? "Documento" : nombre, a.GetAttributeValue("id", ""), m.Success ? m.Groups[1].Value.Trim() : "");
        }
    }

    private Task<Respuesta> AccionNotificacionAsync(AccionNotificacion accion, string llave, string viewState, CancellationToken ct) =>
        PostAjaxAsync(new Dictionary<string, string>
        {
            ["javax.faces.partial.ajax"] = "true",
            ["javax.faces.source"] = accion.Origen,
            ["javax.faces.partial.execute"] = "@all",
            ["javax.faces.partial.render"] = accion.Actualiza,
            [accion.Origen] = accion.Origen,
            ["form"] = "form",
            ["certificado_state_1"] = "../certificate_state_1.jsf",
            [$"{ArbolNotificaciones}_selection"] = llave,
            ["form:accordionPanelId:0:notificadasTable_scrollState"] = "0,0",
            ["form:accordionPanelId_active"] = "0",
            ["javax.faces.ViewState"] = viewState
        }, ct);

    /// <summary>Petición ajax de PrimeFaces a principalNotificaciones.jsf.</summary>
    private async Task<Respuesta> PostAjaxAsync(Dictionary<string, string> campos, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, UrlNotificacionesJsf) { Content = new FormUrlEncodedContent(campos) };
        solicitud.Headers.Referrer = new Uri(UrlNotificacionesJsf + "?showMessages=false");
        solicitud.Headers.Add("Faces-Request", "partial/ajax");
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        return await LeerAsync(r, new Uri(UrlNotificacionesJsf), ct);
    }

    private static string? ViewState(string html)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        string valor = HtmlEntity.DeEntitize(doc.DocumentNode
            .SelectSingleNode("//input[@name='javax.faces.ViewState' or @id='javax.faces.ViewState']")?
            .GetAttributeValue("value", "") ?? "");

        return valor == "" ? null : valor;
    }

    /// <summary>El ViewState que regresa una respuesta parcial (&lt;update id="…javax.faces.ViewState…"&gt;), si cambió.</summary>
    private static string? ViewStateParcial(string xml)
    {
        Match m = Regex.Match(xml, @"<update id=""[^""]*javax\.faces\.ViewState[^""]*""><!\[CDATA\[(.*?)\]\]>", RegexOptions.Singleline);
        return m.Success && m.Groups[1].Value != "" ? m.Groups[1].Value : null;
    }

    // ---------- Comunes ----------

    /// <summary>Abre la pantalla del portal (ya con sesión) y regresa el iframe #iframetoload donde vive la aplicación.</summary>
    private async Task<Uri> MarcoBuzonAsync(string pantalla, string diagnostico, CancellationToken ct)
    {
        Respuesta r = await SeguirFormulariosAsync(await GetAsync(new Uri(pantalla), ct), ct);
        Diagnostico($"{diagnostico}.html", r);

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        string src = HtmlEntity.DeEntitize(doc.DocumentNode.SelectSingleNode("//iframe[@id='iframetoload']")?.GetAttributeValue("src", "") ?? "");

        if (src != "" && Uri.TryCreate(r.Url, src, out Uri? marco))
            return marco;

        throw new InvalidOperationException(TieneCaptcha(r.Html) || r.Html.Contains("certform", StringComparison.OrdinalIgnoreCase)
            ? "El SAT pidió iniciar sesión otra vez al abrir el Buzón Tributario. Intenta de nuevo."
            : "El SAT no mostró el Buzón Tributario. Intenta de nuevo en unos minutos.");
    }

    /// <summary>Primer formulario con acción de la página y todos sus campos con nombre, como los manda el navegador.</summary>
    private static (Uri Accion, Dictionary<string, string> Campos)? PrimerFormulario(Respuesta r)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);

        HtmlNode? form = doc.DocumentNode.SelectSingleNode("//form[@action]");
        string accion = HtmlEntity.DeEntitize(form?.GetAttributeValue("action", "") ?? "");

        if (form is null || accion == "" || !Uri.TryCreate(r.Url, accion, out Uri? destino))
            return null;

        var campos = new Dictionary<string, string>();

        foreach (HtmlNode input in form.SelectNodes(".//input[@name]") ?? Enumerable.Empty<HtmlNode>())
            campos[HtmlEntity.DeEntitize(input.GetAttributeValue("name", ""))] = HtmlEntity.DeEntitize(input.GetAttributeValue("value", ""));

        return (destino, campos);
    }

    private static (Uri Accion, Dictionary<string, string> Campos)? FormularioSaml(Respuesta r) =>
        Regex.IsMatch(r.Html, @"name\s*=\s*[""']SAML(Request|Response)[""']", RegexOptions.IgnoreCase) ? PrimerFormulario(r) : null;

    /// <summary>Baja un PDF si todavía no está guardado. Regresa si el archivo queda en la carpeta.</summary>
    private async Task<bool> BajarPdfAsync(string carpeta, string archivo, Func<Task<Respuesta>> pedir, CancellationToken ct)
    {
        string ruta = Path.Combine(carpeta, archivo);

        if (File.Exists(ruta))
            return true;

        try
        {
            Respuesta pdf = await pedir();

            if (!pdf.EsPdf)
            {
                Diagnostico($"buzon-pdf-{Path.GetFileNameWithoutExtension(archivo)}.html", pdf);
                return false;
            }

            Directory.CreateDirectory(carpeta);
            await File.WriteAllBytesAsync(ruta, pdf.Bytes, ct);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            // Un PDF que no baja no impide leer el resto del buzón; se intenta otra vez en la siguiente actualización.
            return false;
        }
    }

    private static string Huella(string texto) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto)))[..20].ToLowerInvariant();

    private static string Texto(HtmlNode nodo) =>
        Regex.Replace(HtmlEntity.DeEntitize(nodo.InnerText), @"\s+", " ").Trim();
}
