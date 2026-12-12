using System.Text.Json;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>
/// Archivos generados que esperan su envío al SAT, por RFC, en Storage\ContabilidadElectronica\{RFC}\Envio: el XML
/// ({NombreBase}.xml) y sus datos ({NombreBase}.json). Quedan hasta que se descartan; uno enviado guarda su folio.
/// </summary>
public sealed class BandejaEnvioContabilidad
{
    private static readonly JsonSerializerOptions Opciones = new() { WriteIndented = true };
    private readonly Lock candado = new();

    public List<ArchivoEnBandeja> Listar(string rfc)
    {
        string carpeta = Carpeta(rfc);
        var lista = new List<ArchivoEnBandeja>();

        if (!Directory.Exists(carpeta))
            return lista;

        lock (candado)
        {
            foreach (string json in Directory.EnumerateFiles(carpeta, "*.json"))
            {
                string nombre = Path.GetFileNameWithoutExtension(json);
                string xml = Path.Combine(carpeta, nombre + ".xml");

                if (!File.Exists(xml) || Leer(json) is not { } d)
                    continue;

                var archivo = new ArchivoContabilidad(d.Tipo, nombre, File.ReadAllBytes(xml))
                {
                    Generado = d.Generado,
                    Registros = d.Registros,
                    Motivo = d.Motivo,
                    Comprobantes = d.Comprobantes,
                    TotalDebe = d.TotalDebe,
                    TotalHaber = d.TotalHaber
                };
                archivo.ErroresEsquema.AddRange(d.ErroresEsquema);

                lista.Add(new ArchivoEnBandeja(archivo, d.Marcado, d.Folio, d.Recepcion));
            }
        }

        // El periodo más reciente arriba (AAAAMM está antes del sufijo de 2 letras), y en él el orden CT, BN/BC, PL, XC.
        return lista
            .OrderByDescending(e => e.Archivo.NombreBase[^8..^2])
            .ThenBy(e => e.Archivo.Tipo)
            .ToList();
    }

    /// <summary>Guarda (o reemplaza) un archivo generado. Al reemplazarlo se pierde el folio del envío anterior.</summary>
    public void Guardar(string rfc, ArchivoContabilidad a, bool marcado)
    {
        string carpeta = Carpeta(rfc);

        lock (candado)
        {
            Directory.CreateDirectory(carpeta);
            File.WriteAllBytes(Path.Combine(carpeta, a.NombreBase + ".xml"), a.Xml);
            Escribir(Path.Combine(carpeta, a.NombreBase + ".json"), new DatosBandeja
            {
                Tipo = a.Tipo,
                Generado = a.Generado,
                Registros = a.Registros,
                Motivo = a.Motivo,
                Comprobantes = a.Comprobantes,
                TotalDebe = a.TotalDebe,
                TotalHaber = a.TotalHaber,
                ErroresEsquema = [.. a.ErroresEsquema],
                Marcado = marcado && a.ErroresEsquema.Count == 0
            });
        }
    }

    public void Marcar(string rfc, string nombreBase, bool marcado) =>
        Cambiar(rfc, nombreBase, d => d.Marcado = marcado && d.ErroresEsquema.Count == 0);

    /// <summary>El SAT lo recibió: se guarda el folio y deja de estar marcado.</summary>
    public void Enviado(string rfc, string nombreBase, string? folio, string? recepcion) =>
        Cambiar(rfc, nombreBase, d =>
        {
            d.Marcado = false;
            d.Folio = folio;
            d.Recepcion = recepcion;
        });

    public void Descartar(string rfc, string nombreBase)
    {
        string carpeta = Carpeta(rfc);

        lock (candado)
        {
            File.Delete(Path.Combine(carpeta, nombreBase + ".xml"));
            File.Delete(Path.Combine(carpeta, nombreBase + ".json"));
        }
    }

    private void Cambiar(string rfc, string nombreBase, Action<DatosBandeja> cambio)
    {
        string json = Path.Combine(Carpeta(rfc), nombreBase + ".json");

        lock (candado)
        {
            if (Leer(json) is not { } d)
                return;

            cambio(d);
            Escribir(json, d);
        }
    }

    private static DatosBandeja? Leer(string json)
    {
        try
        {
            return File.Exists(json) ? JsonSerializer.Deserialize<DatosBandeja>(File.ReadAllText(json)) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Escribir(string json, DatosBandeja d) => File.WriteAllText(json, JsonSerializer.Serialize(d, Opciones));

    private static string Carpeta(string rfc) => CarpetaStorage.Ruta("ContabilidadElectronica", rfc.Trim().ToUpperInvariant(), "Envio");

    private sealed class DatosBandeja
    {
        public TipoArchivoContabilidad Tipo { get; set; }
        public DateTime Generado { get; set; }
        public int Registros { get; set; }
        public int Motivo { get; set; } = 7;
        public int Comprobantes { get; set; }
        public decimal TotalDebe { get; set; }
        public decimal TotalHaber { get; set; }
        public List<string> ErroresEsquema { get; set; } = [];
        public bool Marcado { get; set; }
        public string? Folio { get; set; }
        public string? Recepcion { get; set; }
    }
}

/// <summary>Un archivo de la bandeja de envío: marcado para enviar o, si ya se envió, con su folio.</summary>
public sealed record ArchivoEnBandeja(ArchivoContabilidad Archivo, bool Marcado, string? Folio, string? Recepcion)
{
    public bool Enviado => Folio is not null;
    public bool Valido => Archivo.ErroresEsquema.Count == 0;
}
