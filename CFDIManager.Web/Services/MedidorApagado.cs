using System.Diagnostics;

namespace CFDIManager.Web.Services;

/// <summary>
/// Anota en el Visor de eventos los apagados lentos del servicio: cada 5 segundos, qué servicios en segundo plano
/// siguen sin terminar y, al final, cuánto tardó. Si todos terminaron y aún tarda, lo que falta es la web (Kestrel,
/// conexiones abiertas). Solo escribe cuando el apagado pasa de 5 segundos, para no llenar el registro.
/// </summary>
public sealed class MedidorApagado(IServiceProvider servicios, ILogger<MedidorApagado> log) : IHostedLifecycleService
{
    private static readonly TimeSpan Intervalo = TimeSpan.FromSeconds(5);

    private readonly Stopwatch _reloj = new();
    private CancellationTokenSource? _fin;

    public Task StartingAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
    public Task StartedAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Antes de detener cualquier servicio: arranca el reloj y la vigilancia.</summary>
    public Task StoppingAsync(CancellationToken ct)
    {
        _reloj.Start();
        _fin = new CancellationTokenSource();

        List<BackgroundService> enSegundoPlano = servicios.GetServices<IHostedService>().OfType<BackgroundService>().ToList();
        _ = VigilarAsync(enSegundoPlano, _fin.Token);

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>Después de detener todos los servicios.</summary>
    public Task StoppedAsync(CancellationToken ct)
    {
        _fin?.Cancel();

        if (_reloj.Elapsed >= Intervalo)
            log.LogWarning("Apagado lento: los servicios tardaron {Segundos:N1} s en detenerse.", _reloj.Elapsed.TotalSeconds);

        return Task.CompletedTask;
    }

    private async Task VigilarAsync(List<BackgroundService> enSegundoPlano, CancellationToken ct)
    {
        try
        {
            while (true)
            {
                await Task.Delay(Intervalo, ct);

                List<string> pendientes = enSegundoPlano
                    .Where(s => s.ExecuteTask is { IsCompleted: false })
                    .Select(s => s.GetType().Name)
                    .ToList();

                log.LogWarning("Apagado: van {Segundos:N0} s. {Pendientes}", _reloj.Elapsed.TotalSeconds,
                    pendientes.Count > 0
                        ? "Siguen sin terminar: " + string.Join(", ", pendientes) + "."
                        : "Los servicios en segundo plano ya terminaron; falta la web (Kestrel o conexiones abiertas).");
            }
        }
        catch (OperationCanceledException)
        {
            // Terminó el apagado.
        }
    }
}
