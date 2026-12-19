using System.Security.Cryptography;
using System.Text;
using CFDIManager.Web.Services.Cif;
using CFDIManager.Web.Services.Sat;
using CFDIManager.Web.Services.Seguridad;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Intranet;

/// <summary>
/// Resumen para la CGA Intranet (https://intranet.cga.bar, en este mismo servidor): opiniones de cumplimiento, Buzón
/// Tributario, vencimientos de e.firma y CSD y acuses de declaraciones (mensuales, anual y DIOT) de las empresas que el usuario tiene asignadas.
/// La intranet inicia sesión con la cuenta de Microsoft 365 y pide el resumen por correo; aquí se busca al usuario
/// activo con ese correo y se aplican las mismas reglas que en la app (el Administrador ve todas las empresas).
/// Solo responde a peticiones desde este equipo y con la clave Intranet:ClaveResumen de la configuración.
/// </summary>
public sealed class ResumenIntranetService(
    PostgreSqlRepository repo, ArchivosSatService archivos, CertificadosEmpresa certificados, IConfiguration configuracion)
{
    public const string EncabezadoClave = "X-Intranet-Clave";

    /// <summary>Días antes del vencimiento de un certificado en que se avisa.</summary>
    public const int DiasAvisoCertificado = 60;

    public bool Autorizado(HttpContext http)
    {
        if (http.Connection.RemoteIpAddress is not { } ip || !System.Net.IPAddress.IsLoopback(ip))
            return false;

        string esperada = configuracion["Intranet:ClaveResumen"] ?? "";
        string recibida = http.Request.Headers[EncabezadoClave].ToString();

        return esperada.Length >= 32 &&
               CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(esperada), Encoding.UTF8.GetBytes(recibida));
    }

    public ResumenIntranet? Obtener(string correo)
    {
        if (string.IsNullOrWhiteSpace(correo) || repo.ObtenerUsuarioActivoPorCorreo(correo) is not { } usuario)
            return null;

        List<EmpresaDto> empresas = EmpresasDe(usuario);

        Dictionary<long, CertificadosIntranet> certificadosEmpresas =
            repo.ObtenerCertificadosIntranet(empresas.Select(e => e.EmpresaId).ToList());

        DateTime hoy = DateTime.Today;
        var filas = new List<EmpresaResumenIntranet>(empresas.Count);

        foreach (EmpresaDto e in empresas)
        {
            BuzonTributarioSat? buzon = BuzonTributarioSat.Leer(e.EmpresaId);
            certificadosEmpresas.TryGetValue(e.EmpresaId, out CertificadosIntranet? c);

            filas.Add(new EmpresaResumenIntranet
            {
                EmpresaId = e.EmpresaId,
                Rfc = e.Rfc,
                Nombre = string.IsNullOrWhiteSpace(e.NombreCorto) ? e.RazonSocial : e.NombreCorto,
                OpinionSat = Opinion(archivos.ObtenerOpinion(e.EmpresaId, "SAT"), archivos.RutaOpinion(e.EmpresaId, "SAT")),
                OpinionImss = Opinion(archivos.ObtenerOpinion(e.EmpresaId, "IMSS"), archivos.RutaOpinion(e.EmpresaId, "IMSS")),
                Buzon = buzon is null ? null : new BuzonResumenIntranet
                {
                    Consultado = buzon.Leido,
                    Notificaciones = buzon.Notificaciones.Count,
                    NotificacionesUltimos30Dias = buzon.Notificaciones.Count(n => n.FechaValor >= hoy.AddDays(-30)),
                    InvitacionesVigentes = buzon.Invitaciones.Count(buzon.SigueEnBuzon),
                    VigilanciaProfunda = buzon.Notificaciones.Count(n =>
                        n.Acto.Contains("vigilancia profunda", StringComparison.OrdinalIgnoreCase)),
                    Pdf = PdfBuzon(e.EmpresaId, buzon),
                },
                EfirmaVence = c?.EfirmaVence ?? e.FechaVencimientoFiel,
                CsdVence = c?.CsdVence,
                EfirmaArchivos = ArchivosCertificado(e.Rfc, c, csd: false) is not null,
                CsdArchivos = ArchivosCertificado(e.Rfc, c, csd: true) is not null,
                Declaraciones = Acuses(e.EmpresaId),
            });
        }

        return new ResumenIntranet
        {
            Usuario = usuario.NombreParaMostrar,
            Rol = usuario.Rol,
            Generado = DateTime.Now,
            DiasAvisoCertificado = DiasAvisoCertificado,
            Empresas = filas.OrderBy(f => f.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList(),
        };
    }

    /// <summary>Acuses guardados en Empresas → Declaraciones, del más reciente al más antiguo.</summary>
    private List<AcuseResumenIntranet> Acuses(long empresaId) => archivos.ObtenerDeclaraciones(empresaId)
        .OrderByDescending(d => d.Ejercicio).ThenByDescending(d => d.Periodo).ThenByDescending(d => d.FechaPresentacion ?? d.Cargada)
        .Select(d => new AcuseResumenIntranet
        {
            Id = d.Id,
            Tipo = d.Tipo,
            Ejercicio = d.Ejercicio,
            Periodo = d.Periodo,
            TipoDeclaracion = d.TipoDeclaracion,
            Presentada = d.FechaPresentacion,
            ImporteAPagar = d.ImporteAPagar,
            TienePdf = archivos.RutaDeclaracion(empresaId, d.Id) is not null,
        })
        .ToList();

    private List<EmpresaDto> EmpresasDe(UsuarioDto usuario) => usuario.Rol == Roles.Administrador
        ? repo.ObtenerEmpresasActivas()
        : repo.ObtenerEmpresasActivasDeUsuario(usuario.UsuarioId);

    private static OpinionResumenIntranet? Opinion(OpinionCumplimientoDto? o, string? pdf) =>
        o is null ? null : new OpinionResumenIntranet { Sentido = o.Sentido, Emitida = o.FechaEmision, TienePdf = pdf is not null };

    /// <summary>
    /// El PDF del Buzón que explica su estado en la intranet ("carpeta/archivo.pdf"): la notificación de vigilancia
    /// profunda, si no la invitación vigente y si no la notificación más reciente. null si no hay PDF guardado.
    /// </summary>
    private static string? PdfBuzon(long empresaId, BuzonTributarioSat buzon)
    {
        IEnumerable<string?> candidatos =
            buzon.Notificaciones.Where(n => n.Acto.Contains("vigilancia profunda", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(n => n.FechaValor).SelectMany(n => n.Documentos.Select(d => (string?)d.Archivo))
            .Concat(buzon.Invitaciones.Where(buzon.SigueEnBuzon).OrderByDescending(i => i.Fecha).Select(i => i.Archivo))
            .Concat(buzon.Notificaciones.OrderByDescending(n => n.FechaValor).SelectMany(n => n.Documentos.Select(d => (string?)d.Archivo)));

        return candidatos.FirstOrDefault(a => a is not null && RutaBuzon(empresaId, a) is not null);
    }

    private static string? RutaBuzon(long empresaId, string archivo) =>
        archivo.Split('/') is [var carpeta, var nombre] ? BuzonTributarioSat.RutaPdf(empresaId, carpeta, nombre) : null;

    /// <summary>.cer y .key guardados (la ruta por RFC si ahí están; si no, la guardada en empresas_sat), o null.</summary>
    private (string Cer, string Key)? ArchivosCertificado(string rfc, CertificadosIntranet? c, bool csd)
    {
        string? cer = Vigente(csd ? CertificadosEmpresa.RutaCsdCer(rfc) : CertificadosEmpresa.RutaCer(rfc), csd ? c?.CsdRutaCer : c?.RutaCer);
        string? key = Vigente(csd ? CertificadosEmpresa.RutaCsdKey(rfc) : CertificadosEmpresa.RutaKey(rfc), csd ? c?.CsdRutaKey : c?.RutaKey);
        return cer is not null && key is not null ? (cer, key) : null;

        string? Vigente(string porRfc, string? guardada) =>
            certificados.Existe(porRfc) ? porRfc : certificados.Existe(guardada) ? guardada : null;
    }

    /// <summary>
    /// Archivo de una empresa para la intranet: "opinion-sat", "opinion-imss", "buzon" (con archivo = carpeta/archivo.pdf),
    /// "declaracion" (con archivo = Id del acuse en declaraciones.json),
    /// o "efirma" / "csd": ZIP con el .cer y el .key, sin la contraseña (como Descargar e.firma y Descargar CSD en la app).
    /// Solo de empresas que el usuario con ese correo tiene asignadas; queda en la bitácora a su nombre.
    /// </summary>
    public (byte[] Contenido, string Nombre, string Tipo)? ObtenerArchivo(string correo, long empresaId, string clave, string? archivo)
    {
        if (string.IsNullOrWhiteSpace(correo) || repo.ObtenerUsuarioActivoPorCorreo(correo) is not { } usuario)
            return null;

        EmpresaDto? empresa = EmpresasDe(usuario).FirstOrDefault(e => e.EmpresaId == empresaId);
        if (empresa is null)
            return null;

        string rfc = empresa.Rfc.Trim().ToUpperInvariant();
        (byte[] Contenido, string Nombre, string Tipo)? resultado;

        if (clave is "efirma" or "csd")
        {
            bool csd = clave == "csd";
            CertificadosIntranet? c = repo.ObtenerCertificadosIntranet([empresaId]).GetValueOrDefault(empresaId);
            if (ArchivosCertificado(rfc, c, csd) is not { } rutas ||
                certificados.Leer(rutas.Cer) is not byte[] cer || certificados.Leer(rutas.Key) is not byte[] key)
            {
                return null;
            }

            string sufijo = csd ? "_CSD" : "";
            using var ms = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach ((string nombreArchivo, byte[] datos) in new[] { ($"{rfc}{sufijo}.cer", cer), ($"{rfc}{sufijo}.key", key) })
                {
                    using Stream entrada = zip.CreateEntry(nombreArchivo).Open();
                    entrada.Write(datos);
                }
            }

            resultado = (ms.ToArray(), csd ? $"CSD_{rfc}.zip" : $"{rfc} e.firma.zip", "application/zip");
        }
        else
        {
            string? ruta = clave switch
            {
                "opinion-sat" => archivos.RutaOpinion(empresaId, "SAT"),
                "opinion-imss" => archivos.RutaOpinion(empresaId, "IMSS"),
                "buzon" when archivo is not null => RutaBuzon(empresaId, archivo),
                "declaracion" when archivo is not null => archivos.RutaDeclaracion(empresaId, archivo),
                _ => null
            };
            if (ruta is null)
                return null;

            string nombre = clave switch
            {
                "opinion-sat" => $"Opinion SAT {rfc}.pdf",
                "opinion-imss" => $"Opinion IMSS {rfc}.pdf",
                "declaracion" => NombreAcuse(rfc, archivos.ObtenerDeclaraciones(empresaId).First(d => d.Id == archivo)),
                _ => $"Buzon {rfc} {Path.GetFileName(ruta)}"
            };
            resultado = (File.ReadAllBytes(ruta), nombre, "application/pdf");
        }

        Bitacora.Registrar(TipoMovimiento.Salida, "Intranet", clave is "efirma" or "csd" ? "Descargar certificado" : "Descargar PDF",
            resultado.Value.Nombre, empresaId, usuario: (usuario.UsuarioId, usuario.NombreParaMostrar));
        return resultado;
    }

    /// <summary>"Acuse DIOT 2026-03 RFC.pdf", "Acuse anual 2025 RFC.pdf"; con " complementaria" si lo es.</summary>
    private static string NombreAcuse(string rfc, DeclaracionSatDto d)
    {
        string periodo = d.Tipo == "ANUAL" ? $"{d.Ejercicio}" : $"{d.Ejercicio}-{d.Periodo:00}";
        string tipo = d.Tipo switch { "ANUAL" => "anual", "DIOT" => "DIOT", _ => "mensual" };
        string compl = d.TipoDeclaracion.StartsWith("COMPL", StringComparison.OrdinalIgnoreCase) ? " complementaria" : "";
        return $"Acuse {tipo} {periodo}{compl} {rfc}.pdf";
    }
}

public sealed class ResumenIntranet
{
    public string Usuario { get; set; } = "";
    public string Rol { get; set; } = "";
    public DateTime Generado { get; set; }
    public int DiasAvisoCertificado { get; set; }
    public List<EmpresaResumenIntranet> Empresas { get; set; } = [];
}

public sealed class EmpresaResumenIntranet
{
    public long EmpresaId { get; set; }
    public string Rfc { get; set; } = "";
    public string Nombre { get; set; } = "";
    public OpinionResumenIntranet? OpinionSat { get; set; }
    public OpinionResumenIntranet? OpinionImss { get; set; }
    public BuzonResumenIntranet? Buzon { get; set; }
    public DateTime? EfirmaVence { get; set; }
    public DateTime? CsdVence { get; set; }
    /// <summary>Hay .cer y .key de la e.firma guardados para descargar desde la intranet.</summary>
    public bool EfirmaArchivos { get; set; }
    /// <summary>Hay .cer y .key del CSD guardados para descargar desde la intranet.</summary>
    public bool CsdArchivos { get; set; }
    /// <summary>Acuses guardados en Empresas → Declaraciones.</summary>
    public List<AcuseResumenIntranet> Declaraciones { get; set; } = [];
}

public sealed class AcuseResumenIntranet
{
    /// <summary>Id en declaraciones.json; se pide con clave "declaracion".</summary>
    public string Id { get; set; } = "";
    /// <summary>MENSUAL, ANUAL o DIOT.</summary>
    public string Tipo { get; set; } = "";
    public int Ejercicio { get; set; }
    /// <summary>1-12; 0 en la anual.</summary>
    public int Periodo { get; set; }
    /// <summary>Normal o Complementaria, si el acuse lo dice.</summary>
    public string TipoDeclaracion { get; set; } = "";
    public DateTime? Presentada { get; set; }
    public decimal? ImporteAPagar { get; set; }
    public bool TienePdf { get; set; }
}

public sealed class OpinionResumenIntranet
{
    /// <summary>POSITIVO, NEGATIVO, SIN OBLIGACIONES o PENDIENTE, como la guarda Empresas → Archivos SAT.</summary>
    public string Sentido { get; set; } = "";
    public DateTime? Emitida { get; set; }
    public bool TienePdf { get; set; }
}

public sealed class BuzonResumenIntranet
{
    public DateTime Consultado { get; set; }
    public int Notificaciones { get; set; }
    public int NotificacionesUltimos30Dias { get; set; }
    public int InvitacionesVigentes { get; set; }
    public int VigilanciaProfunda { get; set; }
    /// <summary>PDF a descargar desde la intranet (carpeta/archivo.pdf), o null.</summary>
    public string? Pdf { get; set; }
}
