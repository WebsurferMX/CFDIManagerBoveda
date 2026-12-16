using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Indicadores;

/// <summary>Tabla mensual de Banxico en el DOF: dólares por unidad de euro y de dólar canadiense.</summary>
public sealed record EquivalenciaMonedas(int Nota, DateTime Publicada, string Mes, decimal Eur, decimal Cad)
{
    /// <summary>Pesos por unidad de la moneda: el dólar del DOF por la equivalencia (CFF art. 20).</summary>
    public static decimal EnPesos(decimal dolar, decimal equivalencia) => Math.Round(dolar * equivalencia, 4, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Equivalencias de monedas que Banxico publica cada mes en el DOF; rigen desde su publicación hasta la siguiente. Las de
/// noviembre de 2018 a noviembre de 2026 van en EquivalenciasDof.json; las posteriores se buscan en el DOF y se guardan
/// en la configuración.
/// </summary>
public sealed partial class EquivalenciasDofService(IHttpClientFactory http, IServiceScopeFactory scopes)
{
    private const string Sidof = "https://sidofqa.segob.gob.mx/dof/sidof/";
    private const string Clave = "tipocambio.equivalencia";

    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");
    private static readonly Lazy<List<EquivalenciaMonedas>> _incluidas = new(Incluidas);
    private readonly SemaphoreSlim _turno = new(1, 1);

    private sealed record Guardadas(List<EquivalenciaMonedas>? Tablas, DateTime RevisadoHasta);

    /// <summary>
    /// Busca las tablas publicadas hasta la fecha. Devuelve todas, de la más antigua a la más reciente, y el último día
    /// revisado: es anterior a la fecha si la edición de ese día aún no está completa.
    /// </summary>
    public async Task<(IReadOnlyList<EquivalenciaMonedas> Tablas, DateTime RevisadoHasta)> ObtenerAsync(DateTime fecha, CancellationToken ct)
    {
        await _turno.WaitAsync(ct);

        try
        {
            List<EquivalenciaMonedas> nuevas = [];
            DateTime revisado = _incluidas.Value[^1].Publicada;

            if (Leer() is { Tablas: { } tablas } g && g.RevisadoHasta > revisado)
            {
                nuevas = [.. tablas.Where(t => t.Publicada > revisado)];
                revisado = g.RevisadoHasta;
            }

            HttpClient cliente = http.CreateClient();
            cliente.Timeout = TimeSpan.FromSeconds(60);

            for (DateTime dia = revisado.AddDays(1); dia <= fecha; dia = dia.AddDays(1))
            {
                if (dia.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                {
                    List<(int Nota, string Titulo)> notas = await NotasAsync(cliente, dia, ct);

                    // Sin la nota del dólar, la edición de hoy aún se está cargando y podría faltar la tabla nueva.
                    if (dia >= DateTime.Today && !notas.Any(n => n.Titulo.StartsWith("Tipo de cambio para solventar", StringComparison.OrdinalIgnoreCase)))
                        break;

                    (int nota, string? titulo) = notas.FirstOrDefault(n => n.Titulo.StartsWith("Equivalencia de las monedas", StringComparison.OrdinalIgnoreCase));

                    if (titulo is not null)
                        nuevas.Add(await TablaAsync(cliente, nota, titulo, dia, ct));
                }

                revisado = dia;
                Guardar(new Guardadas(nuevas, revisado));
            }

            return ([.. _incluidas.Value, .. nuevas], revisado);
        }
        finally
        {
            _turno.Release();
        }
    }

    /// <summary>La tabla que rige en la fecha: la última publicada hasta ese día.</summary>
    public static EquivalenciaMonedas? Vigente(IReadOnlyList<EquivalenciaMonedas> tablas, DateTime fecha) =>
        tablas.LastOrDefault(t => t.Publicada <= fecha);

    private static List<EquivalenciaMonedas> Incluidas()
    {
        using Stream s = typeof(EquivalenciasDofService).Assembly.GetManifestResourceStream("CFDIManager.Web.EquivalenciasDof.json")
            ?? throw new InvalidOperationException("Falta el recurso EquivalenciasDof.json.");
        return [.. JsonSerializer.Deserialize<List<EquivalenciaMonedas>>(s)!.OrderBy(t => t.Publicada)];
    }

    private static async Task<List<(int, string)>> NotasAsync(HttpClient cliente, DateTime dia, CancellationToken ct)
    {
        using JsonDocument doc = JsonDocument.Parse(await cliente.GetStringAsync($"{Sidof}notas/{dia:dd-MM-yyyy}", ct));
        List<(int, string)> notas = [];

        foreach (string edicion in new[] { "NotasMatutinas", "NotasVespertinas", "NotasExtraordinarias" })
        {
            if (!doc.RootElement.TryGetProperty(edicion, out JsonElement lista) || lista.ValueKind != JsonValueKind.Array)
                continue;

            foreach (JsonElement n in lista.EnumerateArray())
            {
                if (n.TryGetProperty("titulo", out JsonElement titulo) && titulo.GetString() is { } texto)
                    notas.Add((n.GetProperty("codNota").GetInt32(), texto.Trim()));
            }
        }

        return notas;
    }

    private static async Task<EquivalenciaMonedas> TablaAsync(HttpClient cliente, int nota, string titulo, DateTime publicada, CancellationToken ct)
    {
        using JsonDocument doc = JsonDocument.Parse(await cliente.GetStringAsync($"{Sidof}notas/nota/{nota}", ct));
        string html = doc.RootElement.GetProperty("Nota").GetProperty("cadenaContenido").GetString() ?? "";
        string[] celdas = [.. Etiquetas().Split(html).Select(c => WebUtility.HtmlDecode(c).Trim()).Where(c => c != "")];
        string mes = MesTitulo().Match(titulo) is { Success: true } m ? m.Groups[1].Value : publicada.AddMonths(-1).ToString("MMMM 'de' yyyy", Mx);

        return new EquivalenciaMonedas(nota, publicada, mes, Valor("Unión Monetaria Europea", "Euro"), Valor("Canadá", "Dólar"));

        // Renglones: país, moneda (a veces con llamada a nota al pie, "Euro 4/") y equivalencia con cinco decimales.
        decimal Valor(string pais, string moneda)
        {
            int i = Array.FindIndex(celdas, c => c.StartsWith(pais, StringComparison.OrdinalIgnoreCase));

            if (i >= 0 && celdas.Skip(i + 1).Take(4).Any(c => c.StartsWith(moneda, StringComparison.OrdinalIgnoreCase)))
            {
                foreach (string c in celdas.Skip(i + 1).Take(4))
                {
                    // Fuera de este margen se leyó otra cosa: mejor quedarse sin dato que dar uno equivocado.
                    if (Equivalencia().IsMatch(c) && decimal.Parse(c, CultureInfo.InvariantCulture) is > 0.3m and < 3m and var valor)
                        return valor;
                }
            }

            throw new InvalidOperationException($"No se pudo leer la equivalencia de {pais} en la nota {nota} del DOF.");
        }
    }

    private Guardadas? Leer()
    {
        using IServiceScope scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerConfiguracionApp(Clave) is { Length: > 0 } json
            ? JsonSerializer.Deserialize<Guardadas>(json)
            : null;
    }

    private void Guardar(Guardadas datos)
    {
        using IServiceScope scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().GuardarConfiguracionApp(Clave, JsonSerializer.Serialize(datos));
    }

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Etiquetas();

    [GeneratedRegex(@"^\d+\.\d{3,6}$")]
    private static partial Regex Equivalencia();

    [GeneratedRegex(@"mes de (\p{L}+ de \d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex MesTitulo();
}
