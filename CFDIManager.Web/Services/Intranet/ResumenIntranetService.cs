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
/// Tributario y vencimientos de e.firma y CSD de las empresas que el usuario tiene asignadas.
/// La intranet inicia sesión con la cuenta de Microsoft 365 y pide el resumen por correo; aquí se busca al usuario
/// activo con ese correo y se aplican las mismas reglas que en la app (el Administrador ve todas las empresas).
/// Solo responde a peticiones desde este equipo y con la clave Intranet:ClaveResumen de la configuración.
/// </summary>
public sealed class ResumenIntranetService(PostgreSqlRepository repo, ArchivosSatService archivos, IConfiguration configuracion)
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

        List<EmpresaDto> empresas = usuario.Rol == Roles.Administrador
            ? repo.ObtenerEmpresasActivas()
            : repo.ObtenerEmpresasActivasDeUsuario(usuario.UsuarioId);

        Dictionary<long, (DateTime? Efirma, DateTime? Csd)> vencimientos =
            repo.ObtenerVencimientosCertificados(empresas.Select(e => e.EmpresaId).ToList());

        DateTime hoy = DateTime.Today;
        var filas = new List<EmpresaResumenIntranet>(empresas.Count);

        foreach (EmpresaDto e in empresas)
        {
            BuzonTributarioSat? buzon = BuzonTributarioSat.Leer(e.EmpresaId);
            vencimientos.TryGetValue(e.EmpresaId, out var v);

            filas.Add(new EmpresaResumenIntranet
            {
                EmpresaId = e.EmpresaId,
                Rfc = e.Rfc,
                Nombre = string.IsNullOrWhiteSpace(e.NombreCorto) ? e.RazonSocial : e.NombreCorto,
                OpinionSat = Opinion(archivos.ObtenerOpinion(e.EmpresaId, "SAT")),
                OpinionImss = Opinion(archivos.ObtenerOpinion(e.EmpresaId, "IMSS")),
                Buzon = buzon is null ? null : new BuzonResumenIntranet
                {
                    Consultado = buzon.Leido,
                    Notificaciones = buzon.Notificaciones.Count,
                    NotificacionesUltimos30Dias = buzon.Notificaciones.Count(n => n.FechaValor >= hoy.AddDays(-30)),
                    InvitacionesVigentes = buzon.Invitaciones.Count(buzon.SigueEnBuzon),
                    VigilanciaProfunda = buzon.Notificaciones.Count(n =>
                        n.Acto.Contains("vigilancia profunda", StringComparison.OrdinalIgnoreCase)),
                },
                EfirmaVence = v.Efirma ?? e.FechaVencimientoFiel,
                CsdVence = v.Csd,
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

    private static OpinionResumenIntranet? Opinion(OpinionCumplimientoDto? o) =>
        o is null ? null : new OpinionResumenIntranet { Sentido = o.Sentido, Emitida = o.FechaEmision };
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
}

public sealed class OpinionResumenIntranet
{
    /// <summary>POSITIVO, NEGATIVO, SIN OBLIGACIONES o PENDIENTE, como la guarda Empresas → Archivos SAT.</summary>
    public string Sentido { get; set; } = "";
    public DateTime? Emitida { get; set; }
}

public sealed class BuzonResumenIntranet
{
    public DateTime Consultado { get; set; }
    public int Notificaciones { get; set; }
    public int NotificacionesUltimos30Dias { get; set; }
    public int InvitacionesVigentes { get; set; }
    public int VigilanciaProfunda { get; set; }
}
