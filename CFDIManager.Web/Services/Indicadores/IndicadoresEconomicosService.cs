using System.Globalization;
using System.Text.Json;
using CFDIParser.Services;
using Microsoft.AspNetCore.DataProtection;

namespace CFDIManager.Web.Services.Indicadores;

/// <summary>Un valor de una serie (tipo de cambio del día o INPC del mes).</summary>
public sealed record ValorIndicador(DateTime Fecha, decimal Valor);

/// <summary>Salario mínimo diario vigente desde una fecha (CONASAMI).</summary>
public sealed record SalarioMinimo(DateTime Desde, decimal General, decimal Frontera);

/// <summary>Lo descargado: series por clave (USD, EUR, CAD, INPC) y cuándo se actualizó.</summary>
public sealed class IndicadoresGuardados
{
    public DateTime? Actualizado { get; set; }
    public string Error { get; set; } = "";
    public Dictionary<string, List<ValorIndicador>> Series { get; set; } = [];

    /// <summary>Documentos del minisitio de tasas efectivas de ISR que la tabla de la aplicación aún no tiene.</summary>
    public List<string> TasasEfectivasNuevas { get; set; } = [];

    /// <summary>Última vez que se publicaron en la intranet (SharePoint) y el error de ese envío, si lo hubo.</summary>
    public DateTime? PublicadoIntranet { get; set; }
    public string ErrorIntranet { get; set; } = "";
}

/// <summary>
/// Indicadores económicos para el Dashboard de riesgo fiscal. El dólar del DOF sale de la API pública del DOF (SIDOF,
/// indicador 158) sin llave; el euro y el dólar canadiense son ese dólar por la equivalencia mensual de Banxico en el DOF
/// (<see cref="EquivalenciasDofService"/>, CFF art. 20); el INPC sale del SIE de Banxico y pide un token (gratuito) que se
/// guarda cifrado en la configuración. Los salarios mínimos van en la tabla de abajo. Todo se guarda en
/// Storage\Indicadores\indicadores.json.
/// </summary>
public sealed class IndicadoresEconomicosService(
    IHttpClientFactory http, IServiceScopeFactory scopes, IDataProtectionProvider proteccion, EquivalenciasDofService equivalencias,
    IntranetSharePointService intranet, ILogger<IndicadoresEconomicosService> registro)
{
    public const string Usd = "USD";
    public const string Eur = "EUR";
    public const string Cad = "CAD";
    public const string Inpc = "INPC";

    private const string ClaveToken = "banxico.token";
    private static readonly DateTime Desde = new(2019, 1, 1);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly IDataProtector _protector = proteccion.CreateProtector("CFDIManager.Banxico");
    private readonly SemaphoreSlim _turno = new(1, 1);

    /// <summary>Salario mínimo general y de la Zona Libre de la Frontera Norte (pesos diarios).</summary>
    public static readonly IReadOnlyList<SalarioMinimo> SalariosMinimos =
    [
        new(new DateTime(2019, 1, 1), 102.68m, 176.72m),
        new(new DateTime(2020, 1, 1), 123.22m, 185.56m),
        new(new DateTime(2021, 1, 1), 141.70m, 213.39m),
        new(new DateTime(2022, 1, 1), 172.87m, 260.34m),
        new(new DateTime(2023, 1, 1), 207.44m, 312.41m),
        new(new DateTime(2024, 1, 1), 248.93m, 374.89m),
        new(new DateTime(2025, 1, 1), 278.80m, 419.88m),
        new(new DateTime(2026, 1, 1), 315.04m, 440.87m)
    ];

    public static SalarioMinimo SalarioVigente(DateTime fecha) =>
        SalariosMinimos.Where(s => s.Desde <= fecha).OrderByDescending(s => s.Desde).FirstOrDefault() ?? SalariosMinimos[0];

    private static string Archivo => Path.Combine(CarpetaStorage.Ruta("Indicadores"), "indicadores.json");

    public IndicadoresGuardados Leer()
    {
        try
        {
            return File.Exists(Archivo) ? JsonSerializer.Deserialize<IndicadoresGuardados>(File.ReadAllText(Archivo)) ?? new() : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new();
        }
    }

    public bool TieneToken => Token() is not null;

    public void GuardarToken(string token)
    {
        using IServiceScope scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>()
            .GuardarConfiguracionApp(ClaveToken, string.IsNullOrWhiteSpace(token) ? "" : _protector.Protect(token.Trim()));
    }

    private string? Token()
    {
        using IServiceScope scope = scopes.CreateScope();
        string? cifrado = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerConfiguracionApp(ClaveToken);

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

    /// <summary>Descarga lo nuevo de cada serie y lo suma a lo guardado.</summary>
    public async Task ActualizarAsync(CancellationToken ct = default)
    {
        await _turno.WaitAsync(ct);

        try
        {
            IndicadoresGuardados datos = Leer();
            List<string> errores = [];
            HttpClient cliente = http.CreateClient();
            cliente.Timeout = TimeSpan.FromSeconds(60);

            try
            {
                Sumar(datos, Usd, await DolarDofAsync(cliente, Inicio(datos, Usd), DateTime.Today, ct));
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException)
            {
                registro.LogWarning(ex, "Indicadores: dólar del DOF");
                errores.Add("DOF: " + ex.Message);
            }

            try
            {
                (IReadOnlyList<EquivalenciaMonedas> tablas, DateTime revisado) = await equivalencias.ObtenerAsync(DateTime.Today, ct);
                // Completas cada vez: así también se corrigen si el DOF corrige el dólar.
                datos.Series[Eur] = PorEquivalencia(datos, tablas, revisado, t => t.Eur);
                datos.Series[Cad] = PorEquivalencia(datos, tablas, revisado, t => t.Cad);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
            {
                registro.LogWarning(ex, "Indicadores: equivalencias del DOF");
                errores.Add("Equivalencias del DOF: " + ex.Message);
            }

            if (Token() is string token)
            {
                try
                {
                    Sumar(datos, Inpc, await BanxicoAsync(cliente, token, "SP1", Inicio(datos, Inpc), ct));
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or FormatException)
                {
                    registro.LogWarning(ex, "Indicadores: Banxico");
                    errores.Add("Banxico: " + ex.Message);
                }
            }

            try
            {
                datos.TasasEfectivasNuevas = await TasasEfectivasIsrService.DocumentosNuevosAsync(cliente, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                registro.LogWarning(ex, "Indicadores: publicaciones de tasas efectivas del SAT");
            }

            datos.Actualizado = DateTime.Now;
            datos.Error = string.Join(" · ", errores);

            // Cada descarga se publica en la intranet (si está configurada), así su tarjeta y su cinta cambian a la par.
            try
            {
                if (await intranet.PublicarAsync(datos, ct))
                {
                    datos.PublicadoIntranet = DateTime.Now;
                    datos.ErrorIntranet = "";
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException or UriFormatException)
            {
                registro.LogWarning(ex, "Indicadores: publicación en la intranet");
                datos.ErrorIntranet = ex.Message;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Archivo)!);
            await File.WriteAllTextAsync(Archivo, JsonSerializer.Serialize(datos, Json), ct);
        }
        finally
        {
            _turno.Release();
        }
    }

    /// <summary>Desde el último valor guardado (unos días antes, por correcciones) o desde 2019.</summary>
    private static DateTime Inicio(IndicadoresGuardados datos, string clave) =>
        datos.Series.TryGetValue(clave, out List<ValorIndicador>? serie) && serie.Count > 0 ? serie.Max(v => v.Fecha).AddDays(-40) : Desde;

    /// <summary>El dólar de cada día por la equivalencia vigente; solo hasta el último día revisado en el DOF.</summary>
    private static List<ValorIndicador> PorEquivalencia(
        IndicadoresGuardados datos, IReadOnlyList<EquivalenciaMonedas> tablas, DateTime revisado, Func<EquivalenciaMonedas, decimal> moneda) =>
        [.. (datos.Series.GetValueOrDefault(Usd) ?? [])
            .Where(d => d.Fecha <= revisado)
            .Select(d => (Dolar: d, Tabla: EquivalenciasDofService.Vigente(tablas, d.Fecha)))
            .Where(x => x.Tabla is not null)
            .Select(x => new ValorIndicador(x.Dolar.Fecha, EquivalenciaMonedas.EnPesos(x.Dolar.Valor, moneda(x.Tabla!))))];

    private static void Sumar(IndicadoresGuardados datos, string clave, List<ValorIndicador> nuevos)
    {
        var porFecha = (datos.Series.GetValueOrDefault(clave) ?? []).ToDictionary(v => v.Fecha);

        foreach (ValorIndicador v in nuevos)
            porFecha[v.Fecha] = v;

        datos.Series[clave] = [.. porFecha.Values.OrderBy(v => v.Fecha)];
    }

    /// <summary>API pública del DOF: {"ListaIndicadores":[{"fecha":"03-11-2026","valor":"18.7962"}]}.</summary>
    internal static async Task<List<ValorIndicador>> DolarDofAsync(HttpClient cliente, DateTime desde, DateTime hasta, CancellationToken ct)
    {
        string url = $"https://sidofqa.segob.gob.mx/dof/sidof/indicadores/158/{desde:dd-MM-yyyy}/{hasta:dd-MM-yyyy}";
        using JsonDocument doc = JsonDocument.Parse(await cliente.GetStringAsync(url, ct));

        if (!doc.RootElement.TryGetProperty("ListaIndicadores", out JsonElement lista))
            return [];

        return [.. lista.EnumerateArray().Select(i => new ValorIndicador(
            DateTime.ParseExact(i.GetProperty("fecha").GetString()!, "dd-MM-yyyy", CultureInfo.InvariantCulture),
            decimal.Parse(i.GetProperty("valor").GetString()!, CultureInfo.InvariantCulture)))];
    }

    /// <summary>SIE de Banxico: {"bmx":{"series":[{"datos":[{"fecha":"01/11/2026","dato":"20.1234"}]}]}}.</summary>
    private static async Task<List<ValorIndicador>> BanxicoAsync(HttpClient cliente, string token, string serie, DateTime desde, CancellationToken ct)
    {
        using var pedido = new HttpRequestMessage(HttpMethod.Get,
            $"https://www.banxico.org.mx/SieAPIRest/service/v1/series/{serie}/datos/{desde:yyyy-MM-dd}/{DateTime.Today:yyyy-MM-dd}");
        pedido.Headers.Add("Bmx-Token", token);
        using HttpResponseMessage respuesta = await cliente.SendAsync(pedido, ct);
        respuesta.EnsureSuccessStatusCode();
        using JsonDocument doc = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(ct));

        List<ValorIndicador> valores = [];

        foreach (JsonElement s in doc.RootElement.GetProperty("bmx").GetProperty("series").EnumerateArray())
        {
            if (!s.TryGetProperty("datos", out JsonElement datos))
                continue;

            foreach (JsonElement d in datos.EnumerateArray())
            {
                if (decimal.TryParse(d.GetProperty("dato").GetString()?.Replace(",", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal valor))
                    valores.Add(new ValorIndicador(DateTime.ParseExact(d.GetProperty("fecha").GetString()!, "dd/MM/yyyy", CultureInfo.InvariantCulture), valor));
            }
        }

        return valores;
    }
}

/// <summary>Actualiza los indicadores al arrancar (al minuto) y luego cada 6 horas.</summary>
public sealed class IndicadoresEconomicosHostedService(IndicadoresEconomicosService indicadores, ILogger<IndicadoresEconomicosHostedService> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), ct);

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await indicadores.ActualizarAsync(ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    registro.LogError(ex, "Indicadores económicos");
                }

                await Task.Delay(TimeSpan.FromHours(6), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
