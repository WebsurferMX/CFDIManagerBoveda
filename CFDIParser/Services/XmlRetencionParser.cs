using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using CFDIParser.Models;

namespace CFDIParser.Services;

/// <summary>
/// Lee los XML de Retenciones e Información de Pagos (raíz Retenciones). La versión 1.0 y la 2.0 tienen la misma
/// estructura con otros nombres de atributo (RFCEmisor / RfcE, Ejerc / Ejercicio…): se buscan todos, sin distinguir
/// mayúsculas.
/// </summary>
public static class XmlRetencionParser
{
    /// <summary>Solo mira el elemento raíz. Un archivo ilegible regresa false (el importador de CFDI da el error).</summary>
    public static bool EsRetencion(string rutaXml)
    {
        try
        {
            using var lector = XmlReader.Create(rutaXml);
            return lector.MoveToContent() == XmlNodeType.Element && lector.LocalName == "Retenciones";
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static RetencionDto Parse(string rutaXml)
    {
        XElement raiz = XDocument.Load(rutaXml).Root!;

        if (raiz.Name.LocalName != "Retenciones")
            throw new InvalidOperationException("El XML no es de Retenciones e Información de Pagos.");

        XElement? emisor = Hijo(raiz, "Emisor");
        XElement? receptor = Hijo(raiz, "Receptor");
        XElement? extranjero = Hijo(receptor, "Extranjero");
        XElement? persona = Hijo(receptor, "Nacional") ?? extranjero;
        XElement? periodo = Hijo(raiz, "Periodo");
        XElement totales = Hijo(raiz, "Totales") ?? throw new InvalidOperationException("El XML de retenciones no tiene Totales.");
        XElement? timbre = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName == "TimbreFiscalDigital");

        if (!Guid.TryParse(Atributo(timbre, "UUID"), out Guid uuid))
            throw new InvalidOperationException("El XML de retenciones no tiene un UUID válido.");

        if (Fecha(Atributo(raiz, "FechaExp")) is not DateTime expedicion)
            throw new InvalidOperationException("El XML de retenciones no tiene una fecha de expedición válida.");

        var r = new RetencionDto
        {
            Uuid = uuid.ToString().ToUpperInvariant(),
            Version = Atributo(raiz, "Version"),
            Folio = Atributo(raiz, "FolioInt"),
            FechaExpedicion = expedicion,
            FechaTimbrado = Fecha(Atributo(timbre, "FechaTimbrado")),
            Clave = Atributo(raiz, "CveRetenc").PadLeft(2, '0'),
            Descripcion = Atributo(raiz, "DescRetenc"),
            RfcEmisor = Atributo(emisor, "RfcE", "RFCEmisor").ToUpperInvariant(),
            NombreEmisor = Atributo(emisor, "NomDenRazSocE"),
            RfcReceptor = Atributo(persona, "RfcR", "RFCRecep").ToUpperInvariant(),
            NombreReceptor = Atributo(persona, "NomDenRazSocR"),
            CurpReceptor = Atributo(persona, "CurpR"),
            ReceptorExtranjero = extranjero is not null,
            MesInicial = Entero(Atributo(periodo, "MesIni")),
            MesFinal = Entero(Atributo(periodo, "MesFin")),
            Ejercicio = Entero(Atributo(periodo, "Ejercicio", "Ejerc")),
            Operacion = Importe(totales, "MontoTotOperacion"),
            Gravado = Importe(totales, "MontoTotGrav"),
            Exento = Importe(totales, "MontoTotExent"),
            Retenido = Importe(totales, "MontoTotRet"),
            Complemento = ElementoComplemento(raiz)?.Name.LocalName ?? ""
        };

        foreach (XElement impuesto in Hijos(totales, "ImpRetenidos"))
        {
            decimal monto = Importe(impuesto, "MontoRet");

            // 1.0: 01, 02, 03 · 2.0: 001, 002, 003.
            switch (Entero(Atributo(impuesto, "ImpuestoRet", "Impuesto")))
            {
                case 1: r.IsrRetenido += monto; break;
                case 2: r.IvaRetenido += monto; break;
                case 3: r.IepsRetenido += monto; break;
            }
        }

        return r;
    }

    /// <summary>Atributos del complemento, tal como vienen en el XML, para el detalle en pantalla.</summary>
    public static List<(string Nombre, string Valor)> LeerComplemento(string rutaXml) =>
        ElementoComplemento(XDocument.Load(rutaXml).Root!)?
            .DescendantsAndSelf()
            .SelectMany(e => e.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name.Namespace == XNamespace.None))
            .Select(a => (a.Name.LocalName, a.Value))
            .ToList() ?? [];

    private static XElement? ElementoComplemento(XElement raiz) =>
        Hijos(raiz, "Complemento").Elements().FirstOrDefault(e => e.Name.LocalName != "TimbreFiscalDigital");

    public static IEnumerable<XElement> Hijos(XElement padre, string nombre) =>
        padre.Elements().Where(e => e.Name.LocalName == nombre);

    public static XElement? Hijo(XElement? padre, string nombre) =>
        padre is null ? null : Hijos(padre, nombre).FirstOrDefault();

    /// <summary>El primero de los nombres que exista (sin distinguir mayúsculas); vacío si no está.</summary>
    public static string Atributo(XElement? elemento, params string[] nombres) =>
        elemento?.Attributes()
            .FirstOrDefault(a => nombres.Contains(a.Name.LocalName, StringComparer.OrdinalIgnoreCase))?
            .Value.Trim() ?? "";

    private static int Entero(string valor) =>
        int.TryParse(valor, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;

    /// <summary>Un importe ausente es 0; uno ilegible es error, para no guardar totales equivocados.</summary>
    public static decimal Importe(XElement elemento, string nombre)
    {
        string valor = Atributo(elemento, nombre);

        return valor == "" ? 0
            : decimal.TryParse(valor, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal n) ? n
            : throw new InvalidOperationException($"El importe {nombre} no es válido: {valor}");
    }

    // La 1.0 trae zona horaria (2020-01-31T10:00:00-06:00): se conserva la hora escrita en el XML.
    private static DateTime? Fecha(string valor) =>
        DateTimeOffset.TryParse(valor, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out DateTimeOffset f) ? f.DateTime : null;
}
