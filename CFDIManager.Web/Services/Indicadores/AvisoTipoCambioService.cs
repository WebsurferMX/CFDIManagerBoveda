using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CFDIManager.Web.Services.Correo;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Indicadores;

/// <summary>Tabla mensual de Banxico en el DOF: dólares por unidad de euro y de dólar canadiense.</summary>
public sealed record EquivalenciaMonedas(int Nota, DateTime Publicada, string Mes, decimal Eur, decimal Cad);

/// <summary>Los tres tipos de cambio para efectos fiscales de un día.</summary>
public sealed record TiposCambioDia(DateTime Fecha, decimal Usd, decimal Cad, decimal Eur, EquivalenciaMonedas Equivalencia);

/// <summary>
/// Tipos de cambio fiscales del día y su aviso por correo a los usuarios activos. El dólar sale del DOF (SIDOF, indicador
/// 158); el euro y el dólar canadiense son ese dólar por la equivalencia mensual que publica Banxico en el DOF (CFF art.
/// 20), no la cotización diaria del SIE que guarda <see cref="IndicadoresEconomicosService"/>. La tabla y el dólar salen
/// en la misma edición, así que los tres se completan a la vez.
/// </summary>
public sealed partial class AvisoTipoCambioService(
    IHttpClientFactory http, IServiceScopeFactory scopes, IndicadoresEconomicosService indicadores, ILogger<AvisoTipoCambioService> registro)
{
    private const string Sidof = "https://sidofqa.segob.gob.mx/dof/sidof/";
    private const string ClaveHabilitado = "tipocambio.aviso";
    private const string ClaveEquivalencia = "tipocambio.equivalencia";
    private const string ClaveEnviados = "tipocambio.enviados";

    /// <summary>La tabla sale cada mes; con 45 días siempre hay una.</summary>
    private const int DiasBusqueda = 45;

    private const int IntentosPorUsuario = 3;

    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");
    private readonly Dictionary<long, int> _fallos = [];

    private sealed record EquivalenciaGuardada(EquivalenciaMonedas Tabla, DateTime RevisadoHasta);

    /// <summary>A quién se le envió ya el aviso del día; Completo: no se vuelve a intentar.</summary>
    private sealed record Enviados(DateTime Fecha, List<long> Usuarios, bool Completo);

    public bool Habilitado
    {
        get => Configuracion(ClaveHabilitado) != "0";
        set => Guardar(ClaveHabilitado, value ? "1" : "0");
    }

    /// <summary>Si ya están los tres tipos de cambio de hoy, los envía a quien falte.</summary>
    public async Task RevisarAsync(CancellationToken ct)
    {
        DateTime hoy = DateTime.Today;
        Enviados enviados = Leer<Enviados>(ClaveEnviados) is { } e && e.Fecha == hoy ? e : new Enviados(hoy, [], false);

        if (enviados.Completo || !Habilitado)
            return;

        using IServiceScope scope = scopes.CreateScope();
        var correo = scope.ServiceProvider.GetRequiredService<CorreoService>();

        if (!correo.EstaConfigurado() || await ObtenerAsync(hoy, ct) is not { } tipos)
            return;

        if (enviados.Usuarios.Count == 0 && _fallos.Count == 0)
        {
            registro.LogInformation("Tipos de cambio del {Fecha:dd/MM/yyyy} completos en el DOF", hoy);
            // La franja y el tablero de riesgo muestran también el dólar de hoy sin esperar su descarga de cada 6 horas.
            await indicadores.ActualizarAsync(ct);
        }

        List<UsuarioDto> usuarios = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerUsuarios()
            .Where(u => u.Activo && CorreoService.EsCorreoValido(u.Email))
            .DistinctBy(u => u.Email.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToList();

        bool pendientes = false;

        foreach (UsuarioDto usuario in usuarios.Where(u => !enviados.Usuarios.Contains(u.UsuarioId)))
        {
            if (_fallos.GetValueOrDefault(usuario.UsuarioId) >= IntentosPorUsuario)
                continue;

            try
            {
                await correo.EnviarAsync(Mensaje(tipos, usuario), cancelacion: ct);
                enviados.Usuarios.Add(usuario.UsuarioId);
                // Uno por uno: si el servicio se reinicia a la mitad, nadie lo recibe dos veces.
                Guardar(ClaveEnviados, JsonSerializer.Serialize(enviados));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                int fallos = _fallos[usuario.UsuarioId] = _fallos.GetValueOrDefault(usuario.UsuarioId) + 1;
                pendientes |= fallos < IntentosPorUsuario;
                registro.LogWarning(ex, "Aviso de tipo de cambio al usuario {Usuario}, intento {Intento}", usuario.UsuarioId, fallos);
            }
        }

        if (!pendientes)
        {
            Guardar(ClaveEnviados, JsonSerializer.Serialize(enviados with { Completo = true }));
            _fallos.Clear();
        }
    }

    public static MensajeCorreo Mensaje(TiposCambioDia t, UsuarioDto usuario)
    {
        (string html, string texto) = PlantillaCorreo.Construir(new PlantillaCorreo.Contenido
        {
            Titulo = "Actualización de tipo de cambio",
            Saludo = string.IsNullOrWhiteSpace(usuario.NombreCompleto) ? "Hola:" : $"Hola, {usuario.NombreCompleto.Trim()}:",
            Parrafos = [$"Estos son los tipos de cambio del Diario Oficial de la Federación del {t.Fecha.ToString("d 'de' MMMM 'de' yyyy", Mx)}:"],
            Datos =
            [
                ("Dólar americano", t.Usd.ToString("N4", Mx)),
                ("Dólar canadiense", t.Cad.ToString("N4", Mx)),
                ("Euro", t.Eur.ToString("N4", Mx))
            ],
            Nota = $"El dólar canadiense y el euro se calculan con la equivalencia de Banxico de {t.Equivalencia.Mes} (art. 20 del CFF)."
        });

        return new MensajeCorreo
        {
            Tipo = "Tipo de cambio",
            Para = [usuario.Email.Trim()],
            Asunto = $"Actualización de tipo de cambio {t.Fecha:dd/MM/yyyy} | CFDI Manager",
            CuerpoHtml = html,
            CuerpoTexto = texto,
            EnviadoPor = "Aviso automático"
        };
    }

    /// <summary>Los tres tipos de cambio del día, o null si el DOF aún no los publica (o es inhábil).</summary>
    public async Task<TiposCambioDia?> ObtenerAsync(DateTime fecha, CancellationToken ct)
    {
        HttpClient cliente = http.CreateClient();
        cliente.Timeout = TimeSpan.FromSeconds(60);

        // Se piden varios días: para uno solo sin publicar, el SIDOF contesta 404 y parecería una falla.
        ValorIndicador? dolar = (await IndicadoresEconomicosService.DolarDofAsync(cliente, fecha.AddDays(-15), fecha, ct)).FirstOrDefault(v => v.Fecha == fecha);

        if (dolar is null || await EquivalenciaAsync(cliente, fecha, ct) is not { } tabla)
            return null;

        return new TiposCambioDia(fecha, dolar.Valor,
            Math.Round(dolar.Valor * tabla.Cad, 4, MidpointRounding.AwayFromZero),
            Math.Round(dolar.Valor * tabla.Eur, 4, MidpointRounding.AwayFromZero), tabla);
    }

    /// <summary>La última tabla publicada hasta la fecha; null si la edición de ese día aún no está completa.</summary>
    private async Task<EquivalenciaMonedas?> EquivalenciaAsync(HttpClient cliente, DateTime fecha, CancellationToken ct)
    {
        EquivalenciaGuardada? guardada = Leer<EquivalenciaGuardada>(ClaveEquivalencia);

        if (guardada is not null && guardada.RevisadoHasta >= fecha)
            return guardada.Tabla;

        DateTime limite = guardada?.RevisadoHasta ?? fecha.AddDays(-DiasBusqueda);

        for (DateTime dia = fecha; dia > limite; dia = dia.AddDays(-1))
        {
            if (dia.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                continue;

            List<(int Nota, string Titulo)> notas = await NotasAsync(cliente, dia, ct);

            // Sin la nota del dólar, la edición de hoy aún se está cargando y podría faltar la tabla nueva.
            if (dia == fecha && !notas.Any(n => n.Titulo.StartsWith("Tipo de cambio para solventar", StringComparison.OrdinalIgnoreCase)))
                return null;

            (int nota, string titulo) = notas.FirstOrDefault(n => n.Titulo.StartsWith("Equivalencia de las monedas", StringComparison.OrdinalIgnoreCase));

            if (titulo is not null)
            {
                EquivalenciaMonedas tabla = await TablaAsync(cliente, nota, titulo, dia, ct);
                Guardar(ClaveEquivalencia, JsonSerializer.Serialize(new EquivalenciaGuardada(tabla, fecha)));
                return tabla;
            }
        }

        if (guardada is null)
            throw new InvalidOperationException($"El DOF no tiene la equivalencia de monedas en los {DiasBusqueda} días anteriores al {fecha:dd/MM/yyyy}.");

        Guardar(ClaveEquivalencia, JsonSerializer.Serialize(guardada with { RevisadoHasta = fecha }));
        return guardada.Tabla;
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
                    // Fuera de este margen se leyó otra cosa: mejor no avisar que avisar mal.
                    if (Equivalencia().IsMatch(c) && decimal.Parse(c, CultureInfo.InvariantCulture) is > 0.3m and < 3m and var valor)
                        return valor;
                }
            }

            throw new InvalidOperationException($"No se pudo leer la equivalencia de {pais} en la nota {nota} del DOF.");
        }
    }

    private string? Configuracion(string clave)
    {
        using IServiceScope scope = scopes.CreateScope();
        return scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerConfiguracionApp(clave);
    }

    private void Guardar(string clave, string valor)
    {
        using IServiceScope scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().GuardarConfiguracionApp(clave, valor);
    }

    private T? Leer<T>(string clave) where T : class =>
        Configuracion(clave) is { Length: > 0 } json ? JsonSerializer.Deserialize<T>(json) : null;

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Etiquetas();

    [GeneratedRegex(@"^\d+\.\d{3,6}$")]
    private static partial Regex Equivalencia();

    [GeneratedRegex(@"mes de (\p{L}+ de \d{4})", RegexOptions.IgnoreCase)]
    private static partial Regex MesTitulo();
}

/// <summary>En días hábiles, de 7:00 a 22:00, pregunta al DOF cada 5 minutos hasta enviar el aviso del día.</summary>
public sealed class AvisoTipoCambioHostedService(AvisoTipoCambioService aviso, ILogger<AvisoTipoCambioHostedService> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        string ultimoError = "";

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), ct);

            while (!ct.IsCancellationRequested)
            {
                DateTime ahora = DateTime.Now;

                if (ahora.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && ahora.Hour is >= 7 and < 22)
                {
                    try
                    {
                        await aviso.RevisarAsync(ct);
                        ultimoError = "";
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        // Con el DOF caído fallaría cada 5 minutos: se anota una vez por error distinto.
                        if (ex.Message != ultimoError)
                            registro.LogWarning(ex, "Aviso de tipo de cambio");

                        ultimoError = ex.Message;
                    }
                }

                await Task.Delay(TimeSpan.FromMinutes(5), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
