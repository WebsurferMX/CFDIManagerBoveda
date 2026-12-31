using System.Text.Json;
using CFDIManager.Web.Services.Correo;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Sinube.GrupoBh;

public sealed class ConfiguracionGrupoBh
{
    /// <summary>La tarea diaria está encendida.</summary>
    public bool Activa { get; set; }

    public TimeOnly Hora { get; set; } = new(1, 0);

    /// <summary>Además del mes en curso, el anterior.</summary>
    public bool MesAnterior { get; set; } = true;

    /// <summary>A quién se manda el reporte al terminar; vacío, solo queda en pantalla.</summary>
    public string Correos { get; set; } = "";

    /// <summary>EmpresaId de las que suben facturas de clientes y de proveedores.</summary>
    public HashSet<long> Clientes { get; set; } = [];

    public HashSet<long> Proveedores { get; set; } = [];

    public bool Incluye(long empresaId, bool clientes) => (clientes ? Clientes : Proveedores).Contains(empresaId);
}

/// <summary>
/// Herramientas → Grupo BH: sube a SINUBE lo que falta de las empresas del grupo, a una hora o al momento, y deja un
/// reporte por corrida. Decide qué falta con <see cref="RevisionSinubeService"/> y envía con
/// <see cref="EnvioSinubeSegundoPlano"/>, igual que Importación a SINUBE. Lo que pide el criterio de una persona no se
/// envía, solo se reporta: lo borrado en SINUBE después de subirlo y lo marcado "ya existe" sin su UUID.
/// </summary>
public sealed class CargaGrupoBhService(
    IServiceScopeFactory scopes, EnvioSinubeSegundoPlano envios, IHostApplicationLifetime vida, ILogger<CargaGrupoBhService> log)
{
    /// <summary>Las empresas del grupo.</summary>
    public static readonly IReadOnlyList<string> Rfcs =
        ["BTM141125TA7", "PZA1312192R8", "PLI110923VB4", "TIL070521LN5", "GGJ051220T79", "UNI200212KLA", "BGA2508041J4"];

    public const string Programada = "Programada";
    public const string Manual = "Manual";
    public const string Revision = "Solo revisión";

    private const string ClaveConfiguracion = "grupo_bh";

    // Aparte de la configuración: la tarea la mueve cada día y no debe pisar lo que se guarda en pantalla.
    private const string ClaveProxima = "grupo_bh_proxima";

    /// <summary>Cuánto se espera a que termine un envío que alguien inició a mano en la misma empresa.</summary>
    private static readonly TimeSpan EsperaMaxima = TimeSpan.FromMinutes(30);

    private readonly object _candado = new();
    private CancellationTokenSource? _cancelacion;

    public bool EnCurso => _cancelacion is not null;

    public string Paso { get; private set; } = "";

    /// <summary>El envío que va en este momento, para mostrar su avance.</summary>
    public EnvioSinubeSegundoPlano.Trabajo? EnvioActual { get; private set; }

    public event Action? Cambio;

    // ───────────── Configuración ─────────────

    public ConfiguracionGrupoBh Leer() =>
        ConRepo(r => r.ObtenerConfiguracionApp(ClaveConfiguracion)) is { Length: > 0 } json
            ? JsonSerializer.Deserialize<ConfiguracionGrupoBh>(json)!
            : new ConfiguracionGrupoBh();

    /// <summary>Guarda y vuelve a calcular la siguiente corrida: si la hora ya pasó hoy, es mañana.</summary>
    public void Guardar(ConfiguracionGrupoBh c)
    {
        c.Correos = string.Join(", ", CorreoService.SepararCorreos(c.Correos));

        ConRepo(r =>
        {
            r.GuardarConfiguracionApp(ClaveConfiguracion, JsonSerializer.Serialize(c));
            r.GuardarConfiguracionApp(ClaveProxima, c.Activa ? Siguiente(c.Hora, DateTime.Now).ToString("s") : "");
            return 0;
        });
    }

    public DateTime? Proxima() =>
        DateTime.TryParse(ConRepo(r => r.ObtenerConfiguracionApp(ClaveProxima)), out DateTime p) ? p : null;

    public static DateTime Siguiente(TimeOnly hora, DateTime desde)
    {
        DateTime hoy = desde.Date + hora.ToTimeSpan();
        return hoy > desde ? hoy : hoy.AddDays(1);
    }

    public List<EmpresaDto> Empresas() => ConRepo(r => r.ObtenerEmpresasActivas())
        .Where(e => Rfcs.Contains(e.Rfc, StringComparer.OrdinalIgnoreCase))
        .OrderBy(e => e.NombreParaMostrar)
        .ToList();

    public List<CorridaGrupoBhDto> Historial() => ConRepo(r => r.ObtenerCorridasGrupoBh(60));

    public ReporteGrupoBh? Reporte(long corridaId) =>
        ConRepo(r => r.ObtenerReporteGrupoBh(corridaId)) is { Length: > 2 } json ? JsonSerializer.Deserialize<ReporteGrupoBh>(json) : null;

    // ───────────── Corrida ─────────────

    /// <summary>Si ya es la hora, sube. La siguiente se fija antes de empezar: un error no la repite cada minuto.</summary>
    internal async Task RevisarHoraAsync()
    {
        ConfiguracionGrupoBh c = Leer();

        if (!c.Activa || EnCurso || Proxima() is not DateTime proxima || proxima > DateTime.Now)
            return;

        ConRepo(r =>
        {
            r.GuardarConfiguracionApp(ClaveProxima, Siguiente(c.Hora, DateTime.Now).ToString("s"));
            return 0;
        });

        if (Iniciar(Programada) is Task tarea)
            await tarea;
    }

    /// <summary>Empieza en segundo plano; null si ya hay una en curso.</summary>
    public Task? Iniciar(string origen)
    {
        CancellationTokenSource cancelacion;

        lock (_candado)
        {
            if (_cancelacion is not null)
                return null;

            cancelacion = _cancelacion = CancellationTokenSource.CreateLinkedTokenSource(vida.ApplicationStopping);
        }

        // Task.Run hereda Bitacora.Actual: la carga a mano queda a nombre de quien la inició.
        return Task.Run(() => CorrerAsync(origen, cancelacion));
    }

    public void Detener()
    {
        lock (_candado)
            _cancelacion?.Cancel();
    }

    private async Task CorrerAsync(string origen, CancellationTokenSource cancelacion)
    {
        CancellationToken ct = cancelacion.Token;
        var reporte = new ReporteGrupoBh { Inicio = DateTime.Now, Origen = origen, Estado = "En curso" };
        long corridaId = 0;

        try
        {
            ConfiguracionGrupoBh c = Leer();
            corridaId = ConRepo(r => r.IniciarCorridaGrupoBh(origen));
            Avisar("Iniciando…");

            var mes = new DateTime(reporte.Inicio.Year, reporte.Inicio.Month, 1);
            DateTime[] periodos = c.MesAnterior ? [mes.AddMonths(-1), mes] : [mes];

            foreach (EmpresaDto empresa in Empresas())
            {
                foreach (bool clientes in new[] { true, false })
                {
                    if (!c.Incluye(empresa.EmpresaId, clientes))
                        continue;

                    foreach (DateTime periodo in periodos)
                    {
                        ct.ThrowIfCancellationRequested();

                        var fila = new FilaGrupoBh
                        {
                            EmpresaId = empresa.EmpresaId, Rfc = empresa.Rfc, Empresa = empresa.NombreParaMostrar,
                            Clientes = clientes, Periodo = periodo
                        };
                        reporte.Filas.Add(fila);

                        try
                        {
                            await ProcesarAsync(empresa, fila, origen == Revision, ct);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            fila.Aviso = "Se detuvo antes de terminar.";
                            throw;
                        }
                        catch (Exception ex)
                        {
                            // Una empresa que falla no detiene a las demás.
                            log.LogWarning(ex, "Grupo BH: {Rfc} {Lado} {Periodo:yyyy-MM}", fila.Rfc, fila.Lado, periodo);
                            fila.Aviso = ex.Message;
                        }

                        Guardar(corridaId, reporte, terminada: false);
                    }
                }
            }

            reporte.Estado = reporte.PorRevisar > 0 || reporte.ConAviso > 0 ? "Con pendientes" : "Correcta";
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            reporte.Estado = vida.ApplicationStopping.IsCancellationRequested ? "Interrumpida" : "Detenida";
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Falló la carga a SINUBE de Grupo BH");
            reporte.Estado = "Error";
        }

        reporte.Fin = DateTime.Now;

        try
        {
            if (origen != Revision && !vida.ApplicationStopping.IsCancellationRequested)
                await EnviarReporteAsync(reporte);

            if (corridaId > 0)
                Guardar(corridaId, reporte, terminada: true);

            Bitacora.Registrar(TipoMovimiento.Salida, "Grupo BH", $"Carga a SINUBE ({origen})",
                $"{reporte.Estado}: {reporte.PorSubir:N0} por subir, {reporte.Subidos:N0} subidos, {reporte.PorRevisar:N0} por revisar", 0);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "No se pudo guardar el reporte de Grupo BH");
        }
        finally
        {
            lock (_candado)
                _cancelacion = null;

            cancelacion.Dispose();
            EnvioActual = null;
            Avisar("");
        }
    }

    private async Task ProcesarAsync(EmpresaDto empresa, FilaGrupoBh fila, bool soloRevisar, CancellationToken ct)
    {
        string titulo = $"{fila.Empresa} · {fila.Lado} · {fila.Periodo:MM/yyyy}";
        Avisar($"Revisando {titulo}");

        using IServiceScope scope = scopes.CreateScope();
        var sinube = scope.ServiceProvider.GetRequiredService<SinubeService>();
        SinubeConfiguracionDto config = sinube.ObtenerConfiguracion(empresa);

        // La revisión consulta SINUBE con usuario y contraseña, también en proveedores.
        if (SinubeService.FaltanDatos(config, requierePassword: true) is string falta)
        {
            fila.Aviso = falta;
            return;
        }

        RevisionSinube r = await scope.ServiceProvider.GetRequiredService<RevisionSinubeService>()
            .ConsultarAsync(empresa, config, fila.Clientes, fila.Periodo, cancelacion: ct);

        // Lo que alguien borró en SINUBE no se vuelve a subir solo: se decide en Importación a SINUBE.
        var borrados = r.Borrados.Select(b => b.Uuid).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> archivos = borrados.Count == 0
            ? r.PorSubir
            : r.PorSubir.Where(a => !borrados.Contains(RevisionSinubeService.DatosDeArchivo(a).Uuid)).ToList();

        fila.Xml = r.Archivos - r.Nomina;
        fila.YaEnSinube = r.EnSinube;
        fila.PorSubir = archivos.Count;

        Reportar(r.Borrados, "BORRADO", "Se subió y después se borró en SINUBE; no se vuelve a subir solo.");
        Reportar(r.ConfirmadosSinEncontrar, "SIN UUID", "Marcado como ya en SINUBE, pero SINUBE no lo tiene con su UUID (folio repetido).");
        Reportar(r.PagosBloqueados, "FOLIO", "Otro pago ya ocupa ese serie-folio en SINUBE y no hay serie alterna libre.");

        if (soloRevisar || archivos.Count == 0)
            return;

        EnvioSinubeSegundoPlano.Trabajo trabajo = await IniciarEnvioAsync(new EnvioSinubeSegundoPlano.Solicitud
        {
            Empresa = empresa,
            Origen = fila.Clientes ? EnvioSinubeSegundoPlano.Clientes : EnvioSinubeSegundoPlano.Proveedores,
            Tandas = [new(archivos, config)],
            Periodo = fila.Periodo,
            EnSinube = new(r.YaEnSinube, r.PagosEnSinube)
        }, titulo, ct);

        EnvioActual = trabajo;
        Avisar($"Subiendo {titulo}");

        using (ct.Register(() => envios.Cancelar(trabajo)))
            await trabajo.Tarea;

        EnvioActual = null;

        fila.Detalle.AddRange(trabajo.Avance().Envios.Select(e => new DetalleGrupoBh
        {
            Estatus = e.Estatus, Tipo = e.TipoComprobante, Serie = e.Serie, Folio = e.Folio, Fecha = e.FechaCfdi,
            Rfc = e.Rfc, Nombre = e.Nombre, Uuid = e.Uuid, Mensaje = e.Mensaje
        }));

        if (trabajo.Error is not null)
            fila.Aviso = trabajo.Error;
        else if (trabajo.Detenido)
        {
            ct.ThrowIfCancellationRequested();
            fila.Aviso = "El envío se detuvo en Importación a SINUBE.";
        }

        void Reportar(IEnumerable<(string Uuid, string Serie, string Folio)> cfdi, string estatus, string mensaje) =>
            fila.Detalle.AddRange(cfdi.Select(x => new DetalleGrupoBh
                { Estatus = estatus, Serie = x.Serie, Folio = x.Folio, Uuid = x.Uuid, Mensaje = mensaje }));
    }

    private async Task<EnvioSinubeSegundoPlano.Trabajo> IniciarEnvioAsync(EnvioSinubeSegundoPlano.Solicitud s, string titulo, CancellationToken ct)
    {
        DateTime limite = DateTime.Now + EsperaMaxima;

        while (true)
        {
            if (envios.Iniciar(s) is { } trabajo)
                return trabajo;

            if (DateTime.Now >= limite)
                throw new InvalidOperationException("La empresa tenía otro envío a SINUBE en curso.");

            Avisar($"Esperando otro envío en curso: {titulo}");
            await Task.Delay(TimeSpan.FromSeconds(15), ct);
        }
    }

    // ───────────── Reporte ─────────────

    private async Task EnviarReporteAsync(ReporteGrupoBh r)
    {
        List<string> para = CorreoService.SepararCorreos(Leer().Correos);

        if (para.Count == 0)
            return;

        Avisar("Enviando el reporte…");

        try
        {
            (string html, string texto) = PlantillaCorreo.Construir(new PlantillaCorreo.Contenido
            {
                Titulo = "Grupo BH: carga a SINUBE",
                Parrafos = [$"{r.Estado}. Subidos: {r.Subidos:N0} de {r.PorSubir:N0}. Por revisar: {r.PorRevisar:N0}. El detalle va en el Excel adjunto."],
                Datos = r.Filas.GroupBy(f => (f.Rfc, f.Empresa))
                    .Select(g => ($"{g.Key.Empresa} ({g.Key.Rfc})",
                        $"{g.Sum(f => f.Subidos):N0} de {g.Sum(f => f.PorSubir):N0} subidos" +
                        (g.Sum(f => f.PorRevisar) is > 0 and int n ? $" · {n:N0} por revisar" : "") +
                        string.Concat(g.Where(f => f.Aviso != "").Select(f => $" · {f.Lado} {f.Periodo:MM/yyyy}: {f.Aviso}"))))
                    .ToList(),
                Nota = $"Inicio {r.Inicio:dd/MM/yyyy HH:mm}, fin {r.Fin:dd/MM/yyyy HH:mm}."
            });

            using IServiceScope scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CorreoService>().EnviarAsync(new MensajeCorreo
            {
                Tipo = "Grupo BH",
                Para = para,
                Asunto = $"Grupo BH · Carga a SINUBE {r.Inicio:dd/MM/yyyy} · {r.Estado}",
                CuerpoHtml = html,
                CuerpoTexto = texto,
                Adjuntos = [new AdjuntoCorreo(ReporteGrupoBhExcel.Nombre(r), ReporteGrupoBhExcel.TipoContenido, ReporteGrupoBhExcel.Generar(r))],
                EnviadoPor = "Grupo BH"
            }, cancelacion: vida.ApplicationStopping);

            r.Correo = $"Enviado a {string.Join(", ", para)}";
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Reporte de Grupo BH por correo");
            r.Correo = $"No se pudo enviar: {ex.Message}";
        }
    }

    private void Guardar(long corridaId, ReporteGrupoBh r, bool terminada)
    {
        ConRepo(repo =>
        {
            repo.GuardarCorridaGrupoBh(corridaId, r.Estado, JsonSerializer.Serialize(r), terminada);
            return 0;
        });
        Avisar(Paso);
    }

    private T ConRepo<T>(Func<PostgreSqlRepository, T> uso)
    {
        using IServiceScope scope = scopes.CreateScope();
        return uso(scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>());
    }

    private void Avisar(string paso)
    {
        Paso = paso;

        try
        {
            Cambio?.Invoke();
        }
        catch (Exception ex)
        {
            // Una pantalla que falla al pintar no detiene la carga.
            log.LogDebug(ex, "Aviso de avance de Grupo BH");
        }
    }

    internal void CerrarInterrumpidas() => ConRepo(r =>
    {
        r.CerrarCorridasGrupoBhInterrumpidas();
        return 0;
    });
}

/// <summary>
/// Cada 30 s mira si ya es la hora de la carga. Solo en el servicio de Windows: una copia de desarrollo o la app de
/// escritorio con la misma base subirían todo dos veces. Si el servicio estaba apagado a esa hora, sube al arrancar.
/// </summary>
public sealed class CargaGrupoBhHostedService(CargaGrupoBhService carga, ILogger<CargaGrupoBhHostedService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService())
            return;

        try
        {
            await Task.Yield();

            try
            {
                carga.CerrarInterrumpidas();
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Cargas interrumpidas de Grupo BH");
            }

            await Task.Delay(TimeSpan.FromMinutes(2), ct);

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await carga.RevisarHoraAsync();
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    log.LogError(ex, "Carga programada de Grupo BH");
                }

                await Task.Delay(TimeSpan.FromSeconds(30), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
