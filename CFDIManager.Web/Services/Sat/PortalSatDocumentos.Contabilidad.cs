using System.Globalization;
using System.Net.Http.Headers;
using System.Text.Json;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Envía tu contabilidad electrónica (wwwmat, aplicación 42150) con la sesión de la e.firma. La pantalla de wwwmat carga
/// en su marco ceportalenvioprod.clouda.sat.gob.mx (ASP.NET MVC, sesión por WS-Federation). Mismo flujo que su
/// JavaScript (bundles/envio, analizado el 12/12/2026; ver Documentacion\Contabilidad_Electronica_SINUBE.md):
/// aviso de amparados → (balanza) ValidateBalanzaPrevia → PrepareMetadata → UploadBlock/n (bloques de 1 MB) →
/// ReceiveGenericDocument (valida, regresa la cadena original) → sello opcional → SaveReceiveGenericDocument (folio) →
/// ConsultaAcuses/VerAcuseRecepcion.
/// </summary>
public sealed partial class PortalSatDocumentos
{
    public const string ContabilidadElectronica = "CONTABILIDAD";
    private const string UrlContabilidadElectronica = "https://wwwmat.sat.gob.mx/app/seg/faces/pages/lanzador.jsf?url=/operacion/42150/envia-tu-contabilidad-electronica&tipoLogeo=c&target=principal&hostServer=https://wwwmat.sat.gob.mx";
    private const string UrlOperacionContabilidad = "https://wwwmat.sat.gob.mx/operacion/42150/envia-tu-contabilidad-electronica";
    private const int BloqueEnvio = 1048576;

    /// <summary>
    /// Envía al SAT los ZIP (nombre RFC+AAAA+MM+CT/BN/BC/PL/XC/XF.zip) con la e.firma de la empresa. Cada archivo lleva su
    /// motivo: 7 envío mensual (CT, BN, BC) o 1 AF, 2 DE, 3 CO, 4 FC (PL, XC). Con <paramref name="sellar"/> el SAT recibe
    /// además el sello de cada documento (opcional en el portal: "¿Desea sellar su información?").
    /// </summary>
    public async Task<List<EnvioContabilidadSat>> EnviarContabilidadAsync(
        FielSat fiel, IReadOnlyList<ArchivoEnvioContabilidad> archivos, bool sellar,
        IProgress<string>? progreso = null, CancellationToken ct = default)
    {
        progreso?.Report("Entrando al SAT con la e.firma…");
        (Uri sitio, string token, string hidrocarburo) = await AbrirEnvioContabilidadAsync(fiel, ct);

        var resultados = new List<EnvioContabilidadSat>();

        foreach (ArchivoEnvioContabilidad archivo in archivos)
        {
            progreso?.Report($"Enviando {archivo.Nombre}…");

            try
            {
                resultados.Add(await EnviarArchivoAsync(sitio, token, hidrocarburo, fiel, archivo, sellar, progreso, ct));
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or JsonException)
            {
                resultados.Add(new EnvioContabilidadSat(archivo.Nombre, false, null, null, ex.Message, null));
            }
        }

        return resultados;
    }

    /// <summary>
    /// Consulta de acuses (ConsultaAcuses/BuscaAcuses): todo lo enviado en esos meses, cualquier motivo, tipo y estatus.
    /// La consulta del SAT no acepta el mes 13 (HTTP 500); la balanza de cierre llega por los folios.
    /// </summary>
    public async Task<List<AcuseContabilidadSat>> ConsultarContabilidadAsync(
        FielSat fiel, IReadOnlyList<(int Anio, int Mes)> periodos, IReadOnlyList<string>? folios = null, IProgress<string>? progreso = null,
        CancellationToken ct = default)
    {
        progreso?.Report("Entrando al SAT con la e.firma…");
        (Uri sitio, _, _) = await AbrirEnvioContabilidadAsync(fiel, ct);
        await GetAsync(new Uri(sitio, "/ConsultaAcuses"), ct, referer: new Uri(sitio, "/Envio"));

        var acuses = new Dictionary<string, AcuseContabilidadSat>();

        // Mes por mes: el SAT pagina de 20 en 20 sin un orden fijo, y con la consulta de todo el año unas páginas repiten
        // renglones y otros no salen en ninguna (IAR021007FX3 2025: 37 registros, faltaban mayo y el catálogo de junio).
        foreach ((int anio, int mes) in periodos.Where(p => p.Mes is >= 1 and <= 12).Distinct())
        {
            {
                progreso?.Report($"Consultando los envíos de {Mx.DateTimeFormat.GetMonthName(mes)} {anio}…");
                string html = await BuscarAcusesAsync(sitio, anio, mes, null, ct);
                GuardarConsulta($"contabilidad-consulta-{anio}-{mes:00}.html", html);

                var doc = new HtmlDocument();
                doc.LoadHtml(html);

                foreach (AcuseContabilidadSat a in LeerAcuses(doc))
                    acuses[a.Folio] = a;

                // Más de 20 envíos en el mes: el combo ddlPagina trae las páginas; la primera ya vino.
                foreach (string pagina in PaginasAcuses(html).Skip(1))
                {
                    string htmlPagina = await BuscarAcusesAsync(sitio, anio, mes, pagina, ct);
                    GuardarConsulta($"contabilidad-consulta-{anio}-{mes:00}-p{pagina}.html", htmlPagina);

                    var p = new HtmlDocument();
                    p.LoadHtml(htmlPagina);

                    foreach (AcuseContabilidadSat a in LeerAcuses(p))
                        acuses[a.Folio] = a;
                }
            }
        }

        // Por folio: la única forma de encontrar la balanza de cierre (mes 13), que la búsqueda por criterios no acepta.
        foreach (string folio in folios ?? [])
        {
            progreso?.Report($"Consultando el folio {folio}…");
            var doc = new HtmlDocument();
            doc.LoadHtml(await BuscarFolioAsync(sitio, folio, ct));

            foreach (AcuseContabilidadSat a in LeerAcuses(doc))
                acuses[a.Folio] = a;
        }

        return acuses.Values.OrderBy(a => a.Anio).ThenBy(a => a.Mes).ThenBy(a => a.FechaRecepcion).ToList();
    }

    /// <summary>Acuse de recepción (AR) o de aceptación/rechazo (APA) de un folio, en PDF.</summary>
    /// <summary>
    /// Lo que la consulta de acuses del SAT deja bajar de un folio: acuse de recepción, de aceptación o rechazo y el sello
    /// digital. Null si el SAT no lo regresa.
    /// </summary>
    public async Task<ArchivoAcuseDescargado?> ArchivoAcuseContabilidadAsync(FielSat fiel, string folio, ArchivoAcuseSat tipo, CancellationToken ct = default)
    {
        (Uri sitio, _, _) = await AbrirEnvioContabilidadAsync(fiel, ct);

        switch (tipo)
        {
            case ArchivoAcuseSat.Recepcion:
            case ArchivoAcuseSat.Resultado:
                byte[]? pdf = await AcusePdfAsync(sitio, folio, tipo == ArchivoAcuseSat.Resultado, ct);
                return pdf is null ? null : new ArchivoAcuseDescargado(pdf, ".pdf", "application/pdf");

            default:
                // VerSelloDigital solo abre esta ruta en otra ventana: un XML SelloDigitalContElec (folio, RFC, fecha y sello del
                // SAT). Si el SAT no puede darlo responde una página "Por el momento el sistema no se encuentra disponible".
                // (VerXML, el archivo enviado, regresa HTTP 500 con la sesión de e.firma de la aplicación: se descartó.)
                string f = Uri.EscapeDataString(folio);
                Respuesta r = await GetAsync(new Uri(sitio, $"/ConsultaAcuses/VerSelloDigital?folio={f}"), ct, referer: new Uri(sitio, "/ConsultaAcuses"));
                string texto = System.Text.Encoding.UTF8.GetString(r.Bytes).TrimStart('﻿', ' ', '\r', '\n', '\t');

                if (texto.StartsWith('<') && !texto.Contains("<html", StringComparison.OrdinalIgnoreCase))
                    return new ArchivoAcuseDescargado(r.Bytes, ".xml", "application/xml");

                GuardarConsulta($"contabilidad-sello-{folio}.html", texto);
                return null;
        }
    }

    /// <summary>VerAcuseRecepcion / VerAcuseProcesamiento solo envuelven en un iframe el PDF de AR_{folio} / APA_{folio}.</summary>
    private async Task<byte[]?> AcusePdfAsync(Uri sitio, string folio, bool procesamiento, CancellationToken ct)
    {
        string f = Uri.EscapeDataString(folio);
        string ruta = procesamiento ? $"/ConsultaAcuses/APA_{f}?folio={f}&tipoAcuse=2" : $"/ConsultaAcuses/AR_{f}?folio={f}&tipoAcuse=1";
        Respuesta r = await GetAsync(new Uri(sitio, ruta), ct, referer: new Uri(sitio, "/ConsultaAcuses"));
        return r.EsPdf ? r.Bytes : null;
    }

    /// <summary>Solo un folio: el renglón del SAT (o ninguno si no existe para el RFC de la e.firma).</summary>
    public async Task<List<AcuseContabilidadSat>> BuscarFolioContabilidadAsync(FielSat fiel, string folio, CancellationToken ct = default)
    {
        (Uri sitio, _, _) = await AbrirEnvioContabilidadAsync(fiel, ct);
        await GetAsync(new Uri(sitio, "/ConsultaAcuses"), ct, referer: new Uri(sitio, "/Envio"));

        var doc = new HtmlDocument();
        doc.LoadHtml(await BuscarFolioAsync(sitio, folio, ct));
        return LeerAcuses(doc).ToList();
    }

    /// <summary>Folio de una balanza de cierre: posiciones 6-7 (mes) = 13.</summary>
    public static bool FolioDeCierre(string folio) => folio.Length == 22 && folio.Substring(6, 2) == "13";

    /// <summary>Formato del folio que valida la pantalla del SAT: 3 dígitos, tipo 1-5, año 15-99, mes 01-13 y 14 dígitos.</summary>
    public static bool FolioValido(string? folio) =>
        folio is not null && System.Text.RegularExpressions.Regex.IsMatch(folio, @"^\d{3}(1|2|3|4|5)(1[5-9]|[2-9]\d)(0[1-9]|1[0123])\d{14}$");

    private async Task<string> BuscarFolioAsync(Uri sitio, string folio, CancellationToken ct)
    {
        var parametros = new System.Text.Json.Nodes.JsonObject
        {
            ["EsPorFolio"] = true,
            ["EsPorCriterios"] = false,
            ["NoFolio"] = folio,
            ["MesInicio"] = null,
            ["MesFin"] = null,
            ["MesDescripcion"] = null,
            ["Anio"] = null,
            ["IdTipoArchivo"] = null,
            ["TipoArchivo"] = null,
            ["IdTipoEnvio"] = null,
            ["TipoEnvio"] = null,
            ["IdEstatus"] = null,
            ["Estatus"] = null,
            ["IdTipoPoliza"] = "-1",
            ["TipoPoliza"] = "-- SELECCIONE --"
        };

        using var contenido = new StringContent(parametros.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        return await AjaxAsync(new Uri(sitio, "/ConsultaAcuses/BuscaAcuses/"), contenido, ct);
    }

    private void GuardarConsulta(string nombre, string html)
    {
        if (_carpetaDiagnostico is null)
            return;

        Directory.CreateDirectory(_carpetaDiagnostico);
        File.WriteAllText(Path.Combine(_carpetaDiagnostico, nombre), html);
    }

    private static readonly CultureInfo Mx = new("es-MX");

    private async Task<string> BuscarAcusesAsync(Uri sitio, int anio, int mes, string? pagina, CancellationToken ct)
    {
        var parametros = new System.Text.Json.Nodes.JsonObject
        {
            ["EsPorFolio"] = false,
            ["EsPorCriterios"] = true,
            ["NoFolio"] = 0,
            ["MesInicio"] = mes.ToString(CultureInfo.InvariantCulture),
            ["MesFin"] = mes.ToString(CultureInfo.InvariantCulture),
            ["MesDescripcion"] = $"{NombreMes(mes)} - {NombreMes(mes)}",
            ["Anio"] = anio.ToString(CultureInfo.InvariantCulture),
            ["IdTipoArchivo"] = "0",
            ["TipoArchivo"] = "Todos",
            ["IdTipoEnvio"] = null,
            ["TipoEnvio"] = null,
            ["IdEstatus"] = "0",
            ["Estatus"] = "Todos",
            ["IdTipoPoliza"] = "0",
            ["TipoPoliza"] = "Todos"
        };

        if (pagina is not null)
            parametros["PaginaActual"] = int.Parse(pagina, CultureInfo.InvariantCulture);

        using var contenido = new StringContent(parametros.ToJsonString(), System.Text.Encoding.UTF8, "application/json");
        return await AjaxAsync(new Uri(sitio, "/ConsultaAcuses/BuscaAcuses/"), contenido, ct);
    }

    /// <summary>Como en el combo del SAT: "Enero", "Febrero"…</summary>
    private static string NombreMes(int mes)
    {
        string nombre = Mx.DateTimeFormat.GetMonthName(mes);
        return char.ToUpper(nombre[0], Mx) + nombre[1..];
    }

    /// <summary>
    /// Valores del combo ddlPagina. Con expresión regular: HtmlAgilityPack trata &lt;option&gt; como elemento vacío y no
    /// los deja dentro del &lt;select&gt;, así que //select/option no encuentra nada.
    /// </summary>
    public static List<string> PaginasAcuses(string html)
    {
        System.Text.RegularExpressions.Match combo = System.Text.RegularExpressions.Regex.Match(
            html, @"<select[^>]*id=""ddlPagina""[^>]*>(.*?)</select>", System.Text.RegularExpressions.RegexOptions.Singleline);

        return combo.Success
            ? System.Text.RegularExpressions.Regex.Matches(combo.Groups[1].Value, @"value=""(\d+)""")
                .Select(m => m.Groups[1].Value).Distinct().ToList()
            : [];
    }

    /// <summary>Renglones del grid de acuses: periodo, motivo, tipo, tipo de envío, archivo, folio, fecha y estatus.</summary>
    private static IEnumerable<AcuseContabilidadSat> LeerAcuses(HtmlDocument doc)
    {
        foreach (HtmlNode tr in doc.DocumentNode.SelectNodes("//div[@id='dAcuses']//tr[td[@class='acFolio']]") ?? Enumerable.Empty<HtmlNode>())
        {
            string Celda(string clase) =>
                HtmlEntity.DeEntitize(tr.SelectSingleNode($"td[@class='{clase}']")?.InnerText ?? "").Trim();

            string nombre = Celda("acNombreArchivo");
            string folio = Celda("acFolio");
            string sin = Path.GetFileNameWithoutExtension(nombre).ToUpperInvariant();
            string periodo = Celda("acPeriodo");

            if (folio == "")
                continue;

            // El periodo sale del nombre (RFC+AAAA+MM+tipo); si no se puede, de la columna AAAA-MM.
            (int anio, int mes) = sin.Length >= 10 && int.TryParse(sin[^8..^4], out int a) && int.TryParse(sin[^4..^2], out int m)
                ? (a, m)
                : periodo.Length >= 7 ? (int.Parse(periodo[..4], CultureInfo.InvariantCulture), int.Parse(periodo[5..7], CultureInfo.InvariantCulture)) : (0, 0);

            DateTime? fecha = DateTime.TryParseExact(Celda("acFecha"), "dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime f) ? f : null;

            yield return new AcuseContabilidadSat(anio, mes, sin.Length >= 2 ? sin[^2..] : "", Celda("acMotivo"), Celda("acTipoArch"),
                Celda("acTipoEnvio"), nombre, folio, fecha, Celda("acEstatus"));
        }
    }

    /// <summary>Sesión hasta la pantalla "Envío de Información": regresa el sitio, el token antifalsificación y hfEsHidrocarburo.</summary>
    private async Task<(Uri Sitio, string Token, string Hidrocarburo)> AbrirEnvioContabilidadAsync(FielSat fiel, CancellationToken ct)
    {
        await EntrarConFielAsync(ContabilidadElectronica, fiel, ct);

        Respuesta r = await SeguirFormulariosAsync(await GetAsync(new Uri(UrlOperacionContabilidad), ct), ct);
        Diagnostico("contabilidad-4-operacion.html", r);

        var doc = new HtmlDocument();
        doc.LoadHtml(r.Html);
        string src = HtmlEntity.DeEntitize(doc.DocumentNode.SelectSingleNode("//iframe[@src]")?.GetAttributeValue("src", "") ?? "");

        if (src == "" || !Uri.TryCreate(r.Url, src, out Uri? marco))
            throw new InvalidOperationException("El SAT no abrió la aplicación de envío de Contabilidad Electrónica. Intenta de nuevo.");

        Respuesta m = await GetAsync(marco, ct, referer: r.Url);

        for (int j = 0; j < 4 && FormularioSaml(m) is (Uri accion, Dictionary<string, string> campos); j++)
            m = await PostAsync(accion, campos, m.Url, ct);

        m = await SeguirFormulariosAsync(m, ct);
        Diagnostico("contabilidad-5-marco.html", m);

        // Aviso de contribuyente amparado: "Aceptar" (POST /Envio/RedirecAmparados) solo reconoce el aviso.
        if (PrimerFormulario(m) is (Uri aviso, Dictionary<string, string> camposAviso)
            && aviso.AbsolutePath.Contains("Amparados", StringComparison.OrdinalIgnoreCase))
        {
            m = await PostAsync(aviso, camposAviso, m.Url, ct);
        }

        Diagnostico("contabilidad-6-envio.html", m);

        doc.LoadHtml(m.Html);
        string token = HtmlEntity.DeEntitize(doc.DocumentNode
            .SelectSingleNode("//form[@id='__AjaxAntiForgeryForm']//input[@name='__RequestVerificationToken']")?.GetAttributeValue("value", "") ?? "");

        if (token == "")
            throw new InvalidOperationException("El SAT no mostró la pantalla de envío de Contabilidad Electrónica. Intenta de nuevo.");

        string hidrocarburo = doc.DocumentNode.SelectSingleNode("//input[@id='hfEsHidrocarburo']")?.GetAttributeValue("value", "false") ?? "false";
        return (new Uri(m.Url.GetLeftPart(UriPartial.Authority)), token, hidrocarburo);
    }

    private async Task<EnvioContabilidadSat> EnviarArchivoAsync(
        Uri sitio, string token, string hidrocarburo, FielSat fiel, ArchivoEnvioContabilidad archivo, bool sellar,
        IProgress<string>? progreso, CancellationToken ct)
    {
        NombreContabilidad n = NombreContabilidad.Leer(archivo.Nombre);

        if (!string.Equals(n.Rfc, fiel.Rfc, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El RFC no coincide con la nomenclatura del documento.");

        // Balanza: el portal pregunta antes si ya hay una normal del periodo (normal: true = ya existe; complementaria: false = falta la normal).
        if (n.TipoDocumento == 2)
        {
            string url = n.TipoEnvio == 1 ? "/Envio/ValidateBalanzaPrevia/" : "/Envio/ValidateBalanzaPreviaFolioComplementario/";
            string previa = await AjaxAsync(new Uri(sitio, url), new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
                ["Rfc"] = n.Rfc,
                ["Periodo"] = n.PeriodoIso,
                ["NombreArchivo"] = n.SinExtension
            }, ct);

            bool existe = previa.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);

            if (n.TipoEnvio == 1 && existe)
                throw new InvalidOperationException("El SAT ya tiene una balanza normal de ese periodo: envía una complementaria.");

            if (n.TipoEnvio == 2 && !existe)
                throw new InvalidOperationException("El SAT no tiene la balanza normal de ese periodo: envía primero la normal.");
        }

        // Carga del ZIP en bloques de 1 MB.
        int bloques = (int)Math.Ceiling(archivo.Zip.Length / (double)BloqueEnvio);
        string preparado = await AjaxAsync(new Uri(sitio, "/Envio/PrepareMetadata"), new Dictionary<string, string>
        {
            ["blocksCount"] = bloques.ToString(CultureInfo.InvariantCulture),
            ["fileName"] = archivo.Nombre,
            ["fileSize"] = archivo.Zip.Length.ToString(CultureInfo.InvariantCulture)
        }, ct);

        if (!preparado.Trim().Equals("true", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("El SAT no aceptó iniciar la carga del archivo.");

        for (int b = 1; b <= bloques; b++)
        {
            int inicio = (b - 1) * BloqueEnvio;
            using var contenido = new MultipartFormDataContent();
            var parte = new ByteArrayContent(archivo.Zip, inicio, Math.Min(BloqueEnvio, archivo.Zip.Length - inicio));
            parte.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            contenido.Add(parte, "Slice", "blob");

            using JsonDocument bloque = JsonDocument.Parse(await AjaxAsync(new Uri(sitio, $"/Envio/UploadBlock/{b}"), contenido, ct));

            if (Texto(bloque.RootElement, "error") is "true" or "True")
                throw new InvalidOperationException($"El SAT rechazó la carga: {Texto(bloque.RootElement, "message")}");

            progreso?.Report($"Enviando {archivo.Nombre}: bloque {b} de {bloques}…");
        }

        // Registro y validación del documento.
        var datos = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["CadenaOriginal"] = "",
            ["Certificado"] = sellar ? fiel.CertificadoBase64 : "",
            ["ConFirma"] = sellar ? "true" : "false",
            ["IsCanceled"] = "false",
            ["NoCertificado"] = "",
            ["NombreArchivo"] = archivo.Nombre,
            ["Periodo"] = n.PeriodoCompleto,
            ["RFC"] = n.Rfc,
            ["Sello"] = "",
            ["TipoDocumento"] = n.TipoDocumento.ToString(CultureInfo.InvariantCulture),
            ["TipoEnvio"] = n.TipoEnvio.ToString(CultureInfo.InvariantCulture),
            ["TipoDocumentoPoliza"] = archivo.Motivo.ToString(CultureInfo.InvariantCulture),
            ["EsHidrocarburo"] = hidrocarburo
        };

        progreso?.Report($"El SAT valida {archivo.Nombre}…");
        using JsonDocument recibido = JsonDocument.Parse(await AjaxAsync(new Uri(sitio, "/Envio/ReceiveGenericDocument/"), datos, ct));

        if (Texto(recibido.RootElement, "Status") != "1")
            return new EnvioContabilidadSat(archivo.Nombre, false, null, null, Texto(recibido.RootElement, "Mensaje") ?? "El SAT rechazó el archivo.", null);

        datos["VersionDocumento"] = Texto(recibido.RootElement, "VersionDocumento") ?? "";
        datos["XmlPath"] = Texto(recibido.RootElement, "XmlPath") ?? "";

        if (sellar)
        {
            // firmarHash del portal: atob(cadena) → RSA-SHA256 con la llave privada.
            string cadena = Texto(recibido.RootElement, "CadenaOriginalDocumento") ?? "";
            datos["Sello"] = fiel.FirmarSha256(Convert.FromBase64String(cadena));
        }

        progreso?.Report($"El SAT genera el acuse de {archivo.Nombre}…");
        using JsonDocument guardado = JsonDocument.Parse(await AjaxAsync(new Uri(sitio, "/Envio/SaveReceiveGenericDocument/"), datos, ct));

        if (Texto(guardado.RootElement, "Status") != "1")
            return new EnvioContabilidadSat(archivo.Nombre, false, null, null, Texto(guardado.RootElement, "Mensaje") ?? "El SAT no guardó el archivo.", null);

        string folio = Texto(guardado.RootElement, "Folio") ?? "";
        string fecha = Texto(guardado.RootElement, "FechaRecepcion") ?? "";

        byte[]? acuse = await AcusePdfAsync(sitio, folio, procesamiento: false, ct);
        return new EnvioContabilidadSat(archivo.Nombre, true, folio, fecha, $"Recibido con éxito {fecha}. Folio {folio}.", acuse);
    }

    /// <summary>POST de jQuery ($.ajax): formulario o multipart, con X-Requested-With.</summary>
    private async Task<string> AjaxAsync(Uri url, Dictionary<string, string> campos, CancellationToken ct) =>
        await AjaxAsync(url, new FormUrlEncodedContent(campos), ct);

    private async Task<string> AjaxAsync(Uri url, HttpContent contenido, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url) { Content = contenido };
        solicitud.Headers.Referrer = new Uri(url, "/Envio");
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        string texto = await r.Content.ReadAsStringAsync(ct);

        if (r.Headers.TryGetValues("REQUIRES_AUTH", out var auth) && auth.Contains("1"))
            throw new InvalidOperationException("La sesión del SAT terminó. Intenta de nuevo.");

        if (!r.IsSuccessStatusCode)
            throw new InvalidOperationException($"El SAT respondió HTTP {(int)r.StatusCode} en {url.AbsolutePath}.");

        return texto;
    }

    private static string? Texto(JsonElement e, string propiedad) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(propiedad, out JsonElement v)
            ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString(),
                JsonValueKind.Null or JsonValueKind.Undefined => null,
                _ => v.ToString()
            }
            : null;

    /// <summary>obtenerDatosNombre del portal: RFC, periodo y claves de documento a partir del nombre del ZIP.</summary>
    private sealed record NombreContabilidad(string Rfc, string SinExtension, int Anio, int Mes, int TipoDocumento, int TipoEnvio)
    {
        /// <summary>dd/MM/yyyy: día 1 del mes; el 13 (balanza de cierre) es el 15/03.</summary>
        public string PeriodoCompleto => Mes == 13 ? $"15/03/{Anio}" : $"01/{Mes:00}/{Anio}";

        /// <summary>new Date(...).toISOString() del navegador: medianoche en la Ciudad de México, en UTC.</summary>
        public string PeriodoIso
        {
            get
            {
                DateTime local = Mes == 13 ? new DateTime(Anio, 3, 15) : new DateTime(Anio, Mes, 1);
                TimeZoneInfo mexico = TimeZoneInfo.FindSystemTimeZoneById("Central Standard Time (Mexico)");
                return TimeZoneInfo.ConvertTimeToUtc(local, mexico).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
            }
        }

        public static NombreContabilidad Leer(string nombre)
        {
            string sin = Path.GetFileNameWithoutExtension(nombre).ToUpperInvariant();

            if (!nombre.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || sin.Length < 20)
                throw new InvalidOperationException("El archivo no cumple con la nomenclatura del SAT.");

            (int tipo, int envio) = sin[^2..] switch
            {
                "CT" => (1, 0),
                "BN" => (2, 1),
                "BC" => (2, 2),
                "PL" => (3, 0),
                "XF" => (4, 0),
                "XC" => (5, 0),
                _ => throw new InvalidOperationException("El archivo no cumple con la nomenclatura del SAT.")
            };

            string periodo = sin[^8..^2];
            return new NombreContabilidad(sin[..^8], sin, int.Parse(periodo[..4]), int.Parse(periodo[4..]), tipo, envio);
        }
    }
}

/// <summary>Un ZIP para el SAT y su motivo (7 envío mensual; 1 AF, 2 DE, 3 CO, 4 FC).</summary>
public sealed record ArchivoEnvioContabilidad(string Nombre, byte[] Zip, int Motivo);

/// <summary>Resultado del envío de un archivo: folio y acuse de recepción (PDF) si el SAT lo recibió.</summary>
public sealed record EnvioContabilidadSat(string Nombre, bool Recibido, string? Folio, string? FechaRecepcion, string Mensaje, byte[]? Acuse);

/// <summary>Un renglón de la consulta de acuses del SAT. <see cref="Tipo"/>: CT, BN, BC, PL, XF o XC (del nombre del archivo).</summary>
public sealed record AcuseContabilidadSat(
    int Anio, int Mes, string Tipo, string Motivo, string TipoArchivo, string TipoEnvio, string NombreArchivo, string Folio,
    DateTime? FechaRecepcion, string Estatus)
{
    public bool Aceptado => Estatus.Equals("Aceptado", StringComparison.OrdinalIgnoreCase);
    public bool Rechazado => Estatus.Equals("Rechazado", StringComparison.OrdinalIgnoreCase);
    public bool EnvioMensual => Motivo.Contains("Mensual", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Archivos de un folio en la consulta de acuses del SAT (columnas Recepción, Resultados y Sello Digital).</summary>
public enum ArchivoAcuseSat { Recepcion, Resultado, Sello }

public sealed record ArchivoAcuseDescargado(byte[] Bytes, string Extension, string TipoMime);
