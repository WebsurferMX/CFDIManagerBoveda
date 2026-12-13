using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using CFDIManager.Web.Services.Cif;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Indicadores;

/// <summary>Tasa efectiva de ISR que publica el SAT para una actividad económica, por ejercicio (en %).</summary>
public sealed class TasaEfectivaSat
{
    [JsonPropertyName("sector")]
    public string Sector { get; init; } = "";

    [JsonPropertyName("actividad")]
    public string Actividad { get; init; } = "";

    [JsonPropertyName("tasas")]
    public Dictionary<int, decimal> Tasas { get; init; } = [];

    /// <summary>La del ejercicio pedido o, si el SAT aún no la publica, la del último ejercicio publicado.</summary>
    public (int Ejercicio, decimal Tasa)? Para(int ejercicio) =>
        Tasas.TryGetValue(ejercicio, out decimal t) ? (ejercicio, t)
        : Tasas.Keys.Where(a => a < ejercicio).DefaultIfEmpty().Max() is int ultimo and > 0 ? (ultimo, Tasas[ultimo])
        : null;
}

/// <summary>ISR causado e ingresos acumulables de un ejercicio de la empresa.</summary>
public sealed class IsrEjercicio
{
    public decimal IsrCausado { get; set; }
    public decimal Ingresos { get; set; }

    /// <summary>"Declaración anual" (leída del PDF) o "Capturado".</summary>
    public string Fuente { get; set; } = "";

    public DateTime Fecha { get; set; }

    public decimal? Tasa => Ingresos > 0 ? Math.Round(IsrCausado / Ingresos * 100, 2) : null;
}

/// <summary>Lo guardado por empresa: la actividad elegida (vacía = la preponderante de la CSF) y lo capturado por ejercicio.</summary>
public sealed class TasaEfectivaEmpresa
{
    public string Actividad { get; set; } = "";
    public Dictionary<int, IsrEjercicio> Ejercicios { get; set; } = [];
}

/// <summary>Comparación de un ejercicio de la empresa contra el parámetro del SAT.</summary>
public sealed record ComparacionTasaEfectiva(
    TasaEfectivaSat? Actividad,
    string Origen,
    string ActividadCsf,
    int Ejercicio,
    IsrEjercicio? Empresa,
    int? EjercicioSat,
    decimal? TasaSat)
{
    public bool PorDebajo => Empresa?.Tasa is decimal t && TasaSat is decimal s && t < s;
}

/// <summary>
/// Parámetros de referencia de tasas efectivas de ISR de grandes contribuyentes (CFF art. 33, fr. I, inciso i).
/// El SAT los publica en su minisitio como un PDF por sector con el nombre de cada actividad en imagen; la tabla
/// (302 actividades de 17 sectores, ejercicios 2016 a 2023) se sacó de esos PDF y va en TasasEfectivasIsr.json.
/// La actividad de la empresa sale de su Constancia de Situación Fiscal (la de mayor porcentaje) o se elige a mano;
/// la tasa de la empresa es ISR causado / ingresos acumulables de su declaración anual, como lo define el SAT.
/// Lo de cada empresa se guarda en Storage\ArchivosSat\{empresa}\tasa-efectiva.json.
/// </summary>
public sealed class TasasEfectivasIsrService(ArchivosSatService archivos, ConstanciaFiscalService constancias)
{
    public const string UrlPublicacion = "https://www.sat.gob.mx/minisitio/TasasEfectivasdelISR/publicacion_tasasefectivas.html";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private static readonly Lazy<Tabla> _tabla = new(CargarTabla);

    private sealed class Tabla
    {
        [JsonPropertyName("documentos")]
        public List<string> Documentos { get; init; } = [];

        [JsonPropertyName("actividades")]
        public List<TasaEfectivaSat> Actividades { get; init; } = [];
    }

    public static IReadOnlyList<TasaEfectivaSat> Actividades => _tabla.Value.Actividades;

    public static IEnumerable<string> Sectores => Actividades.Select(a => a.Sector).Distinct();

    /// <summary>Último ejercicio que trae la tabla.</summary>
    public static int UltimoEjercicio => Actividades.SelectMany(a => a.Tasas.Keys).Max();

    private static Tabla CargarTabla()
    {
        using Stream s = typeof(TasasEfectivasIsrService).Assembly.GetManifestResourceStream("CFDIManager.Web.TasasEfectivasIsr.json")
            ?? throw new InvalidOperationException("Falta el recurso TasasEfectivasIsr.json.");
        return JsonSerializer.Deserialize<Tabla>(s) ?? new Tabla();
    }

    /// <summary>
    /// Actividad de la tabla para una descripción de la CSF: igual sin acentos ni números sueltos (la CSF a veces trae
    /// el porcentaje pegado), o con casi todas las palabras en común.
    /// </summary>
    public static TasaEfectivaSat? Buscar(string descripcion)
    {
        string clave = Clave(descripcion);

        if (clave == "")
            return null;

        if (Actividades.FirstOrDefault(a => Clave(a.Actividad) == clave) is { } exacta)
            return exacta;

        HashSet<string> palabras = [.. clave.Split(' ')];

        return Actividades
            .Select(a => (a, j: Parecido(palabras, [.. Clave(a.Actividad).Split(' ')])))
            .Where(x => x.j >= 0.85)
            .OrderByDescending(x => x.j)
            .Select(x => x.a)
            .FirstOrDefault();
    }

    public static TasaEfectivaSat? PorNombre(string actividad) => Actividades.FirstOrDefault(a => a.Actividad == actividad);

    private static double Parecido(HashSet<string> a, HashSet<string> b) =>
        a.Count + b.Count == 0 ? 0 : (double)a.Intersect(b).Count() / a.Union(b).Count();

    private static string Clave(string texto)
    {
        string sin = new(texto.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
        sin = Regex.Replace(sin.ToLowerInvariant(), @"[^a-z0-9]+", " ");
        return Regex.Replace(sin, @"\b\d+\b", " ").Trim() is var t ? Regex.Replace(t, @"\s+", " ") : "";
    }

    // ---------- Datos de la empresa ----------

    private static string Archivo(long empresaId) =>
        Path.Combine(CarpetaStorage.Ruta("ArchivosSat", empresaId.ToString(CultureInfo.InvariantCulture)), "tasa-efectiva.json");

    public TasaEfectivaEmpresa Leer(long empresaId)
    {
        string archivo = Archivo(empresaId);

        try
        {
            return File.Exists(archivo) ? JsonSerializer.Deserialize<TasaEfectivaEmpresa>(File.ReadAllText(archivo)) ?? new() : new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public void Guardar(long empresaId, TasaEfectivaEmpresa datos)
    {
        string archivo = Archivo(empresaId);
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        File.WriteAllText(archivo, JsonSerializer.Serialize(datos, Json));
    }

    /// <summary>La actividad preponderante de la CSF (la de mayor porcentaje).</summary>
    public string ActividadCsf(long empresaId) =>
        constancias.Obtener(empresaId)?.Actividades
            .OrderByDescending(a => decimal.TryParse(a.Porcentaje, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal p) ? p : 0)
            .Select(a => a.Descripcion)
            .FirstOrDefault() ?? "";

    /// <summary>
    /// ISR causado e ingresos del ejercicio: de la última declaración anual cargada que los traiga (la declaración
    /// completa, no el acuse) o, si no hay, lo capturado.
    /// </summary>
    public IsrEjercicio? DatosEjercicio(long empresaId, int ejercicio, TasaEfectivaEmpresa? guardado = null)
    {
        DeclaracionSatDto? d = archivos.ObtenerDeclaraciones(empresaId)
            .Where(x => x.Tipo == "ANUAL" && x.Ejercicio == ejercicio && x.IsrCausado is not null && x.IngresosAcumulables > 0)
            .OrderByDescending(x => x.FechaPresentacion ?? x.Cargada)
            .FirstOrDefault();

        if (d is not null)
            return new IsrEjercicio { IsrCausado = d.IsrCausado!.Value, Ingresos = d.IngresosAcumulables!.Value, Fuente = "Declaración anual", Fecha = d.FechaPresentacion ?? d.Cargada };

        return (guardado ?? Leer(empresaId)).Ejercicios.GetValueOrDefault(ejercicio);
    }

    /// <summary>Compara el ejercicio con la tasa del SAT de la actividad elegida o de la CSF.</summary>
    public ComparacionTasaEfectiva Comparar(long empresaId, int ejercicio)
    {
        TasaEfectivaEmpresa guardado = Leer(empresaId);
        string csf = ActividadCsf(empresaId);
        TasaEfectivaSat? actividad = guardado.Actividad != "" ? PorNombre(guardado.Actividad) : null;
        string origen = actividad is null ? "CSF" : "Elegida";
        actividad ??= Buscar(csf);

        (int Ejercicio, decimal Tasa)? sat = actividad?.Para(ejercicio);

        return new ComparacionTasaEfectiva(actividad, origen, csf, ejercicio, DatosEjercicio(empresaId, ejercicio, guardado), sat?.Ejercicio, sat?.Tasa);
    }

    // ---------- Publicaciones nuevas del SAT ----------

    /// <summary>
    /// Documentos del minisitio que no estaban cuando se armó la tabla: señal de que el SAT publicó tasas nuevas
    /// (otro ejercicio o más actividades) y hay que actualizar TasasEfectivasIsr.json.
    /// </summary>
    public static async Task<List<string>> DocumentosNuevosAsync(HttpClient cliente, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Get, UrlPublicacion);
        solicitud.Headers.UserAgent.ParseAdd("Mozilla/5.0");
        using HttpResponseMessage r = await cliente.SendAsync(solicitud, ct);
        r.EnsureSuccessStatusCode();
        string html = await r.Content.ReadAsStringAsync(ct);

        HashSet<string> conocidos = [.. _tabla.Value.Documentos];

        return Regex.Matches(html, @"href=""(documentos/[^""]+\.pdf)""", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value)
            .Distinct()
            .Where(d => !conocidos.Contains(d))
            .ToList();
    }
}
