using System.Collections.Concurrent;
using CFDIManager.Web.Services.Cif;

namespace CFDIManager.Web.Services.Sat;

/// <summary>Resultado de una empresa en la descarga masiva: estado "", pendiente, trabajando, ok o error.</summary>
public sealed record EstadoDescargaMasiva(string Estado, string Mensaje);

/// <summary>
/// Descarga masiva de opinión de cumplimiento SAT, constancia y opinión IMSS (Empresas → Descarga SAT) fuera de la página:
/// sigue aunque se salga de la pantalla y, al volver, se ve el avance. Va una empresa a la vez
/// (el SAT corta sesiones si se le piden varias juntas) y solo hay una descarga masiva en curso.
/// </summary>
public sealed class DescargaMasivaSatService(IServiceScopeFactory scopes, ILogger<DescargaMasivaSatService> registro)
{
    private static readonly System.Globalization.CultureInfo Mx = new("es-MX");

    private readonly ConcurrentDictionary<long, EstadoDescargaMasiva> _estados = new();
    private readonly object _candado = new();
    private CancellationTokenSource? _cancelacion;

    /// <summary>Cambió el avance (una empresa, el contador o terminó).</summary>
    public event Action? Cambio;

    public bool Trabajando { get; private set; }
    public bool Deteniendo => _cancelacion?.IsCancellationRequested == true;
    public int Hechas { get; private set; }
    public int Total { get; private set; }

    /// <summary>Resumen de la última descarga que terminó y si tuvo errores o se detuvo.</summary>
    public string Resumen { get; private set; } = "";
    public bool ResumenConError { get; private set; }

    /// <summary>Número de la descarga; cambia al iniciar otra (la página lo usa para saber si ya vio el resumen).</summary>
    public int Corrida { get; private set; }

    /// <summary>Empresas a las que se les bajó algo en la última descarga.</summary>
    public IReadOnlyCollection<long> Cambiadas { get; private set; } = [];

    public EstadoDescargaMasiva Estado(long empresaId) =>
        _estados.TryGetValue(empresaId, out EstadoDescargaMasiva? e) ? e : new EstadoDescargaMasiva("", "");

    /// <summary>Inicia la descarga; false si ya hay otra en curso.</summary>
    /// <remarks>La opinión IMSS va al final de cada empresa (el Buzón IMSS tarda) y solo con e.firma (<c>ConFiel</c>).</remarks>
    public bool Iniciar(IReadOnlyList<(long EmpresaId, string Rfc, bool ConFiel)> empresas, bool conOpinion, bool conConstancia, bool conImss)
    {
        lock (_candado)
        {
            if (Trabajando)
                return false;

            _estados.Clear();
            foreach ((long id, _, _) in empresas)
                _estados[id] = new EstadoDescargaMasiva("pendiente", "");

            _cancelacion = new CancellationTokenSource();
            Trabajando = true;
            Hechas = 0;
            Total = empresas.Count;
            Resumen = "";
            ResumenConError = false;
            Cambiadas = [];
            Corrida++;
        }

        CancellationToken ct;
        lock (_candado)
            ct = _cancelacion!.Token;

        Avisar();
        _ = Task.Run(() => DescargarAsync(empresas, conOpinion, conConstancia, conImss, ct));
        return true;
    }

    public void Detener()
    {
        lock (_candado)
            _cancelacion?.Cancel();

        Avisar();
    }

    private async Task DescargarAsync(IReadOnlyList<(long EmpresaId, string Rfc, bool ConFiel)> empresas, bool conOpinion, bool conConstancia, bool conImss, CancellationToken ct)
    {
        int conError = 0;
        var cambiadas = new List<long>();

        try
        {
            foreach ((long empresaId, string rfc, bool conFiel) in empresas)
            {
                if (ct.IsCancellationRequested)
                    break;

                var errores = new List<string>();
                var bajados = new List<string>();

                using IServiceScope scope = scopes.CreateScope();
                DescargaArchivosSatService descarga = scope.ServiceProvider.GetRequiredService<DescargaArchivosSatService>();

                if (conOpinion && !ct.IsCancellationRequested)
                {
                    Poner(empresaId, "trabajando", "Opinión…");

                    try
                    {
                        OpinionCumplimientoDto o = await descarga.DescargarOpinionAsync(empresaId, rfc, ct);
                        bajados.Add($"opinión {o.Sentido.ToLower(Mx)}");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                    }
                    catch (Exception ex)
                    {
                        registro.LogWarning(ex, "Descarga masiva: opinión de {Rfc}", rfc);
                        errores.Add($"Opinión: {ex.Message}");
                    }
                }

                if (conConstancia && !ct.IsCancellationRequested)
                {
                    Poner(empresaId, "trabajando", "Constancia…");

                    try
                    {
                        await descarga.DescargarConstanciaAsync(empresaId, rfc, ct);
                        bajados.Add("constancia");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                    }
                    catch (Exception ex)
                    {
                        registro.LogWarning(ex, "Descarga masiva: constancia de {Rfc}", rfc);
                        errores.Add($"Constancia: {ex.Message}");
                    }
                }

                // Sin e.firma no se entra al Buzón IMSS: se avisa, pero no cuenta como falla si lo del SAT bajó.
                string? avisoImss = null;

                if (conImss && !conFiel)
                    avisoImss = "IMSS: sin e.firma";
                else if (conImss && !ct.IsCancellationRequested)
                {
                    Poner(empresaId, "trabajando", "Opinión IMSS…");

                    try
                    {
                        OpinionCumplimientoDto o = await descarga.DescargarOpinionImssAsync(empresaId, rfc, ct);
                        bajados.Add($"opinión IMSS {o.Sentido.ToLower(Mx)}");
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                    }
                    catch (Exception ex)
                    {
                        registro.LogWarning(ex, "Descarga masiva: opinión IMSS de {Rfc}", rfc);
                        errores.Add($"IMSS: {ex.Message}");
                    }
                }

                if (bajados.Count > 0)
                    cambiadas.Add(empresaId);

                if (avisoImss is not null && bajados.Count == 0 && errores.Count == 0)
                    errores.Add(avisoImss);

                if (errores.Count > 0)
                {
                    conError++;
                    if (bajados.Count > 0)
                        errores.Insert(0, $"Bajó {string.Join(" y ", bajados)}");

                    Poner(empresaId, "error", string.Join(" · ", errores));
                }
                else if (bajados.Count > 0)
                    Poner(empresaId, "ok", $"Bajó {string.Join(" y ", bajados)}" + (avisoImss is null ? "" : $" · {avisoImss}"));
                else
                    Poner(empresaId, "", "");

                Hechas++;
                Avisar();
            }
        }
        catch (Exception ex)
        {
            registro.LogError(ex, "Descarga masiva de opiniones y constancia");
        }
        finally
        {
            bool detenida = ct.IsCancellationRequested;

            foreach ((long id, EstadoDescargaMasiva e) in _estados)
                if (e.Estado is "pendiente" or "trabajando")
                    _estados[id] = new EstadoDescargaMasiva("", "");

            string resumen = $"{Hechas - conError} de {Total} empresa(s) sin errores" + (conError > 0 ? $", {conError} con error" : "") + ".";

            lock (_candado)
            {
                Resumen = detenida ? $"Descarga detenida: {resumen}"
                    : conError > 0 ? $"Terminó: {resumen} Las que fallaron se pueden bajar desde su pestaña General."
                    : $"Terminó: {resumen}";
                ResumenConError = detenida || conError > 0;
                Cambiadas = cambiadas;
                _cancelacion?.Dispose();
                _cancelacion = null;
                Trabajando = false;
            }

            Avisar();
        }
    }

    private void Poner(long empresaId, string estado, string mensaje)
    {
        _estados[empresaId] = new EstadoDescargaMasiva(estado, mensaje);
        Avisar();
    }

    private void Avisar()
    {
        try
        {
            Cambio?.Invoke();
        }
        catch (Exception ex)
        {
            registro.LogDebug(ex, "Aviso de la descarga masiva");
        }
    }
}
