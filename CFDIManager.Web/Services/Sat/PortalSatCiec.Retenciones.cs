using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Portal de Retenciones e Información de Pagos: usa la sesión de cfdiau del portal de facturas, pero no sus
/// formularios. Su página pide los renglones en JSON (Scripts/consultaEmisor.js y consultaReceptor.js) y cada
/// renglón trae la liga de su XML.
/// </summary>
public sealed partial class PortalSatCiec
{
    private const string UrlRetenciones = "https://prodretencioncontribuyente.clouda.sat.gob.mx/";

    /// <summary>
    /// Retenciones expedidas en el periodo. Las emitidas se piden en un solo rango; las recibidas, por mes completo
    /// o por día, que es lo que permite el portal. Si una consulta llega al tope de 500, se parte.
    /// </summary>
    public async Task<List<CfdiPortalSat>> ConsultarRetencionesAsync(
        bool recibidos, DateTime desde, DateTime hasta, string estado, string rfcContraparte,
        IProgress<string>? progreso, Action<string>? aviso, CancellationToken ct = default)
    {
        progreso?.Report("Entrando al portal de retenciones del SAT…");
        await AbrirRetencionesAsync(ct);

        string pagina = UrlRetenciones + (recibidos ? "ConsultaReceptor.aspx" : "ConsultaEmisor.aspx");

        using (HttpResponseMessage r = await _http.GetAsync(pagina, ct))
            ValidarSesionRetenciones(r);

        var resultado = new List<CfdiPortalSat>();
        var pendientes = new Stack<(DateTime Desde, DateTime Hasta)>(
            RangosRetenciones(recibidos, desde.Date, hasta.Date).AsEnumerable().Reverse());

        while (pendientes.Count > 0)
        {
            ct.ThrowIfCancellationRequested();

            var (inicio, fin) = pendientes.Pop();
            progreso?.Report($"Consultando retenciones del {inicio:dd/MM/yyyy} al {fin:dd/MM/yyyy}… {resultado.Count} encontradas");

            List<CfdiPortalSat> lote = await BuscarRetencionesAsync(pagina, inicio, fin, rfcContraparte, ct);

            if (lote.Count >= MaximoPorConsulta && fin - inicio > TimeSpan.FromHours(1))
            {
                foreach (var mitad in PartirRango(recibidos, inicio, fin).AsEnumerable().Reverse())
                    pendientes.Push(mitad);

                continue;
            }

            if (lote.Count >= MaximoPorConsulta)
                aviso?.Invoke($"{inicio:dd/MM/yyyy HH}:00 h tiene {MaximoPorConsulta} o más retenciones; el portal solo muestra {MaximoPorConsulta}. Usa la descarga con e.firma para ese día.");

            resultado.AddRange(lote);
        }

        // El estado se filtra aquí: así no depende de los códigos de la lista del portal.
        return resultado
            .Where(c => estado switch { "1" => !c.Cancelado, "0" => c.Cancelado, _ => true })
            .GroupBy(c => c.Uuid, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
    }

    /// <summary>Entra al portal de retenciones con la sesión ya abierta en cfdiau, sin otro captcha.</summary>
    private async Task AbrirRetencionesAsync(CancellationToken ct)
    {
        using HttpResponseMessage r = await _http.GetAsync(UrlRetenciones, ct);
        string html = await r.Content.ReadAsStringAsync(ct);
        Uri actual = r.RequestMessage?.RequestUri ?? new Uri(UrlRetenciones);
        string hostPortal = new Uri(UrlRetenciones).Host;

        // Formularios que el navegador envía solo: ida a cfdiau y regreso con wresult.
        for (int i = 0; i < 6; i++)
        {
            bool federacion = html.Contains("wresult", StringComparison.OrdinalIgnoreCase);

            if (!federacion && (actual.Host == hostPortal || html.Contains("Ecom_Password", StringComparison.OrdinalIgnoreCase)))
                break;

            (html, actual) = await EnviarFormularioAsync(
                html, actual, federacion ? "//form[.//input[@name='wresult']]" : "//form", ct);
        }

        if (actual.Host != hostPortal)
            throw new SesionSatExpiradaException();
    }

    private async Task<List<CfdiPortalSat>> BuscarRetencionesAsync(
        string pagina, DateTime inicio, DateTime fin, string rfcContraparte, CancellationToken ct)
    {
        // Igual que la página: "null" si no hay contraparte y -1 para todos los estados y tipos.
        string criterio = string.Join("|",
            inicio.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            fin.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            rfcContraparte == "" ? "null" : rfcContraparte, "-1", "-1", RfcSesion);

        using var solicitud = new HttpRequestMessage(HttpMethod.Post, pagina + "/buscaRetenciones")
        {
            Content = JsonContent.Create(new { data = Uri.EscapeDataString(Convert.ToBase64String(Encoding.UTF8.GetBytes(criterio))) })
        };

        // Con el tamaño conocido no se manda "chunked", que el ASP.NET del SAT podría no aceptar.
        await solicitud.Content.LoadIntoBufferAsync(ct);
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");
        solicitud.Headers.Referrer = new Uri(pagina);

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        ValidarSesionRetenciones(r);

        string json = await r.Content.ReadAsStringAsync(ct);
        Diagnostico("ret-2-busqueda.json", $"{criterio}\nHTTP {(int)r.StatusCode}\n{json}");

        if (!r.IsSuccessStatusCode)
            throw new InvalidOperationException($"El portal de retenciones del SAT respondió con error (HTTP {(int)r.StatusCode}); intenta más tarde.");

        return LeerRetenciones(json);
    }

    internal static List<CfdiPortalSat> LeerRetenciones(string json)
    {
        string? motivo = null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement d = doc.RootElement.GetProperty("d");

            if (d.TryGetProperty("Errores", out JsonElement errores) && errores.ValueKind == JsonValueKind.Array && errores.GetArrayLength() > 0)
                motivo = string.Join(" ", errores.EnumerateArray().Select(e => Campo(e, "Mensaje")).Where(m => m != "").Distinct());
            else
                return d.GetProperty("Indices").EnumerateArray()
                .Select(f => new CfdiPortalSat
                {
                    Retencion = true,
                    Uuid = Campo(f, "Folio").Trim().ToUpperInvariant(),
                    RfcEmisor = Campo(f, "RfcEmisor"),
                    NombreEmisor = Campo(f, "NombreEmisor"),
                    RfcReceptor = Campo(f, "RfcReceptor"),
                    NombreReceptor = Campo(f, "NombreReceptor"),
                    FechaEmision = Campo(f, "FechaEmision"),
                    FechaCertificacion = Campo(f, "FechaCertificacion"),
                    FechaCancelacion = Campo(f, "FechaCancelacion"),
                    Total = Campo(f, "MontoTotOperacion"),
                    Efecto = "Retención",
                    // El portal dice "Activo"; con la clave se usan los mismos nombres que en los CFDI.
                    Estado = Campo(f, "Estatus") switch { "1" => "Vigente", "0" => "Cancelado", _ => Campo(f, "Estado") },
                    UrlXml = Campo(f, "ParametrosDescarga")
                })
                .Where(c => c.Uuid != "")
                .ToList();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidOperationException("El portal de retenciones del SAT no regresó la lista esperada; puede haber cambiado su formato.", ex);
        }

        throw new InvalidOperationException($"El portal de retenciones del SAT respondió: {(motivo is null or "" ? "error sin descripción" : motivo)}");
    }

    /// <summary>Permiso de descarga que pide la página antes de cada XML (sesión y límite diario del SAT).</summary>
    private async Task ValidarDescargaRetencionAsync(CancellationToken ct)
    {
        using HttpResponseMessage r = await _http.GetAsync(UrlRetenciones + "api/ValidaDescarga/1", ct);
        ValidarSesionRetenciones(r);

        string json = await r.Content.ReadAsStringAsync(ct);
        Diagnostico("ret-3-valida.json", $"HTTP {(int)r.StatusCode}\n{json}");

        if (!r.IsSuccessStatusCode)
            throw new InvalidOperationException($"El SAT no autorizó la descarga (HTTP {(int)r.StatusCode}).");

        string codigo, mensaje;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement v = doc.RootElement.TryGetProperty("d", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : doc.RootElement;
            (codigo, mensaje) = (Campo(v, "Codigo"), Campo(v, "Mensaje"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException("El SAT no confirmó la descarga; puede haber cambiado su formato.", ex);
        }

        if (codigo != "0")
            throw new InvalidOperationException($"El SAT no autorizó la descarga: {mensaje}");
    }

    private static List<(DateTime Desde, DateTime Hasta)> RangosRetenciones(bool recibidos, DateTime desde, DateTime hasta)
    {
        static DateTime FinDe(DateTime dia) => dia.AddDays(1).AddSeconds(-1);

        if (!recibidos)
            return [(desde, FinDe(hasta))];

        var rangos = new List<(DateTime, DateTime)>();

        for (DateTime dia = desde; dia <= hasta;)
        {
            DateTime finMes = new DateTime(dia.Year, dia.Month, 1).AddMonths(1).AddDays(-1);
            DateTime fin = dia.Day == 1 && finMes <= hasta ? finMes : dia;
            rangos.Add((dia, FinDe(fin)));
            dia = fin.AddDays(1);
        }

        return rangos;
    }

    private static List<(DateTime Desde, DateTime Hasta)> PartirRango(bool recibidos, DateTime inicio, DateTime fin)
    {
        int dias = (fin.Date - inicio.Date).Days + 1;

        // Recibidas: el portal no admite tramos de varios días, así que el mes se parte en días.
        if (recibidos && dias > 1)
            return Enumerable.Range(0, dias)
                .Select(i => (inicio.Date.AddDays(i), inicio.Date.AddDays(i + 1).AddSeconds(-1)))
                .ToList();

        DateTime medio = dias > 1
            ? inicio.Date.AddDays(dias / 2)
            : inicio.AddHours(Math.Ceiling((fin - inicio).TotalHours) / 2 is var h && h >= 1 ? Math.Floor(h) : 1);

        return [(inicio, medio.AddSeconds(-1)), (medio, fin)];
    }

    private static void ValidarSesionRetenciones(HttpResponseMessage r)
    {
        // Con la sesión vencida, el portal manda a cfdiau o, en las llamadas de la página, responde 403.
        if (EsLogin(r) || r.StatusCode == HttpStatusCode.Forbidden)
            throw new SesionSatExpiradaException();
    }

    /// <summary>Valor del campo como texto; las fechas "/Date(ms)/" de ASP.NET, en hora local.</summary>
    private static string Campo(JsonElement e, string nombre)
    {
        if (!e.TryGetProperty(nombre, out JsonElement v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return "";

        string texto = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString();
        Match fecha = Regex.Match(texto, @"^/Date\((-?\d+)");

        if (!fecha.Success)
            return texto;

        DateTime local = DateTimeOffset.FromUnixTimeMilliseconds(long.Parse(fecha.Groups[1].Value, CultureInfo.InvariantCulture)).LocalDateTime;
        return local.Year < 1900 ? "" : local.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
    }
}
