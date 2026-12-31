using System.IO.Compression;
using CFDIManager.Web.Services.AdministracionXml;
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
    /// <param name="pdf">Si se indica, en vez de los XML van sus PDF (recibe la ruta del XML).</param>
    public (string Zip, int Faltantes) Zip(string rfcEmpresa, IEnumerable<RetencionDto> retenciones, Func<string, byte[]>? pdf = null)
    {
        string zip = CarpetaStorage.Ruta("Temporal", $"retenciones-{Guid.NewGuid():N}.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(zip)!);
        int faltantes = 0;
        var nombres = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using ZipArchive archivo = ZipFile.Open(zip, ZipArchiveMode.Create);

        foreach (RetencionDto r in retenciones)
        {
            try
            {
                string xml = Ruta(rfcEmpresa, r);

                if (pdf is null)
                {
                    archivo.CreateEntryFromFile(xml, $"{r.Uuid}.xml");
                    continue;
                }

                byte[] contenido = pdf(xml);
                string nombre = RepresentacionRetencionService.NombreArchivo(r);

                // Mismo emisor, folio y receptor en dos ejercicios: el segundo lleva su UUID.
                if (!nombres.Add(nombre))
                    nombre = $"{Path.GetFileNameWithoutExtension(nombre)}-{r.Uuid}.pdf";

                using Stream entrada = archivo.CreateEntry(nombre, CompressionLevel.Fastest).Open();
                entrada.Write(contenido);
            }
            catch (FileNotFoundException)
            {
                faltantes++;
            }
        }

        return (zip, faltantes);
    }
}
