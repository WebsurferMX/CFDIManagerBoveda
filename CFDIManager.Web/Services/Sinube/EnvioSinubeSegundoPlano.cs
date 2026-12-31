using System.Collections.Concurrent;
using CFDIParser.Models;

namespace CFDIManager.Web.Services.Sinube;

/// <summary>
/// Envíos a SINUBE en segundo plano (clientes, proveedores, clientes sin folio y XML Azulejeras). Siguen aunque el
/// usuario cambie de pantalla o de empresa, o cierre la app; al volver, la pantalla se reconecta con el avance por
/// medio de <see cref="Cambio"/>. Solo los detienen <see cref="Cancelar"/> y el apagado del servicio: lo ya enviado
/// queda en sinube_envios, así que al volver a importar se omite.
/// </summary>
public sealed class EnvioSinubeSegundoPlano(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime vida,
    ILogger<EnvioSinubeSegundoPlano> log)
{
    public const string Clientes = "C";
    public const string Proveedores = "P";
    public const string ClientesSinFolio = "S";
    public const string Azulejeras = "A";

    /// <summary>Cuánto se conserva el resultado de un envío terminado.</summary>
    private static readonly TimeSpan Conservar = TimeSpan.FromHours(24);

    /// <param name="Nota">Se agrega al mensaje de los que SINUBE acepta.</param>
    public sealed record Tanda(List<string> Archivos, SinubeConfiguracionDto Configuracion, string? Nota = null);

    /// <summary>Lo que SINUBE ya tiene, consultado antes de enviar.</summary>
    public sealed record Existentes(IReadOnlySet<string>? Uuids, IReadOnlyDictionary<string, string>? Pagos);

    public sealed class Solicitud
    {
        public required EmpresaDto Empresa { get; init; }

        /// <summary>Clientes, Proveedores, ClientesSinFolio o Azulejeras.</summary>
        public required string Origen { get; init; }

        public required List<Tanda> Tandas { get; init; }
        public DateTime Periodo { get; init; }
        public HashSet<string>? Tipos { get; init; }
        public bool Reenviar { get; init; }
        public bool EnviarConIeps { get; init; }
        public SinubeSinFolioDto? SinFolio { get; init; }
        public Existentes EnSinube { get; init; } = new(null, null);

        /// <summary>Sustituye a <see cref="EnSinube"/> cuando no hubo revisión previa: se consulta al empezar.</summary>
        public Func<SinubeDatosService, Task<Existentes>>? ConsultarExistentes { get; init; }

        public IReadOnlySet<string>? Borrados { get; init; }

        /// <summary>Datos propios de la pantalla para volver a armarse al regresar.</summary>
        public object? Contexto { get; init; }

        public bool EsClientes => Origen != Proveedores;
    }

    public sealed class Trabajo
    {
        private readonly List<SinubeEnvioDto> _envios = [];
        private int _procesados;
        private volatile bool _terminado;

        public required Solicitud Solicitud { get; init; }
        public required int Total { get; init; }
        public DateTime Inicio { get; } = DateTime.Now;
        public bool Detenido { get; internal set; }
        public string? Error { get; internal set; }

        public bool Terminado
        {
            get => _terminado;
            internal set => _terminado = value;
        }

        /// <summary>Su resultado final ya se mostró en pantalla: al volver a entrar no se repite.</summary>
        public bool Visto { get; set; }

        /// <summary>Terminó de recorrer todos los archivos.</summary>
        public bool Completo => Terminado && !Detenido && Error is null;

        internal CancellationTokenSource Cancelacion { get; init; } = new();

        /// <summary>Termina con el envío; no lanza: el resultado queda en Error y Detenido.</summary>
        public Task Tarea { get; internal set; } = Task.CompletedTask;

        /// <summary>Copia de los resultados: el envío sigue agregando mientras la pantalla los pinta.</summary>
        public (List<SinubeEnvioDto> Envios, int Procesados) Avance()
        {
            lock (_envios)
                return (_envios.ToList(), _procesados);
        }

        internal void Agregar(SinubeEnvioDto envio, int procesados)
        {
            lock (_envios)
            {
                _envios.Add(envio);
                _procesados = procesados;
            }
        }
    }

    private readonly ConcurrentDictionary<(long EmpresaId, string Origen), Trabajo> _trabajos = new();
    private readonly object _candado = new();

    /// <summary>Avance o fin de un envío de la empresa (el parámetro es su EmpresaId).</summary>
    public event Action<long>? Cambio;

    /// <summary>El envío en curso o el último que terminó.</summary>
    public Trabajo? Obtener(long empresaId, string origen) =>
        _trabajos.TryGetValue((empresaId, origen), out Trabajo? t) ? t : null;

    /// <summary>De esos orígenes, el envío en curso más reciente o, si no hay, el último que se inició.</summary>
    public Trabajo? Ultimo(long empresaId, IEnumerable<string> origenes) =>
        origenes.Select(o => Obtener(empresaId, o)).OfType<Trabajo>()
            .OrderBy(t => t.Terminado).ThenByDescending(t => t.Inicio).FirstOrDefault();

    /// <summary>
    /// Regresa null si la empresa ya tiene un envío en curso del mismo lado: clientes, sin folio y azulejeras llegan al
    /// mismo destino y no van a la vez; proveedores sí puede ir junto con ellos.
    /// </summary>
    public Trabajo? Iniciar(Solicitud solicitud)
    {
        long empresaId = solicitud.Empresa.EmpresaId;
        Trabajo trabajo;

        lock (_candado)
        {
            if (_trabajos.Values.Any(t => !t.Terminado && t.Solicitud.Empresa.EmpresaId == empresaId &&
                                          t.Solicitud.EsClientes == solicitud.EsClientes))
                return null;

            foreach (Trabajo viejo in _trabajos.Values.Where(t => DateTime.Now - t.Inicio > Conservar))
                Quitar(viejo);

            trabajo = new Trabajo
            {
                Solicitud = solicitud,
                Total = solicitud.Tandas.Sum(t => t.Archivos.Count),
                Cancelacion = CancellationTokenSource.CreateLinkedTokenSource(vida.ApplicationStopping)
            };
            _trabajos[(empresaId, solicitud.Origen)] = trabajo;
        }

        // Task.Run hereda Bitacora.Actual: cada CFDI queda a nombre de quien inició el envío.
        trabajo.Tarea = Task.Run(() => EnviarAsync(trabajo));
        Notificar(empresaId);
        return trabajo;
    }

    public void Cancelar(Trabajo trabajo)
    {
        if (!trabajo.Terminado)
            trabajo.Cancelacion.Cancel();
    }

    /// <summary>Olvida el resultado de un envío terminado.</summary>
    public void Quitar(Trabajo trabajo)
    {
        if (trabajo.Terminado)
            _trabajos.TryRemove(KeyValuePair.Create((trabajo.Solicitud.Empresa.EmpresaId, trabajo.Solicitud.Origen), trabajo));
    }

    /// <summary>Olvida los envíos terminados de la empresa cuyo resultado ya se vio.</summary>
    public void QuitarVistos(long empresaId)
    {
        foreach (Trabajo t in _trabajos.Values.Where(t => t.Visto && t.Solicitud.Empresa.EmpresaId == empresaId))
            Quitar(t);
    }

    /// <summary>Copia para el envío: lo que se cambie después en la pantalla no lo afecta.</summary>
    public static SinubeConfiguracionDto Copiar(SinubeConfiguracionDto configuracion) =>
        System.Text.Json.JsonSerializer.Deserialize<SinubeConfiguracionDto>(
            System.Text.Json.JsonSerializer.Serialize(configuracion))!;

    private async Task EnviarAsync(Trabajo trabajo)
    {
        Solicitud s = trabajo.Solicitud;

        try
        {
            using IServiceScope scope = scopes.CreateScope();
            SinubeService sinube = scope.ServiceProvider.GetRequiredService<SinubeService>();

            Existentes existentes = s.ConsultarExistentes is null
                ? s.EnSinube
                : await s.ConsultarExistentes(scope.ServiceProvider.GetRequiredService<SinubeDatosService>());

            int previos = 0;

            foreach (Tanda tanda in s.Tandas.Where(t => t.Archivos.Count > 0))
            {
                int desplazamiento = previos;

                await sinube.EnviarArchivosAsync(
                    s.Empresa,
                    tanda.Configuracion,
                    s.EsClientes,
                    tanda.Archivos,
                    s.Tipos,
                    s.Reenviar,
                    s.EnviarConIeps,
                    (envio, actual, _) =>
                    {
                        if (tanda.Nota is not null && envio.Estatus == "OK")
                            envio.Mensaje = $"{envio.Mensaje} {tanda.Nota}".Trim();

                        trabajo.Agregar(envio, desplazamiento + actual);
                        Notificar(s.Empresa.EmpresaId);
                        return Task.CompletedTask;
                    },
                    trabajo.Cancelacion.Token,
                    s.SinFolio,
                    existentes.Uuids,
                    existentes.Pagos,
                    s.Borrados);

                previos += tanda.Archivos.Count;
            }
        }
        catch (OperationCanceledException) when (trabajo.Cancelacion.IsCancellationRequested)
        {
            trabajo.Detenido = true;
        }
        catch (Exception ex)
        {
            trabajo.Error = ex.Message;
            log.LogWarning(ex, "Envío a SINUBE ({Origen}) de {Rfc}", s.Origen, s.Empresa.Rfc);
        }
        finally
        {
            trabajo.Terminado = true;
            Notificar(s.Empresa.EmpresaId);
        }
    }

    private void Notificar(long empresaId)
    {
        try
        {
            Cambio?.Invoke(empresaId);
        }
        catch (Exception ex)
        {
            // Una pantalla que falla al pintar no detiene el envío.
            log.LogDebug(ex, "Aviso de avance del envío a SINUBE");
        }
    }
}
