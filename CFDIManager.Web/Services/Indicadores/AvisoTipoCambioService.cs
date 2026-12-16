using System.Globalization;
using System.Text.Json;
using CFDIManager.Web.Services.Correo;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Indicadores;

/// <summary>Los tres tipos de cambio para efectos fiscales de un día.</summary>
public sealed record TiposCambioDia(DateTime Fecha, decimal Usd, decimal Cad, decimal Eur, EquivalenciaMonedas Equivalencia);

/// <summary>Quien recibe el aviso: un usuario o, sin UsuarioId, un destinatario adicional.</summary>
public sealed record DestinatarioAviso(long? UsuarioId, string Nombre, string Correo);

/// <summary>Envío a mano por confirmar; Faltan: los que aún no reciben el aviso de ese día.</summary>
public sealed record EnvioManualAviso(TiposCambioDia Tipos, List<DestinatarioAviso> Todos, List<DestinatarioAviso> Faltan);

/// <summary>
/// Tipos de cambio fiscales del día y su aviso por correo a los usuarios activos y a los destinatarios
/// adicionales. El dólar sale del DOF (SIDOF, indicador
/// 158); el euro y el dólar canadiense son ese dólar por la equivalencia mensual que publica Banxico en el DOF (CFF art.
/// 20). La tabla y el dólar salen en la misma edición, así que los tres se completan a la vez.
/// </summary>
public sealed class AvisoTipoCambioService(
    IHttpClientFactory http, IServiceScopeFactory scopes, EquivalenciasDofService equivalencias, IndicadoresEconomicosService indicadores,
    ILogger<AvisoTipoCambioService> registro)
{
    private const string ClaveHabilitado = "tipocambio.aviso";
    private const string ClaveEnviados = "tipocambio.enviados";

    private const string ClaveAdicionales = "tipocambio.adicionales";

    private const int IntentosPorDestinatario = 3;

    /// <summary>Hasta dónde busca el envío a mano los últimos publicados (puentes y fin de año).</summary>
    private const int DiasAtras = 10;

    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");
    private readonly Dictionary<string, int> _fallos = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _turno = new(1, 1);

    /// <summary>A quién se le envió ya el aviso del día; Completo: no se vuelve a intentar solo.</summary>
    private sealed record Enviados(DateTime Fecha, List<long> Usuarios, bool Completo)
    {
        /// <summary>Destinatarios adicionales (no son usuarios) que ya lo recibieron.</summary>
        public List<string> Adicionales { get; init; } = [];

        public bool Incluye(DestinatarioAviso d) =>
            d.UsuarioId is long id ? Usuarios.Contains(id) : Adicionales.Contains(d.Correo, StringComparer.OrdinalIgnoreCase);

        public void Agregar(DestinatarioAviso d)
        {
            if (Incluye(d))
                return;

            if (d.UsuarioId is long id)
                Usuarios.Add(id);
            else
                Adicionales.Add(d.Correo);
        }
    }

    public bool Habilitado
    {
        get => Configuracion(ClaveHabilitado) != "0";
        set => Guardar(ClaveHabilitado, value ? "1" : "0");
    }

    /// <summary>Correos que reciben el aviso sin ser usuarios de la aplicación.</summary>
    public string Adicionales
    {
        get => Configuracion(ClaveAdicionales) ?? "";
        set => Guardar(ClaveAdicionales, string.Join(", ", CorreoService.SepararCorreos(value)));
    }

    /// <summary>Si ya están los tres tipos de cambio de hoy, los envía a quien falte.</summary>
    public async Task RevisarAsync(CancellationToken ct)
    {
        await _turno.WaitAsync(ct);

        try
        {
            DateTime hoy = DateTime.Today;
            Enviados enviados = EnviadosDe(hoy);

            if (enviados.Completo || !Habilitado)
                return;

            using IServiceScope scope = scopes.CreateScope();
            var correo = scope.ServiceProvider.GetRequiredService<CorreoService>();

            if (!correo.EstaConfigurado() || await ObtenerAsync(hoy, ct) is not { } tipos)
                return;

            if (enviados.Usuarios.Count == 0 && _fallos.Count == 0)
            {
                registro.LogInformation("Tipos de cambio del {Fecha:dd/MM/yyyy} completos en el DOF", hoy);
                // La franja y el tablero de riesgo muestran también los de hoy sin esperar su descarga de cada 6 horas.
                await indicadores.ActualizarAsync(ct);
            }

            bool pendientes = false;

            foreach (DestinatarioAviso d in Destinatarios(scope).Where(d => !enviados.Incluye(d)))
            {
                if (_fallos.GetValueOrDefault(d.Correo) >= IntentosPorDestinatario)
                    continue;

                try
                {
                    await EnviarAsync(correo, tipos, d, "Aviso automático", enviados, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    int fallos = _fallos[d.Correo] = _fallos.GetValueOrDefault(d.Correo) + 1;
                    pendientes |= fallos < IntentosPorDestinatario;
                    registro.LogWarning(ex, "Aviso de tipo de cambio a {Correo}, intento {Intento}", d.Correo, fallos);
                }
            }

            if (!pendientes)
            {
                Guardar(ClaveEnviados, JsonSerializer.Serialize(enviados with { Completo = true }));
                _fallos.Clear();
            }
        }
        finally
        {
            _turno.Release();
        }
    }

    /// <summary>
    /// Para el envío a mano: los últimos tipos de cambio publicados (los de hoy o, si aún no salen, los del día hábil
    /// anterior) y a quién irían.
    /// </summary>
    public async Task<EnvioManualAviso> PrepararAsync(CancellationToken ct = default)
    {
        for (DateTime dia = DateTime.Today; dia > DateTime.Today.AddDays(-DiasAtras); dia = dia.AddDays(-1))
        {
            if (dia.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || await ObtenerAsync(dia, ct) is not { } tipos)
                continue;

            using IServiceScope scope = scopes.CreateScope();
            List<DestinatarioAviso> todos = Destinatarios(scope);
            Enviados enviados = EnviadosDe(dia);
            return new EnvioManualAviso(tipos, todos, [.. todos.Where(d => !enviados.Incluye(d))]);
        }

        throw new InvalidOperationException($"El DOF no tiene tipos de cambio en los últimos {DiasAtras} días.");
    }

    /// <summary>Envía a mano, aunque el aviso automático esté apagado o ya haya salido. Devuelve los que fallaron.</summary>
    public async Task<List<string>> EnviarManualAsync(
        TiposCambioDia tipos, IReadOnlyList<DestinatarioAviso> destinatarios, string enviadoPor, CancellationToken ct = default)
    {
        await _turno.WaitAsync(ct);

        try
        {
            using IServiceScope scope = scopes.CreateScope();
            var correo = scope.ServiceProvider.GetRequiredService<CorreoService>();
            Enviados enviados = EnviadosDe(tipos.Fecha);
            List<string> fallidos = [];

            foreach (DestinatarioAviso d in destinatarios)
            {
                try
                {
                    await EnviarAsync(correo, tipos, d, enviadoPor, enviados, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    registro.LogWarning(ex, "Envío a mano del tipo de cambio a {Correo}", d.Correo);
                    fallidos.Add($"{d.Correo}: {ex.Message}");
                }
            }

            return fallidos;
        }
        finally
        {
            _turno.Release();
        }
    }

    private async Task EnviarAsync(
        CorreoService correo, TiposCambioDia tipos, DestinatarioAviso d, string enviadoPor, Enviados enviados, CancellationToken ct)
    {
        await correo.EnviarAsync(Mensaje(tipos, d, enviadoPor), cancelacion: ct);

        // Uno por uno: si el servicio se reinicia a la mitad, nadie lo recibe dos veces. Solo se lleva el control de hoy.
        if (tipos.Fecha == DateTime.Today)
        {
            enviados.Agregar(d);
            Guardar(ClaveEnviados, JsonSerializer.Serialize(enviados));
        }
    }

    private Enviados EnviadosDe(DateTime fecha) =>
        Leer<Enviados>(ClaveEnviados) is { } e && e.Fecha == fecha ? e : new Enviados(fecha, [], false);

    /// <summary>Usuarios activos con correo y los adicionales, sin repetir dirección.</summary>
    private List<DestinatarioAviso> Destinatarios(IServiceScope scope) =>
        [.. scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerUsuarios()
            .Where(u => u.Activo && CorreoService.EsCorreoValido(u.Email))
            .Select(u => new DestinatarioAviso(u.UsuarioId, u.NombreCompleto.Trim(), u.Email.Trim()))
            .Concat(CorreoService.SepararCorreos(Adicionales).Select(c => new DestinatarioAviso(null, "", c)))
            .DistinctBy(d => d.Correo, StringComparer.OrdinalIgnoreCase)];

    public static MensajeCorreo Mensaje(TiposCambioDia t, DestinatarioAviso d, string enviadoPor)
    {
        (string html, string texto) = PlantillaCorreo.Construir(new PlantillaCorreo.Contenido
        {
            Titulo = "Actualización de tipo de cambio",
            Saludo = d.Nombre == "" ? "Hola:" : $"Hola, {d.Nombre}:",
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
            Para = [d.Correo],
            Asunto = $"Actualización de tipo de cambio {t.Fecha:dd/MM/yyyy} | CFDI Manager",
            CuerpoHtml = html,
            CuerpoTexto = texto,
            EnviadoPor = enviadoPor
        };
    }

    /// <summary>Los tres tipos de cambio del día, o null si el DOF aún no los publica (o es inhábil).</summary>
    public async Task<TiposCambioDia?> ObtenerAsync(DateTime fecha, CancellationToken ct)
    {
        HttpClient cliente = http.CreateClient();
        cliente.Timeout = TimeSpan.FromSeconds(60);

        // Se piden varios días: para uno solo sin publicar, el SIDOF contesta 404 y parecería una falla.
        ValorIndicador? dolar = (await IndicadoresEconomicosService.DolarDofAsync(cliente, fecha.AddDays(-15), fecha, ct)).FirstOrDefault(v => v.Fecha == fecha);

        if (dolar is null)
            return null;

        (IReadOnlyList<EquivalenciaMonedas> tablas, DateTime revisado) = await equivalencias.ObtenerAsync(fecha, ct);

        if (revisado < fecha || EquivalenciasDofService.Vigente(tablas, fecha) is not { } tabla)
            return null;

        return new TiposCambioDia(fecha, dolar.Valor,
            EquivalenciaMonedas.EnPesos(dolar.Valor, tabla.Cad),
            EquivalenciaMonedas.EnPesos(dolar.Valor, tabla.Eur), tabla);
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
