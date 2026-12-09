using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace CFDIManager.Web.Services.Imss;

/// <summary>Opinión de cumplimiento IMSS (32-D) tal como la entrega el Buzón IMSS.</summary>
public sealed record OpinionBuzonImss(byte[] Pdf, string NombreDocumento, string Sentido, int? Trabajadores, string Vigencia);

/// <summary>
/// Buzón IMSS (buzon.imss.gob.mx) con la e.firma. El portal está detrás de Imperva, que rechaza a un
/// cliente HTTP, así que se maneja Edge o Chrome sin ventana con Playwright:
/// 1. /buzonimss/login carga el widget de firma del IMSS (iframe #formFirmaDigital); se llenan RFC,
///    .cer, .key y contraseña y se valida. La página entra sola y lleva a /buzonimss/imss.
/// 2. /buzonimss/opinionCumplimiento/consultaMiOpinion → el botón Descargar hace
///    POST /buzonimss/descargarCartaOpinionCumplimientoTitular, que responde un JSON con el PDF en base64.
///    Cada descarga queda como una consulta nueva en el historial del buzón.
/// </summary>
public sealed class BuzonImss(string? carpetaDiagnostico = null)
{
    private const string Base = "https://buzon.imss.gob.mx/buzonimss";
    private const float Espera = 90_000;

    public async Task<OpinionBuzonImss> DescargarOpinionAsync(string rfc, string rutaCer, string rutaKey, string passwordKey, CancellationToken ct = default)
    {
        using IPlaywright playwright = await Playwright.CreateAsync();
        await using IBrowser navegador = await AbrirNavegadorAsync(playwright);
        IBrowserContext contexto = await navegador.NewContextAsync(new() { Locale = "es-MX" });
        IPage pagina = await contexto.NewPageAsync();
        pagina.SetDefaultTimeout(Espera);

        try
        {
            await EntrarAsync(pagina, rfc, rutaCer, rutaKey, passwordKey, ct);
            OpinionBuzonImss opinion = await DescargarAsync(pagina, ct);

            // Cerrar sesión es cortesía: si el IMSS tarda o falla, la opinión ya está en mano y no se pierde.
            try { await pagina.GotoAsync($"{Base}/logout", new() { Timeout = 15_000, WaitUntil = WaitUntilState.Commit }); }
            catch (Exception) { }

            return opinion;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await GuardarDiagnosticoAsync(pagina);
            throw;
        }
    }

    /// <summary>Chrome; si no está, Edge (viene con Windows). Con Edge sin ventana el login del buzón se quedó cargando.</summary>
    private static async Task<IBrowser> AbrirNavegadorAsync(IPlaywright playwright)
    {
        PlaywrightException? ultimo = null;

        foreach (string canal in new[] { "chrome", "msedge" })
        {
            try
            {
                return await playwright.Chromium.LaunchAsync(new() { Channel = canal, Headless = true });
            }
            catch (PlaywrightException ex)
            {
                ultimo = ex;
            }
        }

        throw new InvalidOperationException("No se pudo abrir Microsoft Edge ni Google Chrome para entrar al Buzón IMSS.", ultimo);
    }

    private static async Task EntrarAsync(IPage pagina, string rfc, string rutaCer, string rutaKey, string passwordKey, CancellationToken ct)
    {
        IFrameLocator widget = pagina.FrameLocator("#formFirmaDigital");

        // Cargar el login no envía nada al IMSS, así que se reintenta: a veces la página se queda en "Buzón IMSS…"
        // (con BTM141125TA7 pasaron 90 s sin terminar de cargar y otras empresas de la misma corrida sí entraron).
        for (int intento = 1; ; intento++)
        {
            try
            {
                await IrAsync(pagina, $"{Base}/login", 60_000);
                await widget.Locator("#inputRFC").WaitForAsync(new() { Timeout = 60_000 });
                break;
            }
            catch (TimeoutException) when (intento < 3)
            {
                ct.ThrowIfCancellationRequested();
            }
            catch (TimeoutException)
            {
                throw new InvalidOperationException("El Buzón IMSS no terminó de cargar la página de entrada (3 intentos); intenta más tarde.");
            }
        }

        ct.ThrowIfCancellationRequested();

        await widget.Locator("#inputRFC").FillAsync(rfc.Trim().ToUpperInvariant());
        await widget.Locator("#inputCertificado").SetInputFilesAsync(rutaCer);
        await widget.Locator("#inputKey").SetInputFilesAsync(rutaKey);
        await widget.Locator("#inputPassword").FillAsync(passwordKey);
        await widget.Locator("#botonValidarCert").ClickAsync();
        ct.ThrowIfCancellationRequested();

        try
        {
            // Del login a /imss el IMSS llegó a tardar más de un minuto.
            await pagina.WaitForURLAsync(new Regex(@"/buzonimss/imss"), new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 180_000 });
        }
        catch (TimeoutException)
        {
            string mensaje = await MensajeVisibleAsync(pagina);
            throw new InvalidOperationException("El Buzón IMSS no aceptó la e.firma" + (mensaje == "" ? "." : $": {mensaje}"));
        }
    }

    private static async Task<OpinionBuzonImss> DescargarAsync(IPage pagina, CancellationToken ct)
    {
        await IrAsync(pagina, $"{Base}/opinionCumplimiento/consultaMiOpinion");
        ct.ThrowIfCancellationRequested();

        if (await pagina.Locator("#form_DescargaCartaOp").CountAsync() == 0)
            throw new InvalidOperationException("El Buzón IMSS no mostró la opción para descargar la opinión de cumplimiento.");

        // El botón Descargar envía el formulario (vacío) por un manejador de jQuery que la página enlaza al terminar de
        // cargar; como servicio, el clic llegó antes y no salió nada. Se hace el mismo POST desde la página, con su sesión.
        string cuerpo = await pagina.EvaluateAsync<string>(@"async () => {
            const control = new AbortController();
            const reloj = setTimeout(() => control.abort(), 120000);
            try {
                const r = await fetch('/buzonimss/descargarCartaOpinionCumplimientoTitular', {
                    method: 'POST',
                    body: new FormData(document.forms.namedItem('form_DescargaCartaOp')),
                    credentials: 'same-origin',
                    headers: { 'Accept': 'application/json, text/javascript, */*; q=0.01', 'X-Requested-With': 'XMLHttpRequest' },
                    signal: control.signal
                });
                return r.ok ? await r.text() : 'HTTP ' + r.status;
            } catch (e) {
                return 'ERROR ' + e;
            } finally {
                clearTimeout(reloj);
            }
        }");

        if (!cuerpo.TrimStart().StartsWith('{'))
            throw new InvalidOperationException($"El Buzón IMSS no respondió la descarga de la opinión ({Recortar(cuerpo)}).");

        using JsonDocument json = JsonDocument.Parse(cuerpo);
        JsonElement raiz = json.RootElement;

        string Texto(string campo) =>
            raiz.TryGetProperty(campo, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        string documento = Texto("documento");
        int codigo = raiz.TryGetProperty("codigo", out JsonElement c) && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : -1;

        if (codigo != 0 || documento == "")
        {
            string mensaje = Texto("mensaje");
            throw new InvalidOperationException("El IMSS no entregó la opinión" + (mensaje == "" ? "." : $": {mensaje}"));
        }

        int? trabajadores = raiz.TryGetProperty("numTrabajadores", out JsonElement t) && t.ValueKind == JsonValueKind.Number ? t.GetInt32() : null;

        return new OpinionBuzonImss(
            Convert.FromBase64String(documento),
            Texto("nombreDocumento") is { Length: > 0 } nombre ? nombre : "opinion-imss.pdf",
            Texto("desSentidoOpinion"),
            trabajadores,
            Texto("fecVigencia"));
    }

    /// <summary>Abre la página; si el servidor del IMSS responde con error (502 y similares, frecuentes), lo dice.</summary>
    private static async Task IrAsync(IPage pagina, string url, float? espera = null)
    {
        IResponse? respuesta = await pagina.GotoAsync(url, new() { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = espera });

        if (respuesta is { Status: >= 500 })
            throw new InvalidOperationException($"El Buzón IMSS no está respondiendo (error {respuesta.Status} de su servidor); intenta más tarde.");
    }

    private static string Recortar(string texto)
    {
        string limpio = Regex.Replace(Regex.Replace(texto, "<[^>]+>", " "), @"\s+", " ").Trim();
        return limpio.Length > 150 ? limpio[..150] + "…" : limpio;
    }

    /// <summary>Alerta del widget de firma (contraseña incorrecta, certificado revocado...) o del diálogo de la página.</summary>
    private static async Task<string> MensajeVisibleAsync(IPage pagina)
    {
        var textos = new List<string>();

        try
        {
            foreach (IFrame marco in pagina.Frames)
                textos.AddRange(await marco.Locator(".alert:visible, .modal-body:visible, #informacion:visible").AllInnerTextsAsync());
        }
        catch (PlaywrightException)
        {
        }

        return string.Join(" ", textos.Select(x => Regex.Replace(x, @"\s+", " ").Trim()).Where(x => x != "").Distinct());
    }

    private async Task GuardarDiagnosticoAsync(IPage pagina)
    {
        if (carpetaDiagnostico is null)
            return;

        try
        {
            Directory.CreateDirectory(carpetaDiagnostico);
            await pagina.ScreenshotAsync(new() { Path = Path.Combine(carpetaDiagnostico, $"error-{DateTime.Now:yyyyMMdd-HHmmss}.png"), FullPage = true, Timeout = 15_000 });
        }
        catch (Exception)
        {
        }
    }
}
