using System.Collections.Concurrent;
using System.Globalization;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>Evaluación de varias empresas en un mes pedida desde la página (Evaluar todas).</summary>
public sealed record SolicitudEvaluacionRiesgo(int Anio, int Mes, IReadOnlyList<long> Empresas, string? Usuario);

/// <summary>Avance de las evaluaciones en segundo plano y cola de las pedidas desde la página.</summary>
public sealed class EstadoEvaluacionRiesgo
{
    private readonly SemaphoreSlim _ahora = new(0, 1);
    private readonly ConcurrentQueue<SolicitudEvaluacionRiesgo> _pendientes = new();

    public bool EnCurso { get; internal set; }

    /// <summary>Qué se evalúa ahora ("Noviembre 2026 · 5 de 117: EMPRESA").</summary>
    public string? Actual { get; internal set; }

    public int Hechas { get; internal set; }
    public int Total { get; internal set; }

    /// <summary>Fin de la última evaluación diaria.</summary>
    public DateTime? UltimaDiaria { get; internal set; }

    public DateTime? SiguienteDiaria { get; internal set; }

    /// <summary>Empresas que fallaron en la última pasada (RFC: mensaje).</summary>
    public List<string> Errores { get; internal set; } = [];

    /// <summary>Se dispara al empezar y terminar cada empresa.</summary>
    public event Action? Cambio;

    public int EnCola => _pendientes.Count;

    internal void Notificar() => Cambio?.Invoke();

    public void Solicitar(SolicitudEvaluacionRiesgo solicitud)
    {
        _pendientes.Enqueue(solicitud);
        Notificar();
        if (_ahora.CurrentCount == 0)
            _ahora.Release();
    }

    internal bool TomarSolicitud(out SolicitudEvaluacionRiesgo? solicitud) => _pendientes.TryDequeue(out solicitud);

    internal async Task EsperarAsync(TimeSpan maximo, CancellationToken ct)
    {
        try
        {
            await _ahora.WaitAsync(maximo, ct);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
        }
    }
}

/// <summary>
/// Evalúa el riesgo fiscal una vez al día (EvaluacionRiesgo:Hora, 03:00 por omisión) del mes anterior y del actual de todas
/// las empresas activas, y atiende las evaluaciones pedidas desde la página. El día de la última evaluación diaria queda en
/// configuracion_app (riesgo_evaluacion_diaria): no se repite al reiniciar ni si otra instancia comparte la base.
/// EvaluacionRiesgo:Habilitada = false la apaga en esta instancia (las pedidas desde la página tampoco se atienden).
/// </summary>
public sealed class EvaluacionRiesgoHostedService(
    IServiceScopeFactory scopes,
    EstadoEvaluacionRiesgo estado,
    IConfiguration configuracion,
    ILogger<EvaluacionRiesgoHostedService> log) : BackgroundService
{
    public const string ClaveUltimaDiaria = "riesgo_evaluacion_diaria";

    private static readonly CultureInfo Mx = new("es-MX");

    private readonly bool _habilitada = configuracion.GetValue("EvaluacionRiesgo:Habilitada", true);

    private readonly TimeSpan _hora = TimeSpan.TryParse(configuracion["EvaluacionRiesgo:Hora"], CultureInfo.InvariantCulture, out TimeSpan h)
        ? h
        : new TimeSpan(3, 0, 0);

    public bool Habilitada => _habilitada;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!_habilitada)
        {
            log.LogInformation("Evaluación automática de riesgo fiscal deshabilitada en esta instancia.");
            return;
        }

        // Después del arranque, de la sincronización de Storage y de la primera pasada de descargas.
        await Task.Delay(TimeSpan.FromSeconds(60), ct);

        while (!ct.IsCancellationRequested)
        {
            try
            {
                while (estado.TomarSolicitud(out SolicitudEvaluacionRiesgo? solicitud) && solicitud is not null)
                    await EvaluarAsync([(solicitud.Anio, solicitud.Mes)], solicitud.Empresas, "MANUAL", solicitud.Usuario, ct);

                if (TocaDiaria(out DateTime? ultima))
                {
                    DateTime hoy = DateTime.Today;
                    using (IServiceScope scope = scopes.CreateScope())
                    {
                        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>()
                            .GuardarConfiguracionApp(ClaveUltimaDiaria, hoy.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    }

                    DateTime anterior = hoy.AddMonths(-1);
                    await EvaluarAsync([(anterior.Year, anterior.Month), (hoy.Year, hoy.Month)], null, "AUTOMATICO", null, ct);
                    estado.UltimaDiaria = DateTime.Now;
                }
                else if (ultima is not null && estado.UltimaDiaria is null)
                {
                    estado.UltimaDiaria = ultima;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogError(ex, "Falló la evaluación de riesgo fiscal");
            }

            DateTime siguiente = DateTime.Today + _hora;
            if (siguiente <= DateTime.Now)
                siguiente = siguiente.AddDays(1);
            estado.SiguienteDiaria = siguiente;
            estado.Notificar();

            TimeSpan espera = siguiente - DateTime.Now;
            await estado.EsperarAsync(espera < TimeSpan.FromHours(1) ? espera + TimeSpan.FromSeconds(5) : TimeSpan.FromHours(1), ct);
        }
    }

    /// <summary>Ya pasó la hora de hoy y la evaluación diaria de hoy no se ha hecho (en esta ni en otra instancia).</summary>
    private bool TocaDiaria(out DateTime? ultima)
    {
        using IServiceScope scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
        string? valor = repo.ObtenerConfiguracionApp(ClaveUltimaDiaria);
        ultima = DateTime.TryParseExact(valor, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime u) ? u : null;

        // La primera vez (recién instalado) no se evalúan todas las empresas a media jornada: empieza en el siguiente horario.
        if (ultima is null && DateTime.Now >= DateTime.Today + _hora)
        {
            repo.GuardarConfiguracionApp(ClaveUltimaDiaria, DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            return false;
        }

        return DateTime.Now >= DateTime.Today + _hora && (ultima is null || ultima < DateTime.Today);
    }

    private async Task EvaluarAsync(List<(int Anio, int Mes)> meses, IReadOnlyList<long>? soloEmpresas, string origen, string? usuario,
        CancellationToken ct)
    {
        using IServiceScope scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
        var motor = scope.ServiceProvider.GetRequiredService<MotorRiesgoService>();

        List<EmpresaDto> empresas = repo.ObtenerEmpresasActivas();
        if (soloEmpresas is not null)
            empresas = empresas.Where(e => soloEmpresas.Contains(e.EmpresaId)).ToList();

        estado.EnCurso = true;
        estado.Hechas = 0;
        estado.Total = empresas.Count * meses.Count;
        estado.Errores = [];
        estado.Notificar();

        try
        {
            foreach ((int anio, int mes) in meses)
            {
                string periodo = new DateTime(anio, mes, 1).ToString("MMMM yyyy", Mx);

                foreach (EmpresaDto empresa in empresas)
                {
                    ct.ThrowIfCancellationRequested();
                    estado.Actual = $"{periodo} · {estado.Hechas + 1} de {estado.Total}: {empresa.NombreParaMostrar}";
                    estado.Notificar();

                    try
                    {
                        await motor.EvaluarAsync(empresa.EmpresaId, anio, mes, origen, usuario, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        log.LogWarning(ex, "No se pudo evaluar el riesgo fiscal de {Rfc} {Anio}-{Mes}", empresa.Rfc, anio, mes);
                        estado.Errores.Add($"{empresa.Rfc} {mes:00}/{anio}: {ex.Message}");
                    }

                    estado.Hechas++;
                    estado.Notificar();
                }
            }

            log.LogInformation("Riesgo fiscal ({Origen}): {Hechas} evaluaciones, {Errores} con error",
                origen, estado.Hechas, estado.Errores.Count);
        }
        finally
        {
            estado.EnCurso = false;
            estado.Actual = null;
            estado.Notificar();
        }
    }
}
