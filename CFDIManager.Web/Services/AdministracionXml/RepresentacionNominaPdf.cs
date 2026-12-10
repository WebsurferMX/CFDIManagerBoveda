using System.Globalization;
using System.Xml.Linq;
using CFDIParser.Models;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using Cat = CFDIManager.Web.Services.AdministracionXml.ReporteGeneral.Catalogos;

namespace CFDIManager.Web.Services.AdministracionXml;

/// <summary>
/// Representación impresa de un CFDI de nómina (recibo): encabezado del patrón, datos del trabajador y del periodo,
/// percepciones (con otros pagos) y deducciones lado a lado, totales, sellos y QR. Los datos de nómina se leen del
/// complemento del XML porque <see cref="CfdiDto"/> no los trae.
/// </summary>
internal static class RepresentacionNominaPdf
{
    // Colores de la marca CFDI Manager: azul marino del menú y verde del logo.
    private const string Marino = "#113859";
    private const string Verde = "#7cb342";
    private const string BandaClara = "#EEF5E6";
    private const string Linea = Marino;
    private const string Gris = "#555555";
    private const string Texto = "#111111";

    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");
    private static readonly string[] Meses = ["Ene", "Feb", "Mar", "Abr", "May", "Jun", "Jul", "Ago", "Sep", "Oct", "Nov", "Dic"];

    private sealed record Renglon(string Clave, string Concepto, decimal Importe);

    /// <summary>Logo de CFDI Manager para "Generado por" (recurso incrustado de wwwroot/img/logo-marca.png).</summary>
    private static readonly byte[]? LogoApp = LeerLogoApp();

    private static byte[]? LeerLogoApp()
    {
        using Stream? s = typeof(RepresentacionNominaPdf).Assembly.GetManifestResourceStream("CFDIManager.Web.Pdf.logo-marca.png");
        if (s is null)
            return null;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    public static bool Aplica(CfdiDto c, XDocument? xml) => c.TipoComprobante == "N" && Nodo(xml?.Root, "Nomina") is not null;

    public static IDocument Crear(CfdiDto c, XDocument xml, byte[]? logo, byte[] qr, SalarioDiarioRecibo? salarioDiario = null)
    {
        XElement raiz = xml.Root!;
        XElement nomina = Nodo(raiz, "Nomina")!;
        XElement? emisorNom = Hijo(nomina, "Emisor");
        XElement? receptorNom = Hijo(nomina, "Receptor");
        XElement? receptor = Hijo(raiz, "Receptor");

        var percepciones = Hijos(Hijo(nomina, "Percepciones"), "Percepcion")
            .Select(p => new Renglon(Clave(p, "TipoPercepcion"), A(p, "Concepto"), N(p, "ImporteGravado") + N(p, "ImporteExento")))
            .Concat(Hijos(Hijo(nomina, "OtrosPagos"), "OtroPago")
                .Select(o => new Renglon(Clave(o, "TipoOtroPago"), A(o, "Concepto"), N(o, "Importe"))))
            .ToList();
        var deducciones = Hijos(Hijo(nomina, "Deducciones"), "Deduccion")
            .Select(d => new Renglon(Clave(d, "TipoDeduccion"), A(d, "Concepto"), N(d, "Importe")))
            .ToList();

        decimal totalPercepciones = N(nomina, "TotalPercepciones") + N(nomina, "TotalOtrosPagos");
        decimal totalDeducciones = N(nomina, "TotalDeducciones");

        return Document.Create(doc => doc.Page(page =>
        {
            page.Size(PageSizes.Letter);
            page.MarginHorizontal(36);
            page.MarginVertical(30);
            page.DefaultTextStyle(t => t.FontSize(8).FontColor(Texto));

            page.Content().Column(col =>
            {
                col.Item().Element(e => Encabezado(e, c, logo, emisorNom));
                col.Item().PaddingTop(6).Element(e => Titulo(e, "COMPROBANTE DE NOMINA", 10, principal: true));
                col.Item().PaddingTop(6).Element(e => Trabajador(e, c, nomina, receptorNom, receptor, salarioDiario));
                col.Item().PaddingTop(6).Element(e => Detalle(e, percepciones, deducciones, totalPercepciones, totalDeducciones));
                col.Item().PaddingTop(4).AlignRight().Width(250).Row(r =>
                {
                    r.RelativeItem().AlignRight().Text("Total Pagado:").Bold().FontColor(Marino);
                    r.ConstantItem(80).AlignRight().Text(Dinero(c.Total)).Bold().FontColor(Marino);
                });
                col.Item().PaddingTop(2).Text(t =>
                {
                    t.Span("Importe con letra: ").FontColor(Gris);
                    t.Span(ImporteConLetra.Convertir(c.Total, c.Moneda)).Bold();
                });
                col.Item().PaddingTop(8).Element(e => Sellos(e, c));
                col.Item().PaddingTop(10).ShowEntire().Element(e => Timbre(e, c, nomina, qr));
            });

            page.Footer().Column(f =>
            {
                f.Item().AlignCenter().Text("Este documento es una representación impresa de un CFDI").FontSize(8);
                f.Item().AlignRight().Text(t =>
                {
                    t.CurrentPageNumber().FontSize(6.5f).FontColor(Gris);
                    t.Span(" / ").FontSize(6.5f).FontColor(Gris);
                    t.TotalPages().FontSize(6.5f).FontColor(Gris);
                });
            });
        }));
    }

    // ---------- Patrón: logo, nombre, RFC y registro patronal; folio, tipo y fecha a la derecha ----------

    private static void Encabezado(IContainer e, CfdiDto c, byte[]? logo, XElement? emisorNom)
    {
        e.Row(row =>
        {
            if (logo is not null)
            {
                row.ConstantItem(80).Height(50).AlignMiddle().Image(logo).FitArea();
                row.ConstantItem(10);
            }

            row.RelativeItem().Column(izq =>
            {
                izq.Item().PaddingBottom(3).Row(g =>
                {
                    if (LogoApp is not null)
                        g.ConstantItem(16).Height(16).Image(LogoApp).FitArea();
                    g.AutoItem().AlignMiddle().PaddingLeft(4).Text(t =>
                    {
                        t.Span("Generado por: ").FontSize(7).FontColor(Gris);
                        t.Span("CFDI Manager").FontSize(7).Bold().FontColor(Marino);
                    });
                });
                izq.Item().Text(string.IsNullOrWhiteSpace(c.NombreEmisor) ? c.RFCEmisor : c.NombreEmisor).FontSize(14).FontColor(Marino);
                izq.Item().Text($"Lugar de expedición: C.P. {c.LugarExpedicion}").FontSize(8);
                if (!string.IsNullOrWhiteSpace(c.RegimenFiscalEmisor))
                    izq.Item().Text($"Régimen fiscal: {Con(Cat.Regimen, c.RegimenFiscalEmisor)}").FontSize(8);
                izq.Item().PaddingTop(6).Text(t =>
                {
                    t.Span("RFC:  ");
                    t.Span(c.RFCEmisor);
                    string registro = A(emisorNom, "RegistroPatronal");
                    if (registro != "")
                    {
                        t.Span("          Registro Patronal IMSS:  ");
                        t.Span(registro);
                    }
                    string curp = A(emisorNom, "Curp");
                    if (curp != "")
                    {
                        t.Span("          CURP:  ");
                        t.Span(curp);
                    }
                });
            });

            row.ConstantItem(190).Column(der =>
            {
                der.Item().AlignRight().Row(r =>
                {
                    r.AutoItem().AlignMiddle().PaddingRight(6).Text("Folio:");
                    r.ConstantItem(90).Border(1).BorderColor(Linea).PaddingVertical(3).AlignCenter()
                        .Text(string.Join(" ", new[] { c.Serie, c.Folio }.Where(x => !string.IsNullOrWhiteSpace(x))));
                });
                der.Item().PaddingTop(12).AlignRight().Text($"Tipo Comprobante:  {c.TipoComprobante}");
                der.Item().AlignRight().Text($"Fecha Comprobante:  {FechaHora(c.FechaEmision)}");
            });
        });
    }

    // ---------- Trabajador y periodo de pago ----------

    private static void Trabajador(IContainer e, CfdiDto c, XElement nomina, XElement? rn, XElement? receptor, SalarioDiarioRecibo? salarioDiario)
    {
        e.BorderBottom(1).BorderColor(Linea).PaddingBottom(6).Row(row =>
        {
            row.RelativeItem(5).Column(col =>
            {
                Dato(col, "Número:", A(rn, "NumEmpleado"));
                Dato(col, "Nombre:", c.NombreReceptor);
                Dato(col, "RFC:", c.RFCReceptor);
                Dato(col, "IMSS:", A(rn, "NumSeguridadSocial"));
                Dato(col, "Departamento:", A(rn, "Departamento"));
                Dato(col, "Puesto:", A(rn, "Puesto"));
                Dato(col, "Tipo contrato:", Con(Cat.TipoContrato, A(rn, "TipoContrato")));
            });

            row.RelativeItem(4).Column(col =>
            {
                col.Item().Height(20);
                Dato(col, "CURP:", A(rn, "Curp"), 60);
                Dato(col, "C.P.", A(receptor, "DomicilioFiscalReceptor"), 60);
                Dato(col, "Régimen Fiscal:", A(receptor, "RegimenFiscalReceptor"), 60);
                Dato(col, "Tipo régimen:", Con(Cat.TipoRegimen, A(rn, "TipoRegimen")), 60);
                Dato(col, "Jornada:", Con(Cat.TipoJornada, A(rn, "TipoJornada")), 60);
            });

            row.ConstantItem(185).Column(col =>
            {
                col.Item().Column(p =>
                {
                    p.Item().BorderBottom(0.75f).BorderColor(Linea).AlignCenter().Text("Periodo de Pago");
                    p.Item().Row(r =>
                    {
                        r.RelativeItem().AlignCenter().Text("Del:");
                        r.RelativeItem().AlignCenter().Text("Al:");
                    });
                    p.Item().Row(r =>
                    {
                        r.RelativeItem().AlignCenter().Text(Fecha(A(nomina, "FechaInicialPago")));
                        r.RelativeItem().AlignCenter().Text(Fecha(A(nomina, "FechaFinalPago")));
                    });
                });

                // Etiquetas alineadas a la derecha y valores en su propia columna (los montos quedan uno bajo otro).
                void Derecha(string etiqueta, string valor)
                {
                    if (string.IsNullOrWhiteSpace(valor))
                        return;
                    col.Item().Row(r =>
                    {
                        r.RelativeItem().AlignRight().Text(etiqueta);
                        r.ConstantItem(58).PaddingLeft(5).Text(valor);
                    });
                }

                col.Item().Height(4);
                Derecha("Fecha de Pago:", Fecha(A(nomina, "FechaPago")));
                Derecha("Días pagados:", N(nomina, "NumDiasPagados").ToString("0.###", Mx));
                Derecha("Periodicidad:", Con(Cat.Periodicidad, A(rn, "PeriodicidadPago")));
                Derecha("Tipo de nómina:", Con(Cat.TipoNomina, A(nomina, "TipoNomina")));
                Derecha("Fecha de Ingreso:", Fecha(A(rn, "FechaInicioRelLaboral")));
                if (salarioDiario is not null)
                    Derecha(salarioDiario.Calculado ? "Salario Diario (calculado):" : "Salario Diario:", Dinero(salarioDiario.Valor));
                if (A(rn, "SalarioDiarioIntegrado") != "")
                    Derecha("Salario Diario Integrado:", Dinero(N(rn, "SalarioDiarioIntegrado")));
            });
        });
    }

    private static void Dato(ColumnDescriptor col, string etiqueta, string valor, float ancho = 70)
    {
        col.Item().Row(r =>
        {
            r.ConstantItem(ancho).AlignRight().PaddingRight(6).Text(etiqueta);
            r.RelativeItem().Text(valor);
        });
    }

    // ---------- Percepciones | Deducciones ----------

    private static void Detalle(IContainer e, List<Renglon> percepciones, List<Renglon> deducciones, decimal totalP, decimal totalD)
    {
        e.Row(row =>
        {
            row.RelativeItem().BorderRight(1).BorderColor(Linea).PaddingRight(6)
                .Element(x => Lista(x, "Percepciones", percepciones, "Total de Percepciones:", totalP));
            row.RelativeItem().PaddingLeft(6)
                .Element(x => Lista(x, "Deducciones", deducciones, "Total de Deducciones:", totalD));
        });
    }

    private static void Lista(IContainer e, string titulo, List<Renglon> renglones, string etiquetaTotal, decimal total)
    {
        e.Column(col =>
        {
            col.Item().Background(Marino).BorderBottom(1.5f).BorderColor(Verde).PaddingHorizontal(3).PaddingVertical(1.5f)
                .DefaultTextStyle(t => t.FontColor(Colors.White).SemiBold()).Row(r =>
            {
                r.ConstantItem(34).Text("Clave");
                r.RelativeItem().AlignCenter().Text(titulo);
                r.ConstantItem(60).AlignRight().Text("Monto");
            });

            col.Item().MinHeight(140).PaddingHorizontal(3).PaddingTop(2).Column(lista =>
            {
                foreach (Renglon x in renglones)
                    lista.Item().Row(r =>
                    {
                        r.ConstantItem(34).Text(x.Clave);
                        r.RelativeItem().Text(x.Concepto);
                        r.ConstantItem(60).AlignRight().Text(Dinero(x.Importe));
                    });
            });

            col.Item().PaddingHorizontal(3).PaddingTop(4).Row(r =>
            {
                r.RelativeItem().AlignRight().PaddingRight(12).Text(etiquetaTotal).Bold();
                r.ConstantItem(70).AlignRight().Text(Dinero(total)).Bold();
            });
        });
    }

    // ---------- Sellos y timbre ----------

    /// <summary>Banda de título: la principal en azul marino con letra blanca; las de los sellos en verde claro.</summary>
    private static void Titulo(IContainer e, string texto, float tamano = 9, bool principal = false) =>
        e.Background(principal ? Marino : BandaClara).BorderBottom(1.5f).BorderColor(Verde).PaddingVertical(principal ? 2.5f : 1.5f)
            .AlignCenter().Text(texto).FontSize(tamano).FontColor(principal ? Colors.White : Marino).SemiBold();

    private static void Sellos(IContainer e, CfdiDto c)
    {
        string selloCfd = string.IsNullOrEmpty(c.SelloCfd) ? c.Sello : c.SelloCfd;
        string cadena = $"||{c.VersionTimbre}|{c.UUID}|{c.FechaTimbrado:yyyy-MM-ddTHH:mm:ss}|{c.RfcProvCertif}|{selloCfd}|{c.NoCertificadoSat}||";

        e.Column(col =>
        {
            void Bloque(string titulo, string valor)
            {
                col.Item().PaddingTop(4).Element(x => Titulo(x, titulo));
                col.Item().Text(valor).FontSize(6.5f);
            }

            Bloque("Sello Digital del CFDI", selloCfd);
            Bloque("Sello del SAT", c.SelloSat);
            Bloque("Cadena Original del Complemento de Certificación Digital del SAT", cadena);
        });
    }

    private static void Timbre(IContainer e, CfdiDto c, XElement nomina, byte[] qr)
    {
        e.Row(row =>
        {
            row.ConstantItem(110).Image(qr);
            row.ConstantItem(30);
            row.RelativeItem().AlignMiddle().Column(col =>
            {
                col.Spacing(9);

                void Par(string etiqueta, string valor) => col.Item().Row(r =>
                {
                    r.RelativeItem().Text($"{etiqueta} :");
                    r.RelativeItem().AlignRight().Text(valor);
                });

                Par("No. Certificado", c.NoCertificado);
                Par("Versión CFDI / Nómina", $"{c.Version} / {A(nomina, "Version")}");
                Par("Fecha de Timbre", FechaHora(c.FechaTimbrado));
                Par("Folio Fiscal ( UUID )", c.UUID.ToLowerInvariant());
                Par("Certificado SAT", c.NoCertificadoSat);
            });
        });
    }

    // ---------- Utilidades ----------

    private static IEnumerable<XElement> Hijos(XElement? e, string nombre) => e?.Elements().Where(x => x.Name.LocalName == nombre) ?? [];

    private static XElement? Hijo(XElement? e, string nombre) => Hijos(e, nombre).FirstOrDefault();

    private static XElement? Nodo(XElement? raiz, string nombre) => raiz?.Descendants().FirstOrDefault(x => x.Name.LocalName == nombre);

    private static string A(XElement? e, string nombre) =>
        e?.Attributes().FirstOrDefault(a => a.Name.LocalName == nombre)?.Value.Trim() ?? "";

    private static decimal N(XElement? e, string nombre) =>
        decimal.TryParse(A(e, nombre), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal v) ? v : 0;

    // La clave propia del patrón (001, O999…); si no viene, la del catálogo del SAT.
    private static string Clave(XElement e, string tipo) => A(e, "Clave") is { Length: > 0 } clave ? clave : A(e, tipo);

    private static string Dinero(decimal v) => v.ToString("C2", Mx);

    private static string Con(Dictionary<string, string> catalogo, string clave) =>
        string.IsNullOrWhiteSpace(clave) ? "" : $"{clave} {catalogo.GetValueOrDefault(clave, "")}".Trim();

    private static string Fecha(string iso) =>
        DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? Fecha(d) : iso;

    private static string Fecha(DateTime d) => $"{d:dd}/{Meses[d.Month - 1]}/{d:yyyy}";

    private static string FechaHora(DateTime? f) =>
        f is DateTime d ? $"{Fecha(d)} {d.ToString("hh:mm:ss tt", CultureInfo.InvariantCulture)}" : "";
}
