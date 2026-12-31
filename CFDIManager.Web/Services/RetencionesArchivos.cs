using System.IO.Compression;
using CFDIParser.Models;

namespace CFDIManager.Web.Services;

/// <summary>Lee y empaqueta los XML de Retenciones e Información de Pagos guardados en Storage\Retenciones.</summary>
public sealed class RetencionesArchivos(RutaXmlService rutas)
{
    /// <summary>La ruta guardada o, si la carpeta de datos cambió de lugar, la que le toca hoy.</summary>
    public string Ruta(string rfcEmpresa, RetencionDto r)
    {
        if (File.Exists(r.RutaXml))
            return r.RutaXml;

        string actual = rutas.ArchivoRetencion(rfcEmpresa, r);
        return File.Exists(actual) ? actual : throw new FileNotFoundException($"No se encontró el XML de la retención {r.Uuid}.");
    }

    /// <summary>ZIP en Storage\Temporal (se borra al descargarlo). Regresa su ruta y cuántos XML faltaron.</summary>
    public (string Zip, int Faltantes) Zip(string rfcEmpresa, IEnumerable<RetencionDto> retenciones)
    {
        string zip = CarpetaStorage.Ruta("Temporal", $"retenciones-{Guid.NewGuid():N}.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        int faltantes = 0;

        using ZipArchive archivo = ZipFile.Open(zip, ZipArchiveMode.Create);

        foreach (RetencionDto r in retenciones)
        {
            try
            {
                archivo.CreateEntryFromFile(Ruta(rfcEmpresa, r), $"{r.Uuid}.xml");
            }
            catch (FileNotFoundException)
            {
                faltantes++;
            }
        }

        return (zip, faltantes);
    }
}
