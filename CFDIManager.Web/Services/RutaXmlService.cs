using CFDIParser.Models;

namespace CFDIManager.Web.Services;

/// <summary>
/// Ruta XML general (AppSettings:CarpetaXml). Cada empresa guarda e indexa sus XML en
/// &lt;ruta general&gt;\RFC; ya no se define una ruta por empresa.
/// </summary>
public class RutaXmlService
{
    private readonly IConfiguration _configuracion;
    private readonly IWebHostEnvironment _ambiente;

    public RutaXmlService(
        IConfiguration configuracion,
        IWebHostEnvironment ambiente)
    {
        _configuracion = configuracion;
        _ambiente = ambiente;
    }

    /// <summary>Carpeta raíz; "Storage\XML" (el valor de omisión) queda dentro de la carpeta de datos (CarpetaStorage).</summary>
    public string CarpetaGeneral =>
        CarpetaStorage.Resolver(
            _configuracion["AppSettings:CarpetaXml"] is { Length: > 0 } ruta
                ? ruta
                : Path.Combine("Storage", "XML"));

    public string CarpetaEmpresa(
        string rfc) =>
        Path.Combine(CarpetaGeneral, CarpetaRfc(rfc));

    /// <summary>
    /// XML de Retenciones e Información de Pagos: Storage\Retenciones\RFC. Va fuera de la carpeta de CFDI porque esa
    /// se sincroniza con la tabla cfdi.
    /// </summary>
    public string CarpetaRetenciones(string rfc) =>
        CarpetaStorage.Ruta("Retenciones", CarpetaRfc(rfc));

    /// <summary>RFC\Emitidas|Recibidas\AAAA\MM\UUID.xml, por fecha de expedición.</summary>
    public string ArchivoRetencion(string rfcEmpresa, RetencionDto r) =>
        Path.GetFullPath(Path.Combine(
            CarpetaRetenciones(rfcEmpresa),
            r.Clasificacion == "EMITIDO" ? "Emitidas" : "Recibidas",
            r.FechaExpedicion.ToString("yyyy"),
            r.FechaExpedicion.ToString("MM"),
            $"{r.Uuid}.xml"));

    private static string CarpetaRfc(
        string rfc)
    {
        string limpio = (rfc ?? "").Trim().ToUpperInvariant();

        foreach (char caracter in Path.GetInvalidFileNameChars())
        {
            limpio = limpio.Replace(caracter, '_');
        }

        return limpio;
    }

    public string CarpetaEmpresa(
        EmpresaDto empresa) =>
        CarpetaEmpresa(empresa.Rfc);

    /// <summary>Copias con adenda de SINUBE: Emitidos\Adendas\AAAA\MM\UUID.xml (aparte de la copia del SAT).</summary>
    public const string CarpetaAdendas = "Adendas";

    public string CarpetaAdendasPeriodo(EmpresaDto empresa, int anio, int mes) =>
        Path.Combine(CarpetaEmpresa(empresa), "Emitidos", CarpetaAdendas, anio.ToString(), mes.ToString("00"));

    /// <summary>
    /// Carpetas dentro de la de la empresa que no son parte de la bóveda (no se importan ni se registran al sincronizar):
    /// NoIdentificados y las copias con adenda, que repiten el UUID de la copia del SAT.
    /// </summary>
    public static bool FueraDeBoveda(string ruta)
    {
        char s = Path.DirectorySeparatorChar;
        return ruta.Contains($"{s}NoIdentificados{s}", StringComparison.OrdinalIgnoreCase) ||
               ruta.Contains($"{s}Emitidos{s}{CarpetaAdendas}{s}", StringComparison.OrdinalIgnoreCase);
    }
}
