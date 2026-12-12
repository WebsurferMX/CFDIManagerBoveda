using System.Globalization;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Schema;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>
/// XML de Contabilidad Electrónica 1.3 con la misma forma que los generadores del portal de SINUBE
/// (ank catálogo, Jmk balanza, Qnk pólizas, omk auxiliar): importes "0.00", fechas yyyy-MM-dd, NumCta con la
/// máscara de la empresa. Se ajusta a los límites del XSD (Concepto de transacción y de auxiliar a 200).
/// </summary>
public static class XmlContabilidad
{
    private const string Xsi = "http://www.w3.org/2001/XMLSchema-instance";
    private const string Base = "http://www.sat.gob.mx/esquemas/ContabilidadE/1_3/";

    private const string NsCatalogo = Base + "CatalogoCuentas";
    private const string NsBalanza = Base + "BalanzaComprobacion";
    private const string NsPolizas = Base + "PolizasPeriodo";
    private const string NsAuxiliar = Base + "AuxiliarCtas";

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ───────────── Catálogo ─────────────

    public static byte[] Catalogo(string rfc, int anio, int mes, IEnumerable<CuentaContable> cuentas) =>
        Escribir(w =>
        {
            Raiz(w, "catalogocuentas", "Catalogo", NsCatalogo, "CatalogoCuentas/CatalogoCuentas_1_3.xsd", rfc, anio, mes);

            foreach (CuentaContable c in cuentas)
            {
                w.WriteStartElement("catalogocuentas", "Ctas", NsCatalogo);
                w.WriteAttributeString("CodAgrup", c.Agrupador);
                w.WriteAttributeString("NumCta", Cortar(c.NumCta, 100));
                w.WriteAttributeString("Desc", Cortar(Texto(c.Descripcion, c.NumCta), 400));

                if (c.SubCtaDe != "")
                    w.WriteAttributeString("SubCtaDe", Cortar(c.SubCtaDe, 100));

                w.WriteAttributeString("Nivel", c.Nivel.ToString(Inv));
                w.WriteAttributeString("Natur", c.Natur.ToString());
                w.WriteEndElement();
            }
        });

    // ───────────── Balanza ─────────────

    public static byte[] Balanza(
        string rfc, int anio, int mes, bool complementaria, DateTime? fechaModificacion,
        IEnumerable<RenglonBalanza> renglones) =>
        Escribir(w =>
        {
            Raiz(w, "BCE", "Balanza", NsBalanza, "BalanzaComprobacion/BalanzaComprobacion_1_3.xsd", rfc, anio, mes);
            w.WriteAttributeString("TipoEnvio", complementaria ? "C" : "N");

            if (complementaria && fechaModificacion is DateTime f)
                w.WriteAttributeString("FechaModBal", Fecha(f));

            foreach (RenglonBalanza r in renglones)
            {
                w.WriteStartElement("BCE", "Ctas", NsBalanza);
                w.WriteAttributeString("NumCta", Cortar(r.Cuenta.NumCta, 100));
                w.WriteAttributeString("SaldoIni", Importe(r.SaldoIni));
                w.WriteAttributeString("Debe", Importe(r.Debe));
                w.WriteAttributeString("Haber", Importe(r.Haber));
                w.WriteAttributeString("SaldoFin", Importe(r.SaldoFin));
                w.WriteEndElement();
            }
        });

    // ───────────── Pólizas ─────────────

    public static byte[] Polizas(string rfc, int anio, int mes, SolicitudContabilidad solicitud, IEnumerable<PolizaContable> polizas) =>
        Escribir(w =>
        {
            Raiz(w, "PLZ", "Polizas", NsPolizas, "PolizasPeriodo/PolizasPeriodo_1_3.xsd", rfc, anio, mes);
            Solicitud(w, solicitud);

            foreach (PolizaContable p in polizas)
            {
                w.WriteStartElement("PLZ", "Poliza", NsPolizas);
                w.WriteAttributeString("NumUnIdenPol", Cortar(p.NumUnIdenPol, 50));
                w.WriteAttributeString("Fecha", Fecha(p.Fecha));
                w.WriteAttributeString("Concepto", Cortar(Texto(p.Concepto, p.NumUnIdenPol), 300));

                foreach (TransaccionContable t in p.Transacciones)
                {
                    w.WriteStartElement("PLZ", "Transaccion", NsPolizas);
                    w.WriteAttributeString("NumCta", Cortar(t.NumCta, 100));
                    w.WriteAttributeString("DesCta", Cortar(Texto(t.DesCta, t.NumCta), 100));
                    w.WriteAttributeString("Concepto", Cortar(Texto(t.Concepto, p.NumUnIdenPol), 200));
                    w.WriteAttributeString("Debe", Importe(t.Debe));
                    w.WriteAttributeString("Haber", Importe(t.Haber));

                    // Mismo orden que el XSD y el portal: CompNal, CompNalOtr, CompExt, Cheque, Transferencia, OtrMetodoPago.
                    // DbPolizaDetComprobantes.tipoFacturaSAT: 0 CFDI, 1 CFD/CBB, otro extranjero.
                    foreach (FilaSinube c in t.Comprobantes.Where(c => (c.Entero("tipoFacturaSAT") ?? 0) == 0))
                    {
                        w.WriteStartElement("PLZ", "CompNal", NsPolizas);
                        w.WriteAttributeString("UUID_CFDI", (c.Texto("uuid") ?? "").Trim().ToUpperInvariant());
                        w.WriteAttributeString("RFC", Rfc(c.Texto("rfc")));
                        w.WriteAttributeString("MontoTotal", Importe(c.Decimal("monto") ?? 0));
                        Moneda(w, c, "moneda", "tipCamb");
                        w.WriteEndElement();
                    }

                    foreach (FilaSinube c in t.Comprobantes.Where(c => c.Entero("tipoFacturaSAT") == 1))
                    {
                        w.WriteStartElement("PLZ", "CompNalOtr", NsPolizas);

                        if (c.Texto("serieCfdCbb") is { Length: > 0 } serie)
                            w.WriteAttributeString("CFD_CBB_Serie", Cortar(serie.Trim(), 10));

                        w.WriteAttributeString("CFD_CBB_NumFol", (c.Entero("folioCfdCbb") ?? 0).ToString(Inv));
                        w.WriteAttributeString("RFC", Rfc(c.Texto("rfc")));
                        w.WriteAttributeString("MontoTotal", Importe(c.Decimal("monto") ?? 0));
                        Moneda(w, c, "moneda", "tipCamb");
                        w.WriteEndElement();
                    }

                    foreach (FilaSinube c in t.Comprobantes.Where(c => c.Entero("tipoFacturaSAT") is long tipo && tipo > 1))
                    {
                        w.WriteStartElement("PLZ", "CompExt", NsPolizas);
                        w.WriteAttributeString("NumFactExt", Cortar((c.Texto("numFactExtr") ?? "").Trim(), 36));

                        if (c.Texto("taxIDFacExtr") is { Length: > 0 } taxId)
                            w.WriteAttributeString("TaxID", Cortar(taxId.Trim(), 30));

                        w.WriteAttributeString("MontoTotal", Importe(c.Decimal("monto") ?? 0));
                        Moneda(w, c, "moneda", "tipCamb");
                        w.WriteEndElement();
                    }

                    // DbPolizaBanco.tipoMovimientoBanco: 1 cheque, 2 transferencia, otro: otro método de pago.
                    foreach (FilaSinube b in t.Bancos.Where(b => b.Entero("tipoMovimientoBanco") == 1))
                    {
                        w.WriteStartElement("PLZ", "Cheque", NsPolizas);
                        w.WriteAttributeString("Num", Cortar(Texto(b.Texto("numCheque"), "0"), 20));
                        w.WriteAttributeString("BanEmisNal", (b.Texto("bancoOrigen") ?? "").Trim());
                        Opcional(w, "BanEmisExt", b.Texto("bancoOrigenExtranjero"), 150);
                        w.WriteAttributeString("CtaOri", Cortar((b.Texto("cuentaOrigen") ?? "").Trim(), 50));
                        w.WriteAttributeString("Fecha", Fecha(b.Fecha("fecha") ?? p.Fecha));
                        w.WriteAttributeString("Benef", Cortar(Texto(b.Texto("beneficiario"), "-"), 300));
                        w.WriteAttributeString("RFC", Rfc(b.Texto("rfc")));
                        w.WriteAttributeString("Monto", Importe(b.Decimal("monto") ?? 0));
                        Moneda(w, b, "moneda", "tipCamb", decimalesCambio: 5);
                        w.WriteEndElement();
                    }

                    foreach (FilaSinube b in t.Bancos.Where(b => b.Entero("tipoMovimientoBanco") == 2))
                    {
                        w.WriteStartElement("PLZ", "Transferencia", NsPolizas);
                        Opcional(w, "CtaOri", b.Texto("cuentaOrigen"), 50);
                        w.WriteAttributeString("BancoOriNal", (b.Texto("bancoOrigen") ?? "").Trim());
                        Opcional(w, "BancoOriExt", b.Texto("bancoOrigenExtranjero"), 150);
                        w.WriteAttributeString("CtaDest", Cortar((b.Texto("cuentaDestino") ?? "").Trim(), 50));
                        w.WriteAttributeString("BancoDestNal", (b.Texto("bancoDestino") ?? "").Trim());
                        Opcional(w, "BancoDestExt", b.Texto("bancoDestinoExtranjero"), 150);
                        w.WriteAttributeString("Fecha", Fecha(b.Fecha("fecha") ?? p.Fecha));
                        w.WriteAttributeString("Benef", Cortar(Texto(b.Texto("beneficiario"), "-"), 300));
                        w.WriteAttributeString("RFC", Rfc(b.Texto("rfc")));
                        w.WriteAttributeString("Monto", Importe(b.Decimal("monto") ?? 0));
                        Moneda(w, b, "moneda", "tipCamb");
                        w.WriteEndElement();
                    }

                    foreach (FilaSinube b in t.Bancos.Where(b => b.Entero("tipoMovimientoBanco") is not (1 or 2)))
                    {
                        w.WriteStartElement("PLZ", "OtrMetodoPago", NsPolizas);
                        // El portal pone "3" cuando falta; el catálogo c_MetPagos es de dos dígitos.
                        string metodo = (b.Texto("otroMetodoPagoSat") ?? "").Trim();
                        w.WriteAttributeString("MetPagoPol", (metodo == "" ? "3" : metodo).PadLeft(2, '0'));
                        w.WriteAttributeString("Fecha", Fecha(b.Fecha("fecha") ?? p.Fecha));
                        w.WriteAttributeString("Benef", Cortar(Texto(b.Texto("beneficiario"), "-"), 300));
                        w.WriteAttributeString("RFC", Rfc(b.Texto("rfc")));
                        w.WriteAttributeString("Monto", Importe(b.Decimal("monto") ?? 0));
                        Moneda(w, b, "moneda", "tipCamb");
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                }

                w.WriteEndElement();
            }
        }, cambiarPipes: true);

    // ───────────── Auxiliar de cuentas ─────────────

    public static byte[] Auxiliar(string rfc, int anio, int mes, SolicitudContabilidad solicitud, IEnumerable<CuentaAuxiliar> cuentas) =>
        Escribir(w =>
        {
            Raiz(w, "AuxiliarCtas", "AuxiliarCtas", NsAuxiliar, "AuxiliarCtas/AuxiliarCtas_1_3.xsd", rfc, anio, mes);
            Solicitud(w, solicitud);

            foreach (CuentaAuxiliar c in cuentas)
            {
                w.WriteStartElement("AuxiliarCtas", "Cuenta", NsAuxiliar);
                w.WriteAttributeString("NumCta", Cortar(c.NumCta, 100));
                w.WriteAttributeString("DesCta", Cortar(Texto(c.DesCta, c.NumCta), 100));
                w.WriteAttributeString("SaldoIni", Importe(c.SaldoIni));
                w.WriteAttributeString("SaldoFin", Importe(c.SaldoFin));

                foreach (DetalleAuxiliar d in c.Detalle)
                {
                    w.WriteStartElement("AuxiliarCtas", "DetalleAux", NsAuxiliar);
                    w.WriteAttributeString("Fecha", Fecha(d.Fecha));
                    w.WriteAttributeString("NumUnIdenPol", Cortar(d.Poliza, 50));
                    w.WriteAttributeString("Concepto", Cortar(Texto(d.Concepto, d.Poliza), 200));
                    w.WriteAttributeString("Debe", Importe(d.Debe));
                    w.WriteAttributeString("Haber", Importe(d.Haber));
                    w.WriteEndElement();
                }

                w.WriteEndElement();
            }
        });

    // ───────────── Validación y ZIP ─────────────

    private static readonly Lazy<XmlSchemaSet> Esquemas = new(CargarEsquemas);

    /// <summary>Errores contra los XSD oficiales del SAT (incluidos en la app; no se consultan en línea). Hasta 50.</summary>
    public static List<string> Validar(byte[] xml)
    {
        var errores = new List<string>();
        var opciones = new XmlReaderSettings { ValidationType = ValidationType.Schema, Schemas = Esquemas.Value };
        opciones.ValidationFlags |= XmlSchemaValidationFlags.ReportValidationWarnings;
        opciones.ValidationEventHandler += (_, e) =>
        {
            if (errores.Count < 50)
                errores.Add($"Línea {e.Exception.LineNumber}: {e.Message}");
        };

        using var lector = XmlReader.Create(new MemoryStream(xml), opciones);

        try
        {
            while (lector.Read())
            {
            }
        }
        catch (XmlException ex)
        {
            errores.Add(ex.Message);
        }

        return errores;
    }

    private static XmlSchemaSet CargarEsquemas()
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        Assembly ensamblado = typeof(XmlContabilidad).Assembly;

        // Primero los catálogos: los demás los importan por URL y aquí no se resuelve nada en línea.
        foreach (string nombre in new[] { "CatalogosParaEsqContE", "CatalogoCuentas_1_3", "BalanzaComprobacion_1_3", "PolizasPeriodo_1_3", "AuxiliarCtas_1_3" })
        {
            using Stream flujo = ensamblado.GetManifestResourceStream($"CFDIManager.Web.ContabilidadElectronica.{nombre}.xsd")
                ?? throw new InvalidOperationException($"Falta el esquema {nombre}.xsd en la aplicación.");
            set.Add(XmlSchema.Read(flujo, null)!);
        }

        set.Compile();
        return set;
    }

    /// <summary>El portal del SAT recibe cada XML comprimido en un ZIP con el mismo nombre.</summary>
    public static byte[] Comprimir(string nombreXml, byte[] xml)
    {
        using var memoria = new MemoryStream();

        using (var zip = new ZipArchive(memoria, ZipArchiveMode.Create, leaveOpen: true))
        {
            ZipArchiveEntry entrada = zip.CreateEntry(nombreXml, CompressionLevel.Optimal);
            using Stream destino = entrada.Open();
            destino.Write(xml);
        }

        return memoria.ToArray();
    }

    // ───────────── Auxiliares ─────────────

    private static byte[] Escribir(Action<XmlWriter> contenido, bool cambiarPipes = false)
    {
        var opciones = new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = false,
            NewLineHandling = NewLineHandling.Entitize
        };

        using var memoria = new MemoryStream();

        using (XmlWriter w = XmlWriter.Create(memoria, opciones))
        {
            w.WriteStartDocument();
            contenido(w);
            w.WriteEndDocument();
        }

        byte[] bytes = memoria.ToArray();

        // El portal cambia toda "|" por "-" en las pólizas (la cadena original del SAT usa "|" como separador).
        return cambiarPipes ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace('|', '-')) : bytes;
    }

    private static void Raiz(
        XmlWriter w, string prefijo, string elemento, string ns, string xsd, string rfc, int anio, int mes)
    {
        w.WriteStartElement(prefijo, elemento, ns);
        w.WriteAttributeString("xmlns", prefijo, null, ns);
        w.WriteAttributeString("xmlns", "xsi", null, Xsi);
        w.WriteAttributeString("xsi", "schemaLocation", Xsi, $"{ns} {Base}{xsd}");
        w.WriteAttributeString("Version", "1.3");
        w.WriteAttributeString("RFC", rfc);
        w.WriteAttributeString("Mes", mes.ToString("00", Inv));
        w.WriteAttributeString("Anio", anio.ToString(Inv));
    }

    private static void Solicitud(XmlWriter w, SolicitudContabilidad s)
    {
        w.WriteAttributeString("TipoSolicitud", s.Tipo);

        if (s.PideOrden && !string.IsNullOrWhiteSpace(s.NumOrden))
            w.WriteAttributeString("NumOrden", s.NumOrden.Trim().ToUpperInvariant());

        if (!s.PideOrden && !string.IsNullOrWhiteSpace(s.NumTramite))
            w.WriteAttributeString("NumTramite", s.NumTramite.Trim().ToUpperInvariant());
    }

    private static void Moneda(XmlWriter w, FilaSinube f, string campoMoneda, string campoCambio, int decimalesCambio = 2)
    {
        if (f.Texto(campoMoneda) is { Length: > 0 } moneda)
            w.WriteAttributeString("Moneda", moneda.Trim().ToUpperInvariant());

        if (f.Decimal(campoCambio) is decimal cambio)
            w.WriteAttributeString("TipCamb", Math.Round(cambio, decimalesCambio, MidpointRounding.AwayFromZero).ToString("0." + new string('0', decimalesCambio), Inv));
    }

    private static void Opcional(XmlWriter w, string atributo, string? valor, int maximo)
    {
        if (!string.IsNullOrWhiteSpace(valor))
            w.WriteAttributeString(atributo, Cortar(valor.Trim(), maximo));
    }

    private static string Importe(decimal valor) =>
        Math.Round(valor, 2, MidpointRounding.AwayFromZero).ToString("0.00", Inv);

    private static string Fecha(DateTime fecha) => fecha.ToString("yyyy-MM-dd", Inv);

    private static string Rfc(string? rfc) => (rfc ?? "").Trim().ToUpperInvariant();

    private static string Texto(string? valor, string siVacio) =>
        string.IsNullOrWhiteSpace(valor) ? siVacio : valor.Trim();

    private static string Cortar(string valor, int maximo) => valor.Length <= maximo ? valor : valor[..maximo];
}
