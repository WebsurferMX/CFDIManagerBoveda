using CFDIManager.Web.Services.Cif;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Sat;

public sealed class ResultadoDescargaDeclaraciones
{
    public int Encontradas { get; set; }
    public int Nuevas { get; set; }
    public int YaGuardadas { get; set; }
    public int SinPdf { get; set; }
    public List<string> Errores { get; } = [];

    public string Resumen =>
        Encontradas == 0
            ? "El SAT no tiene declaraciones presentadas para ese ejercicio."
            : $"{Encontradas} en el SAT: {Nuevas} nueva(s), {YaGuardadas} ya guardada(s)" +
              (SinPdf > 0 ? $", {SinPdf} sin acuse disponible" : "") +
              (Errores.Count > 0 ? $", {Errores.Count} con error" : "") + ".";
}

/// <summary>
/// Descarga del SAT con la CIEC guardada de la empresa: opinión de cumplimiento y constancia
/// (portal del SAT con la e.firma o SAT Móvil, sin captcha) y acuses de declaraciones (portal del SAT, con captcha por sesión).
/// </summary>
public sealed class DescargaArchivosSatService : IDisposable
{
    private readonly PostgreSqlRepository _repo;
    private readonly CiecProtector _protector;
    private readonly SatMovilCliente _satMovil;
    private readonly ArchivosSatService _archivos;
    private readonly ConstanciaFiscalService _constancias;
    private readonly PortalSatDeclaraciones _portal;
    private readonly PortalSatDocumentos _documentos;
    private readonly FielPasswordProtector _passwordFiel;
    private readonly CFDIManager.Web.Services.Imss.BuzonImss _buzonImss;

    public DescargaArchivosSatService(
        PostgreSqlRepository repo,
        CiecProtector protector,
        FielPasswordProtector passwordFiel,
        SatMovilCliente satMovil,
        ArchivosSatService archivos,
        ConstanciaFiscalService constancias,
        IWebHostEnvironment ambiente)
    {
        _repo = repo;
        _protector = protector;
        _passwordFiel = passwordFiel;
        _satMovil = satMovil;
        _archivos = archivos;
        _constancias = constancias;
        _portal = new PortalSatDeclaraciones(CarpetaStorage.Ruta("Diagnostico", "SatDeclaraciones"));
        _documentos = new PortalSatDocumentos(CarpetaStorage.Ruta("Diagnostico", "SatDocumentos"));
        _buzonImss = new CFDIManager.Web.Services.Imss.BuzonImss(CarpetaStorage.Ruta("Diagnostico", "BuzonImss"));
    }

    private long? _empresaSesion;

    private string Ciec(long empresaId) =>
        _protector.Descifrar(_repo.ObtenerEmpresaSat(empresaId)?.SatPassword) is { Length: > 0 } ciec
            ? ciec
            : throw new InvalidOperationException("La empresa no tiene CIEC guardada (pestaña Accesos SAT).");

    // ---------- Sin captcha: portal del SAT con la e.firma o, sin e.firma, SAT Móvil con la CIEC ----------

    public Task<OpinionCumplimientoDto> DescargarOpinionAsync(long empresaId, string rfc, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "SAT", "Descargar opinión de cumplimiento del SAT", empresaId,
            () => DescargarOpinionAsyncSinBitacora(empresaId, rfc, ct));

    private async Task<OpinionCumplimientoDto> DescargarOpinionAsyncSinBitacora(long empresaId, string rfc, CancellationToken ct)
    {
        byte[] pdf = await SinCaptchaAsync(empresaId, rfc, PortalSatDocumentos.Opinion, SatMovilCliente.Opinion, ct);
        return _archivos.CargarOpinion(empresaId, rfc, "SAT", pdf, $"{rfc}-opinion-cumplimiento-{DateTime.Today:yyyyMMdd}.pdf");
    }

    /// <summary>Opinión de cumplimiento IMSS (32-D) del Buzón IMSS, que solo acepta e.firma.</summary>
    public Task<OpinionCumplimientoDto> DescargarOpinionImssAsync(long empresaId, string rfc, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "IMSS", "Descargar opinión de cumplimiento del IMSS", empresaId,
            () => DescargarOpinionImssAsyncSinBitacora(empresaId, rfc, ct));

    private async Task<OpinionCumplimientoDto> DescargarOpinionImssAsyncSinBitacora(long empresaId, string rfc, CancellationToken ct)
    {
        using FielSat fiel = AbrirFiel(empresaId, rfc)
            ?? throw new InvalidOperationException("Para entrar al Buzón IMSS se necesita la e.firma de la empresa (pestaña Accesos SAT).");

        EmpresaSatDto sat = _repo.ObtenerAccesoSat(empresaId)!;
        CFDIManager.Web.Services.Imss.OpinionBuzonImss opinion = await _buzonImss.DescargarOpinionAsync(
            fiel.Rfc, CarpetaStorage.Resolver(sat.RutaCer), CarpetaStorage.Resolver(sat.RutaKey), _passwordFiel.Descifrar(sat.PasswordKey) ?? "", ct);

        return _archivos.CargarOpinion(empresaId, rfc, "IMSS", opinion.Pdf, opinion.NombreDocumento);
    }

    public Task<ConstanciaFiscalDto> DescargarConstanciaAsync(long empresaId, string rfc, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "SAT", "Descargar constancia de situación fiscal", empresaId,
            () => DescargarConstanciaAsyncSinBitacora(empresaId, rfc, ct));

    private async Task<ConstanciaFiscalDto> DescargarConstanciaAsyncSinBitacora(long empresaId, string rfc, CancellationToken ct)
    {
        byte[] pdf = await SinCaptchaAsync(empresaId, rfc, PortalSatDocumentos.Constancia, SatMovilCliente.Constancia, ct);
        return _constancias.Cargar(empresaId, rfc, pdf, $"{rfc}-constancia-{DateTime.Today:yyyyMMdd}.pdf");
    }

    private async Task<byte[]> SinCaptchaAsync(long empresaId, string rfc, string documento, string documentoSatMovil, CancellationToken ct)
    {
        using FielSat? fiel = AbrirFiel(empresaId, rfc);

        return fiel is not null
            ? await _documentos.DescargarConFielAsync(documento, fiel, ct)
            : await _satMovil.DescargarAsync(rfc, Ciec(empresaId), documentoSatMovil, ct);
    }

    /// <summary>La e.firma de Accesos SAT, o null si la empresa no la tiene configurada. Lanza si está, pero no sirve.</summary>
    private FielSat? AbrirFiel(long empresaId, string rfc)
    {
        EmpresaSatDto? sat = _repo.ObtenerAccesoSat(empresaId);

        if (string.IsNullOrWhiteSpace(sat?.RutaCer) || string.IsNullOrWhiteSpace(sat.RutaKey) || string.IsNullOrEmpty(sat.PasswordKey))
            return null;

        FielSat fiel = FielSat.Abrir(CarpetaStorage.Resolver(sat.RutaCer), CarpetaStorage.Resolver(sat.RutaKey), _passwordFiel.Descifrar(sat.PasswordKey) ?? "");

        string? problema =
            !fiel.EsFiel ? "El certificado de Accesos SAT es un sello digital (CSD); para entrar al SAT se necesita la e.firma."
            : !string.Equals(fiel.Rfc, rfc.Trim(), StringComparison.OrdinalIgnoreCase) ? $"La e.firma es del RFC {fiel.Rfc}, no de {rfc}."
            : !fiel.EstaVigente ? $"La e.firma venció el {fiel.VigenteHasta:dd/MM/yyyy}; actualízala en Accesos SAT."
            : null;

        if (problema is null)
            return fiel;

        fiel.Dispose();
        throw new InvalidOperationException(problema);
    }

    /// <summary>
    /// Lee Mis comunicados y Mis notificaciones del Buzón Tributario con la e.firma de Accesos SAT y lo guarda.
    /// El buzón de las personas morales solo acepta e.firma. Diagnóstico en Storage\Diagnostico\SatBuzon.
    /// </summary>
    public Task<BuzonTributarioSat> LeerBuzonAsync(long empresaId, string rfc, IProgress<string>? progreso = null, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "Buzón tributario", "Leer buzón del SAT", empresaId,
            () => LeerBuzonAsyncSinBitacora(empresaId, rfc, progreso, ct));

    private async Task<BuzonTributarioSat> LeerBuzonAsyncSinBitacora(long empresaId, string rfc, IProgress<string>? progreso, CancellationToken ct)
    {
        using FielSat fiel = AbrirFiel(empresaId, rfc)
            ?? throw new InvalidOperationException("Para el Buzón Tributario se necesita la e.firma de la empresa en Accesos SAT.");

        // Diagnóstico por RFC: dos consultas no se mezclan.
        using var portal = new PortalSatDocumentos(CarpetaStorage.Ruta("Diagnostico", "SatBuzon", rfc.Trim().ToUpperInvariant()));
        BuzonTributarioSat buzon = await portal.LeerBuzonConFielAsync(fiel, BuzonTributarioSat.Carpeta(empresaId), progreso, ct);
        // Las invitaciones desaparecen de Comunicados una vez leídas: se conservan las de consultas anteriores.
        buzon.ConservarInvitaciones(BuzonTributarioSat.Leer(empresaId));
        buzon.Guardar(empresaId);
        return buzon;
    }

    /// <summary>
    /// Envía al SAT los ZIP de Contabilidad Electrónica con la e.firma de Accesos SAT. Cada ZIP enviado y su acuse de
    /// recepción se guardan en Storage\ContabilidadElectronica\{RFC}\{AAAAMM}. Diagnóstico en Storage\Diagnostico\SatContabilidad.
    /// </summary>
    public Task<List<EnvioContabilidadSat>> EnviarContabilidadAsync(
        long empresaId, string rfc, IReadOnlyList<ArchivoEnvioContabilidad> archivos, bool sellar,
        IProgress<string>? progreso = null, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Salida, "Contabilidad Electrónica", "Enviar al SAT", empresaId,
            () => EnviarContabilidadAsyncSinBitacora(empresaId, rfc, archivos, sellar, progreso, ct),
            detalle: r => string.Join("; ", r.Select(e => $"{e.Nombre}: {(e.Recibido ? $"recibido, folio {e.Folio}" : e.Mensaje)}")),
            datos: string.Join(", ", archivos.Select(a => a.Nombre)),
            error: r => r.Any(e => !e.Recibido) ? $"{r.Count(e => !e.Recibido)} de {r.Count} sin recibir" : null);

    private async Task<List<EnvioContabilidadSat>> EnviarContabilidadAsyncSinBitacora(long empresaId, string rfc, IReadOnlyList<ArchivoEnvioContabilidad> archivos, bool sellar, IProgress<string>? progreso, CancellationToken ct)
    {
        using FielSat fiel = AbrirFiel(empresaId, rfc)
            ?? throw new InvalidOperationException("Para enviar la Contabilidad Electrónica se necesita la e.firma de la empresa en Accesos SAT.");

        string clave = rfc.Trim().ToUpperInvariant();
        using var portal = new PortalSatDocumentos(CarpetaStorage.Ruta("Diagnostico", "SatContabilidad", clave));
        List<EnvioContabilidadSat> resultados = await portal.EnviarContabilidadAsync(fiel, archivos, sellar, progreso, ct);

        foreach (EnvioContabilidadSat r in resultados.Where(r => r.Recibido))
        {
            ArchivoEnvioContabilidad archivo = archivos.First(a => a.Nombre == r.Nombre);
            string sinExtension = Path.GetFileNameWithoutExtension(r.Nombre);
            string carpeta = CarpetaStorage.Ruta("ContabilidadElectronica", clave, sinExtension[^8..^2]);
            Directory.CreateDirectory(carpeta);

            File.WriteAllBytes(Path.Combine(carpeta, $"{sinExtension}-{r.Folio}.zip"), archivo.Zip);

            if (r.Acuse is not null)
                File.WriteAllBytes(Path.Combine(carpeta, $"{sinExtension}-{r.Folio}-acuse.pdf"), r.Acuse);
        }

        return resultados;
    }

    /// <summary>Lo que el SAT tiene de Contabilidad Electrónica de la empresa en esos meses (consulta de acuses, con la e.firma).</summary>
    public Task<List<AcuseContabilidadSat>> ConsultarContabilidadAsync(
        long empresaId, string rfc, IReadOnlyList<(int Anio, int Mes)> periodos, IReadOnlyList<string>? folios = null,
        IProgress<string>? progreso = null, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "Contabilidad Electrónica", "Consultar acuses en el SAT", empresaId,
            () => ConsultarContabilidadAsyncSinBitacora(empresaId, rfc, periodos, folios, progreso, ct),
            detalle: r => $"{r.Count} acuses",
            datos: string.Join(", ", periodos.Select(p => $"{p.Anio}-{p.Mes:00}")));

    private async Task<List<AcuseContabilidadSat>> ConsultarContabilidadAsyncSinBitacora(long empresaId, string rfc, IReadOnlyList<(int Anio, int Mes)> periodos, IReadOnlyList<string>? folios, IProgress<string>? progreso, CancellationToken ct)
    {
        using FielSat fiel = AbrirFiel(empresaId, rfc)
            ?? throw new InvalidOperationException("Para consultar la Contabilidad Electrónica en el SAT se necesita la e.firma de la empresa en Accesos SAT.");

        using var portal = new PortalSatDocumentos(CarpetaStorage.Ruta("Diagnostico", "SatContabilidad", rfc.Trim().ToUpperInvariant()));
        return await portal.ConsultarContabilidadAsync(fiel, periodos, folios, progreso, ct);
    }

    /// <summary>Un solo folio de Contabilidad Electrónica en la consulta de acuses del SAT.</summary>
    public Task<List<AcuseContabilidadSat>> BuscarFolioContabilidadAsync(long empresaId, string rfc, string folio, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "Contabilidad Electrónica", "Consultar acuses en el SAT", empresaId,
            () => BuscarFolioContabilidadAsyncSinBitacora(empresaId, rfc, folio, ct),
            datos: $"Folio {folio}");

    private async Task<List<AcuseContabilidadSat>> BuscarFolioContabilidadAsyncSinBitacora(long empresaId, string rfc, string folio, CancellationToken ct)
    {
        using FielSat fiel = AbrirFiel(empresaId, rfc)
            ?? throw new InvalidOperationException("Para consultar la Contabilidad Electrónica en el SAT se necesita la e.firma de la empresa en Accesos SAT.");

        using var portal = new PortalSatDocumentos(CarpetaStorage.Ruta("Diagnostico", "SatContabilidad", rfc.Trim().ToUpperInvariant()));
        return await portal.BuscarFolioContabilidadAsync(fiel, folio, ct);
    }

    /// <summary>Acuse de recepción, de aceptación/rechazo o sello digital de un folio de Contabilidad Electrónica.</summary>
    public Task<ArchivoAcuseDescargado?> ArchivoAcuseContabilidadAsync(long empresaId, string rfc, string folio, ArchivoAcuseSat tipo,
        CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "Contabilidad Electrónica", "Descargar acuse del SAT", empresaId,
            () => ArchivoAcuseContabilidadAsyncSinBitacora(empresaId, rfc, folio, tipo, ct),
            datos: $"Folio {folio}, {tipo}");

    private async Task<ArchivoAcuseDescargado?> ArchivoAcuseContabilidadAsyncSinBitacora(long empresaId, string rfc, string folio, ArchivoAcuseSat tipo, CancellationToken ct)
    {
        using FielSat fiel = AbrirFiel(empresaId, rfc)
            ?? throw new InvalidOperationException("Para bajar el acuse se necesita la e.firma de la empresa en Accesos SAT.");

        using var portal = new PortalSatDocumentos(CarpetaStorage.Ruta("Diagnostico", "SatContabilidad", rfc.Trim().ToUpperInvariant()));
        return await portal.ArchivoAcuseContabilidadAsync(fiel, folio, tipo, ct);
    }
    // ---------- Portal del SAT con CIEC y captcha (sin e.firma o si la e.firma no entra) ----------

    /// <summary>Captcha para bajar la constancia u opinión (<see cref="PortalSatDocumentos.Constancia"/> u <see cref="PortalSatDocumentos.Opinion"/>).</summary>
    public Task<string> ObtenerCaptchaDocumentoAsync(string documento, CancellationToken ct = default) =>
        _documentos.ObtenerCaptchaAsync(documento, ct);

    public Task<OpinionCumplimientoDto> DescargarOpinionConCaptchaAsync(long empresaId, string rfc, string captcha, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "SAT", "Descargar opinión de cumplimiento del SAT", empresaId,
            () => DescargarOpinionConCaptchaAsyncSinBitacora(empresaId, rfc, captcha, ct),
            datos: "CIEC con captcha");

    private async Task<OpinionCumplimientoDto> DescargarOpinionConCaptchaAsyncSinBitacora(long empresaId, string rfc, string captcha, CancellationToken ct)
    {
        byte[] pdf = await _documentos.DescargarAsync(rfc, Ciec(empresaId), captcha, ct);
        return _archivos.CargarOpinion(empresaId, rfc, "SAT", pdf, $"{rfc}-opinion-cumplimiento-{DateTime.Today:yyyyMMdd}.pdf");
    }

    public Task<ConstanciaFiscalDto> DescargarConstanciaConCaptchaAsync(long empresaId, string rfc, string captcha, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "SAT", "Descargar constancia de situación fiscal", empresaId,
            () => DescargarConstanciaConCaptchaAsyncSinBitacora(empresaId, rfc, captcha, ct),
            datos: "CIEC con captcha");

    private async Task<ConstanciaFiscalDto> DescargarConstanciaConCaptchaAsyncSinBitacora(long empresaId, string rfc, string captcha, CancellationToken ct)
    {
        byte[] pdf = await _documentos.DescargarAsync(rfc, Ciec(empresaId), captcha, ct);
        return _constancias.Cargar(empresaId, rfc, pdf, $"{rfc}-constancia-{DateTime.Today:yyyyMMdd}.pdf");
    }

    /// <summary>Lee el visor de nómina del patrón del SAT del ejercicio (acumulado, detalle anual y mes por mes con el ISR enterado) y lo guarda.</summary>
    public Task<VisorNominaSat> LeerVisorNominaAsync(long empresaId, string rfc, string captcha, int ejercicio, IReadOnlyList<string>? rfcsTrabajadores = null, IProgress<string>? progreso = null, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "Visor de nómina", "Leer visor de nómina del SAT", empresaId,
            () => LeerVisorNominaAsyncSinBitacora(empresaId, rfc, captcha, ejercicio, rfcsTrabajadores, progreso, ct),
            datos: $"Ejercicio {ejercicio}");

    private async Task<VisorNominaSat> LeerVisorNominaAsyncSinBitacora(long empresaId, string rfc, string captcha, int ejercicio, IReadOnlyList<string>? rfcsTrabajadores, IProgress<string>? progreso, CancellationToken ct)
    {
        VisorNominaSat visor = await _documentos.LeerVisorNominaAsync(rfc, Ciec(empresaId), captcha, ejercicio, rfcsTrabajadores, progreso, ct);
        visor.Guardar(empresaId);
        return visor;
    }

    // ---------- Portal de declaraciones ----------

    /// <summary>MENSUAL o ANUAL si la empresa tiene sesión abierta en ese portal.</summary>
    public bool SesionActiva(long empresaId, string portal) =>
        _empresaSesion == empresaId && _portal.PortalSesion == portal;

    public Task<string> ObtenerCaptchaAsync(string portal, CancellationToken ct = default)
    {
        _empresaSesion = null;
        return _portal.ObtenerCaptchaAsync(portal, ct);
    }

    public async Task IniciarSesionAsync(long empresaId, string rfc, string captcha, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(captcha))
            throw new InvalidOperationException("Escribe el texto del captcha.");

        await _portal.IniciarSesionAsync(rfc, Ciec(empresaId), captcha, ct);
        _empresaSesion = empresaId;
    }

    /// <summary>Baja los acuses del ejercicio que todavía no estén guardados.</summary>
    public Task<ResultadoDescargaDeclaraciones> DescargarDeclaracionesAsync(
        long empresaId, string rfc, int ejercicio, IProgress<string>? progreso, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "Declaraciones", "Descargar acuses del SAT", empresaId,
            () => DescargarDeclaracionesAsyncSinBitacora(empresaId, rfc, ejercicio, progreso, ct),
            detalle: r => r.Resumen,
            datos: $"Ejercicio {ejercicio}",
            error: r => r.Errores.Count > 0 ? string.Join("; ", r.Errores) : null);

    private async Task<ResultadoDescargaDeclaraciones> DescargarDeclaracionesAsyncSinBitacora(long empresaId, string rfc, int ejercicio, IProgress<string>? progreso, CancellationToken ct)
    {
        if (_empresaSesion != empresaId)
            throw new SesionSatExpiradaException();

        var resultado = new ResultadoDescargaDeclaraciones();

        progreso?.Report($"Consultando declaraciones {ejercicio} en el SAT…");
        List<DeclaracionPortalSat> lista = await _portal.ConsultarAsync(ejercicio, ct);

        // Una misma declaración puede venir repetida (reimpresión y pagada).
        lista = lista.GroupBy(d => d.NumeroOperacion).Select(g => g.First()).ToList();
        resultado.Encontradas = lista.Count;

        int n = 0;

        foreach (DeclaracionPortalSat d in lista)
        {
            ct.ThrowIfCancellationRequested();
            n++;

            if (_archivos.TieneOperacion(empresaId, d.NumeroOperacion))
            {
                resultado.YaGuardadas++;
                continue;
            }

            progreso?.Report($"Bajando acuse {n} de {lista.Count} (operación {d.NumeroOperacion})…");

            try
            {
                byte[]? pdf = await _portal.DescargarAcuseAsync(d, ct);

                if (pdf is null)
                {
                    resultado.SinPdf++;
                    continue;
                }

                _archivos.GuardarDescargada(empresaId, rfc, d.Tipo, d.Ejercicio, d.Periodo, pdf, d.NumeroOperacion, d.TipoDeclaracion, d.FechaPresentacion);
                resultado.Nuevas++;
            }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException)
            {
                resultado.Errores.Add($"Operación {d.NumeroOperacion}: {ex.Message}");
            }
        }

        return resultado;
    }

    public void Dispose()
    {
        _portal.Dispose();
        _documentos.Dispose();
    }
}
