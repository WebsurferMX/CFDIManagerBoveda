using System.Collections.Concurrent;

namespace CFDIManager.Web.Services.Sat;

/// <summary>Estado de la consulta del Buzón Tributario de una empresa.</summary>
public sealed record EstadoBuzon(bool EnCurso, string Progreso, string Error);

/// <summary>
/// Consultas al Buzón Tributario fuera de la página: siguen aunque se cambie de empresa o de pantalla, van una a la vez
/// (dos sesiones del SAT al mismo tiempo se estorbaban) y cada empresa tiene su avance y su último error.
/// Si el SAT corta la sesión a medio camino se intenta una vez más.
/// </summary>
public sealed class BuzonTributarioService(IServiceScopeFactory scopes, ILogger<BuzonTributarioService> registro)
{
    private readonly ConcurrentDictionary<long, EstadoBuzon> _estados = new();
    private readonly SemaphoreSlim _turno = new(1, 1);

    /// <summary>Cambió el estado de la empresa (avance, error o terminó).</summary>
    public event Action<long>? Cambio;

    public EstadoBuzon Estado(long empresaId) =>
        _estados.TryGetValue(empresaId, out EstadoBuzon? e) ? e : new EstadoBuzon(false, "", "");

    /// <summary>Pide la consulta de la empresa; si ya está en curso no hace nada.</summary>
    public void Solicitar(long empresaId, string rfc)
    {
        lock (_estados)
        {
            if (Estado(empresaId).EnCurso)
                return;

            _estados[empresaId] = new EstadoBuzon(true, "En espera de otra consulta…", "");
        }

        Avisar(empresaId);
        _ = Task.Run(() => ConsultarAsync(empresaId, rfc));
    }

    private async Task ConsultarAsync(long empresaId, string rfc)
    {
        string error = "";

        await _turno.WaitAsync();

        try
        {
            Poner(empresaId, new EstadoBuzon(true, "Iniciando…", ""));
            var progreso = new Progress<string>(texto => Poner(empresaId, new EstadoBuzon(true, texto, "")));

            for (int intento = 1; ; intento++)
            {
                try
                {
                    using IServiceScope scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<DescargaArchivosSatService>().LeerBuzonAsync(empresaId, rfc, progreso);
                    break;
                }
                catch (Exception ex) when (intento == 1 && SeReintenta(ex))
                {
                    registro.LogWarning(ex, "Buzón Tributario de {Rfc}: se reintenta.", rfc);
                    Poner(empresaId, new EstadoBuzon(true, "El SAT cortó la sesión; se intenta otra vez…", ""));
                }
            }
        }
        catch (Exception ex)
        {
            registro.LogError(ex, "Buzón Tributario de {Rfc}", rfc);
            error = ex.Message;
        }
        finally
        {
            _turno.Release();
            Poner(empresaId, new EstadoBuzon(false, "", error));
        }
    }

    /// <summary>Fallas del SAT a medio camino (red, sesión); no las de la e.firma, que se repetirían igual.</summary>
    private static bool SeReintenta(Exception ex) =>
        ex is HttpRequestException or TaskCanceledException ||
        (ex is InvalidOperationException && ex.Message.Contains("Intenta de nuevo", StringComparison.OrdinalIgnoreCase));

    private void Poner(long empresaId, EstadoBuzon estado)
    {
        _estados[empresaId] = estado;
        Avisar(empresaId);
    }

    private void Avisar(long empresaId)
    {
        try
        {
            Cambio?.Invoke(empresaId);
        }
        catch (Exception ex)
        {
            registro.LogDebug(ex, "Aviso del buzón");
        }
    }
}
