using System.Globalization;
using System.Xml.Linq;
using CFDIParser.Models;
using CFDIParser.Services;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using static CFDIParser.Services.XmlRetencionParser;
using Cat = CFDIManager.Web.Services.AdministracionXml.ReporteGeneral.Catalogos;

namespace CFDIManager.Web.Services.AdministracionXml;

/// <summary>
/// Representación impresa (PDF) de un CFDI de Retenciones e Información de Pagos con el formato de SINUBE. Todo sale
/// del XML; el logo, del catálogo de logos por RFC emisor (Storage/Logos).
/// </summary>
public class RepresentacionRetencionService(CatalogoLogosService logos)
{
    private const string Fondo = "#EEEEEE";
    private const string Negro = "#000000";

    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");

    /// <summary>Textos del formato para los atributos del complemento de intereses; los demás salen con su nombre del XML.</summary>
    private static readonly Dictionary<string, string> Textos = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SistFinanciero"] = "Los intereses obtenidos en el periodo o ejercicio provienen del sistema financiero",
        ["RetiroAORESRetInt"] = "Los intereses obtenidos fueron retirados en el periodo o ejercicio",
        ["OperFinancDerivad"] = "Los intereses obtenidos corresponden a operaciones financieras derivadas",
        ["MontIntNominal"] = "Importe del interés nominal obtenido en un periodo o ejercicio",
        ["MontIntReal"] = "Monto de los intereses reales",
        ["Perdida"] = "Pérdida por los intereses obtenidos en el periodo o ejercicio"
    };

    public byte[] Generar(string rutaXml) => FuentesPdf.Generar(() => Crear(rutaXml).GeneratePdf());

    /// <summary>Primera página como PNG, para la vista previa.</summary>
    public byte[] GenerarImagen(string rutaXml) =>
        FuentesPdf.Generar(() => Crear(rutaXml).GenerateImages(new ImageGenerationSettings
        {
            ImageFormat = ImageFormat.Png,
            RasterDpi = 160
        }).First());

    /// <summary>RFC emisor-folio-receptor, como los nombra SINUBE; sin folio, el UUID.</summary>
    public static string NombreArchivo(RetencionDto r)
    {
        string nombre = $"{r.RfcEmisor}-{(r.Folio == "" ? r.Uuid : r.Folio)}-{r.NombreReceptor}".TrimEnd('-', ' ', '.');
        return string.Concat(nombre.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".pdf";
    }

    /// <summary>
    /// Verificador de retenciones del SAT: total con 10 enteros y 6 decimales; nr en vez de rr si el receptor es extranjero.
    /// </summary>
    public static string UrlVerificacion(RetencionDto r, string registroExtranjero = "") =>
        $"https://prodretencionverificacion.clouda.sat.gob.mx?re={Uri.EscapeDataString(r.RfcEmisor)}" +
        (r.ReceptorExtranjero ? $"&nr={Uri.EscapeDataString(registroExtranjero)}" : $"&rr={Uri.EscapeDataString(r.RfcReceptor)}") +
        $"&tt={r.Operacion.ToString("0000000000.000000", CultureInfo.InvariantCulture)}&id={r.Uuid.ToLowerInvariant()}";

    private IDocument Crear(string rutaXml)
    {
        RetencionDto r = Parse(rutaXml);
        XElement raiz = XDocument.Load(rutaXml).Root!;
        XElement? receptor = Hijo(raiz, "Receptor");
        XElement? persona = Hijo(receptor, "Nacional") ?? Hijo(receptor, "Extranjero");
        XElement? timbre = raiz.Descendants().FirstOrDefault(x => x.Name.LocalName == "TimbreFiscalDigital");
        List<XElement> impuestos = Hijos(Hijo(raiz, "Totales")!, "ImpRetenidos").ToList();
        List<(string Nombre, string Valor)> complemento = LeerComplemento(rutaXml);

        string regimen = Atributo(Hijo(raiz, "Emisor"), "RegimenFiscalE");
        string registro = Atributo(persona, "NumRegIdTrib");
        byte[]? logo = logos.Leer(r.RfcEmisor);
        byte[] qr = RepresentacionImpresaService.GenerarQr(UrlVerificacion(r, registro));

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.MarginHorizontal(32);
            page.MarginVertical(32);
            page.DefaultTextStyle(t => t.FontSize(7).FontColor(Negro));

            page.Content().Column(col =>
            {
                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(izq =>
                    {
                        izq.Item().BorderBottom(1).BorderColor(Fondo).PaddingBottom(6).Row(x =>
                        {
                            x.ConstantItem(90).Height(42).PaddingRight(8).AlignMiddle().Element(l =>
                            {
                                if (logo is not null)
                                    l.Image(logo).FitArea();
                            });
                            x.RelativeItem().AlignMiddle().Column(e =>
                            {
                                e.Item().Text($"Emisor: {r.NombreEmisor}").Bold().FontSize(8.5f);
                                Dato(e, "RFC", r.RfcEmisor);
                                Dato(e, "Régimen fiscal", regimen == "" ? "" : $"{regimen} - {Cat.Regimen.GetValueOrDefault(regimen, "")}".TrimEnd(' ', '-'));
                            });
                        });

                        izq.Item().PaddingTop(10).PaddingLeft(90).Column(e =>
                        {
                            e.Item().Text($"Receptor: {r.NombreReceptor}").Bold().FontSize(8.5f);
                            Dato(e, "RFC", r.RfcReceptor);
                            Dato(e, "Registro de identificación fiscal", registro);
                            Dato(e, "CURP", r.CurpReceptor);
                            Dato(e, "Domicilio fiscal", Atributo(persona, "DomicilioFiscalR"));
                            Dato(e, "Nacionalidad", Atributo(receptor, "NacionalidadR", "Nacionalidad"));
                        });
                    });

                    row.ConstantItem(8);

                    row.ConstantItem(150).BorderLeft(1).BorderColor(Fondo).Column(der =>
                    {
                        void Bloque(string titulo, string valor)
                        {
                            der.Item().Background(Fondo).PaddingHorizontal(3).PaddingVertical(1).Text(titulo).Bold();
                            der.Item().PaddingHorizontal(3).PaddingVertical(1).Text(valor);
                        }

                        Bloque("Ejercicio", r.Ejercicio.ToString(CultureInfo.InvariantCulture));
                        Bloque("Folio fiscal", r.Uuid.ToLowerInvariant());
                        Bloque("No. de Serie del Certificado del CSD", Atributo(raiz, "NoCertificado", "NumCert"));
                        Bloque("Fecha y hora de expedición", r.FechaExpedicion.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture));
                        Bloque("Folio interno", r.Folio);
                    });
                });

                col.Item().PaddingTop(16).Table(t =>
                {
                    t.ColumnsDefinition(c =>
                    {
                        c.ConstantColumn(110);
                        c.ConstantColumn(90);
                        c.RelativeColumn();
                        c.ConstantColumn(110);
                    });

                    IContainer Titulo() => t.Cell().Background(Fondo).PaddingHorizontal(3).PaddingVertical(2);
                    Titulo().AlignRight().PaddingRight(12).Text("Importe base de la retención").Bold();
                    Titulo().Text("Tipo de impuesto").Bold();
                    Titulo().Text("Impuesto retenido").Bold();
                    Titulo().AlignRight().Text("Tipo de retención").Bold();

                    foreach (XElement i in impuestos)
                    {
                        IContainer Celda() => t.Cell().BorderBottom(1).BorderColor(Fondo).PaddingHorizontal(3).PaddingVertical(3);
                        Celda().AlignRight().PaddingRight(12).Text(Dinero(Importe(i, "BaseRet")));
                        Celda().Text(Atributo(i, "ImpuestoRet", "Impuesto"));
                        Celda().Text(Dinero(Importe(i, "MontoRet")));
                        Celda().AlignRight().Text(Atributo(i, "TipoPagoRet"));
                    }
                });

                col.Item().Row(row =>
                {
                    row.RelativeItem().Column(d =>
                    {
                        d.Item().Background(Fondo).PaddingHorizontal(3).PaddingVertical(2).Text("Datos del complemento").Bold();
                        d.Item().PaddingLeft(1).PaddingTop(2).Text($"{r.Clave}-{r.ClaveNombre}.").Bold();

                        foreach (var (nombre, valor) in complemento.Where(c => !c.Nombre.Equals("Version", StringComparison.OrdinalIgnoreCase)))
                            d.Item().PaddingLeft(1).Text($"{Textos.GetValueOrDefault(nombre, nombre)}: {valor}");
                    });

                    row.ConstantItem(200).Column(d =>
                    {
                        void Total(string titulo, decimal importe) => d.Item().PaddingHorizontal(3).PaddingVertical(2.5f).Row(x =>
                        {
                            x.RelativeItem().Text(titulo).Bold();
                            x.ConstantItem(85).AlignRight().Text(Dinero(importe));
                        });

                        Total("Total Monto de Operaciones", r.Operacion);
                        Total("Total Gravado", r.Gravado);
                        Total("Total Exento", r.Exento);
                        Total("Total de Retenciones", r.Retenido);
                    });
                });

                void Sello(string titulo, string valor)
                {
                    col.Item().PaddingTop(8).Text(titulo).Bold().FontSize(6.5f);
                    col.Item().Text(valor).FontSize(6.5f);
                }

                string selloCfd = Atributo(timbre, "SelloCFD");
                string certificadoSat = Atributo(timbre, "NoCertificadoSAT");
                string certificacion = Atributo(timbre, "FechaTimbrado");
                string proveedor = Atributo(timbre, "RfcProvCertif");

                Sello("Sello digital del CFDI:", selloCfd == "" ? Atributo(raiz, "Sello") : selloCfd);
                Sello("Sello del SAT:", Atributo(timbre, "SelloSAT"));
                // El timbre 1.0 no lleva el RFC del proveedor de certificación.
                Sello("Cadena original del complemento de certificación digital del SAT:",
                    $"||{Atributo(timbre, "Version")}|{Atributo(timbre, "UUID")}|{certificacion}|{(proveedor == "" ? "" : proveedor + "|")}{selloCfd}|{certificadoSat}||");

                col.Item().ShowEntire().Row(row =>
                {
                    row.RelativeItem().Column(d =>
                    {
                        d.Item().PaddingTop(8).Text("No de Serie de Certificado del SAT:").Bold().FontSize(6.5f);
                        d.Item().PaddingTop(2).Text(certificadoSat).FontSize(6.5f);
                        d.Item().PaddingTop(8).Text("Fecha y hora de certificación:").Bold().FontSize(6.5f);
                        d.Item().PaddingTop(2).Text(certificacion).FontSize(6.5f);
                    });
                    row.ConstantItem(85).PaddingTop(4).Image(qr);
                });

                col.Item().PaddingTop(10).Background(Fondo).Padding(2).AlignCenter().Text("Este documento es una representación impresa de un CFDI").FontColor("#444444");
            });
        }));
    }

    private static void Dato(ColumnDescriptor columna, string titulo, string valor)
    {
        if (valor != "")
            columna.Item().Text($"{titulo}: {valor}").FontSize(7.5f);
    }

    private static string Dinero(decimal v) => v.ToString("C2", Mx);
}
