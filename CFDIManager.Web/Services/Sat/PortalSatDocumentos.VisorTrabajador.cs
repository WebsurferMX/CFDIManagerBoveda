using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

// Visor de nómina del patrón: "Consultar información de un trabajador" (Acumulado Anual por Patrón).
// Exploración: todavía no se conoce el flujo; se guardan en Diagnostico\SatDocumentos las pantallas que da el SAT
// (visor-t*) para leerlas en el siguiente paso. No interrumpe la consulta global.
public sealed partial class PortalSatDocumentos
{
    /// <summary>
    /// Manda la opción "Consultar información de un trabajador" (TipoConsulta = 1) y guarda la respuesta, sus scripts propios
    /// y un resumen de sus formularios; si hay un campo para el RFC y se da <paramref name="rfcTrabajador"/>, lo consulta y
    /// sigue los botones de la pantalla que regresa (Detalle mensual…).
    /// </summary>
    private async Task ExplorarTrabajadorAsync(Respuesta inicio, int ejercicio, string? rfcTrabajador, CancellationToken ct)
    {
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        Respuesta opcion = await PostVisorAjaxAsync(new Uri(inicio.Url, "/Home/ConsultaInformacion"),
            new() { ["TipoConsulta"] = "1", ["Ejercicio"] = ejercicio.ToString() }, inicio.Url, ct);
        Diagnostico($"visor-t1-opcion-{ejercicio}.html", opcion);
        await GuardarScriptsAsync(opcion, "visor-t1", vistos, ct);
        Formularios(opcion, $"visor-t1-formularios-{ejercicio}.txt");

        if (string.IsNullOrWhiteSpace(rfcTrabajador))
            return;

        var doc = new HtmlDocument();
        doc.LoadHtml(opcion.Html);
        int paso = 2;

        foreach (HtmlNode form in doc.DocumentNode.SelectNodes("//form") ?? Enumerable.Empty<HtmlNode>())
        {
            var textos = (form.SelectNodes(".//input[@name]") ?? Enumerable.Empty<HtmlNode>())
                .Where(i => i.GetAttributeValue("type", "text").ToLowerInvariant() == "text").ToList();
            if (textos.Count == 0)
                continue;

            Dictionary<string, string> campos = Campos(form, soloOcultos: false);
            HtmlNode campoRfc = textos.FirstOrDefault(i => (i.GetAttributeValue("name", "") + i.GetAttributeValue("id", "")).Contains("rfc", StringComparison.OrdinalIgnoreCase)) ?? textos[0];
            campos[HtmlEntity.DeEntitize(campoRfc.GetAttributeValue("name", ""))] = rfcTrabajador.Trim().ToUpperInvariant();

            foreach (HtmlNode select in form.SelectNodes(".//select[@name]") ?? Enumerable.Empty<HtmlNode>())
                if (select.SelectSingleNode($".//option[@value='{ejercicio}']") is not null)
                    campos[HtmlEntity.DeEntitize(select.GetAttributeValue("name", ""))] = ejercicio.ToString();

            string accion = HtmlEntity.DeEntitize(form.GetAttributeValue("action", ""));
            var destino = new Uri(opcion.Url, accion == "" ? opcion.Url.AbsolutePath : accion);
            if (!EsDeLaAplicacion(destino))
                continue;

            Respuesta acumulado = await PostVisorAjaxAsync(destino, campos, opcion.Url, ct);
            Diagnostico($"visor-t{paso}-trabajador-{ejercicio}.html", acumulado);
            Formularios(acumulado, $"visor-t{paso}-formularios-{ejercicio}.txt");
            await GuardarScriptsAsync(acumulado, $"visor-t{paso}", vistos, ct);
            paso++;

            // Botones de la pantalla del trabajador (Detalle mensual y otros): formularios con campos ocultos.
            var docAcum = new HtmlDocument();
            docAcum.LoadHtml(acumulado.Html);
            foreach (HtmlNode boton in docAcum.DocumentNode.SelectNodes("//form[@action]") ?? Enumerable.Empty<HtmlNode>())
            {
                var url = new Uri(acumulado.Url, HtmlEntity.DeEntitize(boton.GetAttributeValue("action", "")));
                if (!EsDeLaAplicacion(url) || url.AbsolutePath.Contains("ConsultaInformacion", StringComparison.OrdinalIgnoreCase) || paso > 8)
                    continue;

                Respuesta siguiente = await PostVisorAjaxAsync(url, Campos(boton, soloOcultos: true), acumulado.Url, ct);
                Diagnostico($"visor-t{paso}-{NombreDiagnostico(url)}-{ejercicio}.html", siguiente);
                Formularios(siguiente, $"visor-t{paso}-formularios-{ejercicio}.txt");
                paso++;
            }

            break;
        }
    }

    private async Task<Respuesta> PostVisorAjaxAsync(Uri url, Dictionary<string, string> campos, Uri referer, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(campos) };
        solicitud.Headers.Referrer = referer;
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        return await LeerAsync(r, url, ct);
    }

    /// <summary>Scripts propios de la pantalla (no los de terceros), para ver a qué direcciones llaman sus botones.</summary>
    private async Task GuardarScriptsAsync(Respuesta r, string prefijo, HashSet<string> vistos, CancellationToken ct)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);
        int n = 0;

        foreach (HtmlNode script in doc.DocumentNode.SelectNodes("//script[@src]") ?? Enumerable.Empty<HtmlNode>())
        {
            string liga = HtmlEntity.DeEntitize(script.GetAttributeValue("src", ""));
            if (n >= 15 || liga == "" || Regex.IsMatch(liga, "3rdparty|jquery|bootstrap|moment|bootbox", RegexOptions.IgnoreCase) ||
                !Uri.TryCreate(r.Url, liga, out Uri? url) || !EsDeLaAplicacion(url) || !vistos.Add(url.AbsoluteUri))
                continue;

            try
            {
                Diagnostico($"{prefijo}-script-{++n:00}-{NombreDiagnostico(url)}.txt", await GetAsync(url, ct, r.Url));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // Se sigue con los demás.
            }
        }
    }

    /// <summary>Resumen de formularios, campos, botones con onclick y direcciones /Controlador/Accion de la pantalla.</summary>
    private void Formularios(Respuesta r, string nombre)
    {
        if (_carpetaDiagnostico is null || r.EsPdf)
            return;

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);
        var texto = new StringBuilder($"{r.Url}\n");

        foreach (HtmlNode form in doc.DocumentNode.SelectNodes("//form") ?? Enumerable.Empty<HtmlNode>())
        {
            texto.AppendLine($"\nFORM action={form.GetAttributeValue("action", "")} method={form.GetAttributeValue("method", "")} id={form.GetAttributeValue("id", "")} ajax={form.GetAttributeValue("data-ajax-success", "")}");
            foreach (HtmlNode c in form.SelectNodes(".//input|.//select|.//textarea|.//button") ?? Enumerable.Empty<HtmlNode>())
                texto.AppendLine($"  {c.Name} type={c.GetAttributeValue("type", "")} name={c.GetAttributeValue("name", "")} id={c.GetAttributeValue("id", "")} value={Corto(c.GetAttributeValue("value", ""))} onclick={Corto(c.GetAttributeValue("onclick", ""))}");
        }

        texto.AppendLine("\nONCLICK");
        foreach (HtmlNode c in doc.DocumentNode.SelectNodes("//*[@onclick]") ?? Enumerable.Empty<HtmlNode>())
            texto.AppendLine($"  {c.Name} id={c.GetAttributeValue("id", "")} {Corto(HtmlEntity.DeEntitize(c.GetAttributeValue("onclick", "")), 400)}");

        texto.AppendLine("\nDIRECCIONES");
        foreach (string url in Regex.Matches(r.Html, @"[""'](/(?:Home|GeneraArchivo|Consulta|Trabajador|Detalle)[\w/]*)[""']", RegexOptions.IgnoreCase).Select(m => m.Groups[1].Value).Distinct())
            texto.AppendLine($"  {url}");

        try
        {
            File.WriteAllText(Path.Combine(_carpetaDiagnostico, nombre), texto.ToString());
        }
        catch (IOException)
        {
            // El diagnóstico no debe interrumpir la consulta.
        }

        static string Corto(string s, int largo = 120) => s.Length > largo ? s[..largo] + "…" : s;
    }

    private static string NombreDiagnostico(Uri url)
    {
        string nombre = Regex.Replace(url.AbsolutePath.Trim('/'), @"[^\w.-]+", "_");
        return nombre == "" ? "raiz" : nombre.Length > 60 ? nombre[..60] : nombre;
    }
}
