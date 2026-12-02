using ClosedXML.Excel;
using CFDIParser.Models;
using DocumentFormat.OpenXml.Packaging;
using S = DocumentFormat.OpenXml.Spreadsheet;

namespace CFDIManager.Web.Services.AdministracionXml;

/// <summary>
/// Reporte anual: todos los CFDI del año (emitidos o recibidos) sin importar los meses elegidos. Hojas:
/// Resumen Anual (KPIs, gráfico mensual, análisis por tipo, por trimestre y top 10 de contrapartes), Análisis Mensual
/// (enero a diciembre con totales, promedio, máximo y mínimo), Mensual por Cliente/Proveedor (neto de cada contraparte
/// mes por mes) y Detalle (la tabla de la que leen las fórmulas). Importes en MXN con el tipo de cambio del CFDI; los
/// cancelados se cuentan aparte y no suman.
/// </summary>
public static partial class ReporteGeneral
{
    private const string TablaAnual = "TblAnual";
    private const string HojaMensual = "Análisis Mensual";
    private const string RefMensual = "'Análisis Mensual'!";

    // Renglones fijos de Análisis Mensual: encabezado, enero a diciembre y los de resumen.
    private const int MesEncabezado = 5, MesPrimero = 6, MesUltimo = 17, MesTotal = 18, MesPromedio = 19, MesMaximo = 20, MesMinimo = 21;

    // Renglones fijos del Resumen Anual que usa el gráfico.
    private const int AnualBandaGrafico = 13, AnualAltoGrafico = 18;

    public static (byte[] Bytes, string Nombre) CrearAnual(IReadOnlyList<AdminXmlFilaDto> filas, string rfc, int anio, bool recibidos, string busqueda)
    {
        rfc = rfc.Trim().ToUpperInvariant();
        string contraparte = recibidos ? "Proveedor" : "Cliente";

        using var wb = new XLWorkbook();
        wb.Style.Font.FontName = "Segoe UI";

        // El orden de las hojas: el resumen al frente; Detalle al final (es la fuente).
        var resumen = wb.Worksheets.Add("Resumen Anual");
        var mensual = wb.Worksheets.Add(HojaMensual);
        var porContraparte = wb.Worksheets.Add($"Mensual por {contraparte}");
        EscribirDetalleAnual(wb, filas, recibidos, contraparte);

        var netos = NetosPorContraparte(filas, recibidos);
        EscribirMensual(mensual, rfc, anio, recibidos);
        EscribirMensualPorContraparte(porContraparte, netos, contraparte, recibidos);
        EscribirResumenAnual(resumen, filas, netos, rfc, anio, recibidos, contraparte, busqueda);

        resumen.SetTabActive().Select();
        wb.FullCalculationOnLoad = true;

        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        AgregarGraficoAnual(stream, recibidos);
        return (stream.ToArray(), $"{rfc} {(recibidos ? "Recibidas" : "Emitidas")} {anio} Reporte Anual.xlsx");
    }

    private static string TipoTexto(string tipo) => tipo switch
    {
        "I" => "Factura", "E" => "NotaCredito", "P" => "Pago", "T" => "Traslado", "N" => "Nomina", var t => t
    };

    // Menor valor distinto de cero de un rango (0 si todos son cero). SUMPRODUCT evalúa MIN como matriz sin fórmula
    // matricial ni funciones nuevas (MINIFS no existe en Excel 2016).
    private static string MenorSinCeros(string rango) =>
        $"IF(COUNTIF({rango},\"<>0\")=0,0,SUMPRODUCT(MIN({rango}+({rango}=0)*1E+15)))";

    private static bool EsCancelado(AdminXmlFilaDto x) => string.Equals(x.EstadoSat.Trim(), "cancelado", StringComparison.OrdinalIgnoreCase);

    // Pesos por unidad de la moneda del CFDI; sin tipo de cambio se toma 1.
    private static decimal FactorMxn(AdminXmlFilaDto x) =>
        x.Moneda.Trim().ToUpperInvariant() is "" or "MXN" or "XXX" || x.TipoCambio is not > 0 ? 1 : x.TipoCambio.Value;

    // El pago no trae importe en Total: lo pagado es MontoTotalPagos (en MXN).
    private static decimal TotalMxn(AdminXmlFilaDto x) => x.TipoCfdi == "P" ? x.MontoTotalPagos ?? 0 : x.Total * FactorMxn(x);

    private static (string Rfc, string Nombre) Contraparte(AdminXmlFilaDto x, bool recibidos) => recibidos
        ? (x.RfcEmisor.Trim().ToUpperInvariant(), x.NombreEmisor.Trim())
        : (x.RfcReceptor.Trim().ToUpperInvariant(), x.NombreReceptor.Trim());

    private sealed record NetoContraparte(string Rfc, string Nombre, int Facturas, decimal[] PorMes)
    {
        public decimal Total => PorMes.Sum();
    }

    /// <summary>Facturas menos notas de crédito vigentes de cada contraparte por mes, de mayor a menor neto anual.</summary>
    private static List<NetoContraparte> NetosPorContraparte(IReadOnlyList<AdminXmlFilaDto> filas, bool recibidos) =>
        filas.Where(x => x.TipoCfdi is "I" or "E" && !EsCancelado(x))
            .GroupBy(x => Contraparte(x, recibidos).Rfc)
            .Select(g =>
            {
                var porMes = new decimal[12];
                foreach (var x in g) porMes[x.FechaEmision.Month - 1] += (x.TipoCfdi == "E" ? -1 : 1) * TotalMxn(x);
                var nombre = g.OrderByDescending(x => x.FechaEmision).Select(x => Contraparte(x, recibidos).Nombre).FirstOrDefault(n => n != "") ?? "";
                return new NetoContraparte(g.Key, nombre, g.Count(x => x.TipoCfdi == "I"), porMes);
            })
            .OrderByDescending(c => c.Total).ThenBy(c => c.Rfc, StringComparer.Ordinal)
            .ToList();

    // ---------- Detalle ----------

    private static void EscribirDetalleAnual(XLWorkbook wb, IReadOnlyList<AdminXmlFilaDto> filas, bool recibidos, string contraparte)
    {
        var ws = wb.Worksheets.Add("Detalle");
        ws.SetTabColor(XLColor.FromHtml("#808080"));
        string[] columnas =
        [
            "Mes", "Nombre Mes", "Trimestre", "Tipo", "Estatus", $"RFC {contraparte}", $"Nombre {contraparte}", "Serie", "Folio", "UUID",
            "Fecha Emision", "UsoCFDI", "Metodo de Pago", "Forma de Pago", "Moneda", "Tipo de Cambio",
            "SubTotal", "Descuento", "IVA", "IEPS", "Ret IVA", "Ret ISR", "Total", "Estado SAT", "Archivo XML"
        ];
        for (var c = 0; c < columnas.Length; c++) ws.Cell(1, c + 1).Value = columnas[c];

        var r = 2;
        foreach (var x in filas.OrderBy(x => x.FechaEmision))
        {
            var fx = x.TipoCfdi == "P" ? 1 : FactorMxn(x);
            var (rfcC, nombreC) = Contraparte(x, recibidos);
            var mes = x.FechaEmision.Month;
            object?[] valores =
            [
                mes, Meses[mes - 1][..3], $"T{(mes - 1) / 3 + 1}", TipoTexto(x.TipoCfdi), EsCancelado(x) ? "Cancelado" : "Vigente",
                rfcC, nombreC, x.Serie, x.Folio, x.Uuid, x.FechaEmision, x.UsoCfdi, x.MetodoPago, x.FormaPago, x.Moneda, x.TipoCambio,
                x.Subtotal * fx, x.Descuento * fx, x.Iva * fx, x.Ieps * fx, x.RetIva * fx, x.RetIsr * fx, TotalMxn(x), x.EstadoSat, x.RutaXml
            ];
            for (var c = 0; c < valores.Length; c++)
                ws.Cell(r, c + 1).Value = valores[c] switch
                {
                    null => Blank.Value, decimal d => d, int i => i, DateTime f => f, var o => XLCellValue.FromObject(o, Inv)
                };
            r++;
        }

        // Una tabla de Excel necesita al menos una fila de datos.
        var tabla = ws.Range(1, 1, Math.Max(2, r - 1), columnas.Length).CreateTable(TablaAnual);
        tabla.Theme = XLTableTheme.TableStyleMedium2;
        tabla.ShowTotalsRow = true;
        tabla.Field("Mes").TotalsRowLabel = "Total";
        tabla.Field("UUID").TotalsRowFunction = XLTotalsRowFunction.Count;
        foreach (var campo in new[] { "SubTotal", "Descuento", "IVA", "IEPS", "Ret IVA", "Ret ISR", "Total" })
        {
            tabla.Field(campo).TotalsRowFunction = XLTotalsRowFunction.Sum;
            ws.Column(Array.IndexOf(columnas, campo) + 1).Style.NumberFormat.Format = Contable;
        }
        ws.Column(Array.IndexOf(columnas, "Fecha Emision") + 1).Style.NumberFormat.Format = "dd/mm/yyyy hh:mm";
        ws.Column(Array.IndexOf(columnas, "Tipo de Cambio") + 1).Style.NumberFormat.Format = "0.0000";
        ws.SheetView.FreezeRows(1);
        ws.Columns(1, columnas.Length).AdjustToContents(1, Math.Min(r, 300), 6, 50);
        ws.Column(Array.IndexOf(columnas, "Fecha Emision") + 1).Width = 17;
        foreach (var campo in new[] { "SubTotal", "Descuento", "IVA", "IEPS", "Ret IVA", "Ret ISR", "Total" })
            ws.Column(Array.IndexOf(columnas, campo) + 1).Width = 18;
    }

    // ---------- Análisis Mensual ----------

    private static void EscribirMensual(IXLWorksheet ws, string rfc, int anio, bool recibidos)
    {
        var fondo = recibidos ? "1E3A8A" : "0B2E4F";
        ws.SetTabColor(XLColor.FromHtml("#" + fondo));
        ws.ShowGridLines = false;
        ws.Style.Font.SetFontName("Segoe UI").Font.SetFontSize(9);
        ws.Column(1).Width = 2;
        ws.Column(2).Width = 30;
        ws.Columns(3, 21).Width = 15;
        ws.Row(2).Height = 30;
        ws.Row(MesEncabezado).Height = 36;

        Banda(ws, "B2:U2", $"ANÁLISIS MENSUAL {anio} · CFDI {(recibidos ? "RECIBIDOS" : "EMITIDOS")} · {rfc}", fondo, 14, bold: true);
        Banda(ws, "B3:U3", "Importes en MXN de CFDI vigentes · fuente: hoja Detalle", recibidos ? "2563EB" : "0084BE", 9, bold: false);

        const string t = TablaAnual;
        string Cuenta(string tipo, int mes) => $"COUNTIFS({t}[Mes],{mes},{t}[Tipo],\"{tipo}\",{t}[Estatus],\"Vigente\")";
        string Suma(string columna, string tipo, int mes) => $"SUMIFS({t}[{columna}],{t}[Mes],{mes},{t}[Tipo],\"{tipo}\",{t}[Estatus],\"Vigente\")";
        string Neto(string columna, int mes) => $"{Suma(columna, "Factura", mes)}-{Suma(columna, "NotaCredito", mes)}";

        string[] encabezados =
        [
            "MES", "FACTURAS", "FACTURADO", "NOTAS DE CRÉDITO", "IMPORTE NOTAS DE CRÉDITO", recibidos ? "COMPRA NETA" : "VENTA NETA",
            "% DEL AÑO", "VS. MES ANTERIOR", "NETO ACUMULADO", "BASE NETA (SUBTOTAL − DESC.)", "IVA NETO", "RETENCIONES NETAS",
            "PAGOS (REP)", "MONTO PAGADO", "NÓMINAS", "TOTAL NÓMINA", "TRASLADOS", "CANCELADOS", "IMPORTE CANCELADO", "CFDI DEL MES"
        ];
        for (var i = 0; i < encabezados.Length; i++) EncabezadoCxp(ws, ws.Cell(MesEncabezado, i + 2).Address.ToString()!, encabezados[i]);

        for (var m = 1; m <= 12; m++)
        {
            var r = MesPrimero + m - 1;
            ws.Cell(r, 2).Value = Meses[m - 1];
            ws.Cell(r, 3).FormulaA1 = Cuenta("Factura", m);
            ws.Cell(r, 4).FormulaA1 = Suma("Total", "Factura", m);
            ws.Cell(r, 5).FormulaA1 = Cuenta("NotaCredito", m);
            ws.Cell(r, 6).FormulaA1 = Suma("Total", "NotaCredito", m);
            ws.Cell(r, 7).FormulaA1 = $"D{r}-F{r}";
            ws.Cell(r, 8).FormulaA1 = $"IFERROR(G{r}/$G${MesTotal},0)";
            // Contra el valor absoluto del mes anterior: si fue negativo, subir sigue siendo crecimiento.
            ws.Cell(r, 9).FormulaA1 = m == 1 ? "\"\"" : $"IF(G{r - 1}=0,\"\",(G{r}-G{r - 1})/ABS(G{r - 1}))";
            ws.Cell(r, 10).FormulaA1 = $"SUM($G${MesPrimero}:G{r})";
            ws.Cell(r, 11).FormulaA1 = $"{Neto("SubTotal", m)}-({Neto("Descuento", m)})";
            ws.Cell(r, 12).FormulaA1 = Neto("IVA", m);
            ws.Cell(r, 13).FormulaA1 = $"{Neto("Ret IVA", m)}+{Neto("Ret ISR", m)}";
            ws.Cell(r, 14).FormulaA1 = Cuenta("Pago", m);
            ws.Cell(r, 15).FormulaA1 = Suma("Total", "Pago", m);
            ws.Cell(r, 16).FormulaA1 = Cuenta("Nomina", m);
            ws.Cell(r, 17).FormulaA1 = Suma("Total", "Nomina", m);
            ws.Cell(r, 18).FormulaA1 = Cuenta("Traslado", m);
            ws.Cell(r, 19).FormulaA1 = $"COUNTIFS({t}[Mes],{m},{t}[Estatus],\"Cancelado\")";
            ws.Cell(r, 20).FormulaA1 = $"SUMIFS({t}[Total],{t}[Mes],{m},{t}[Estatus],\"Cancelado\")";
            ws.Cell(r, 21).FormulaA1 = $"COUNTIFS({t}[Mes],{m})";
        }

        string Rango(int c) => $"{ws.Cell(MesPrimero, c).Address}:{ws.Cell(MesUltimo, c).Address}";
        var conResumen = Enumerable.Range(3, 19).Where(c => c is not (8 or 9 or 10)).ToArray();

        ws.Cell(MesTotal, 2).Value = $"TOTAL {anio}";
        ws.Cell(MesPromedio, 2).Value = "PROMEDIO (meses con movimiento)";
        ws.Cell(MesMaximo, 2).Value = "MÁXIMO";
        ws.Cell(MesMinimo, 2).Value = "MÍNIMO (meses con movimiento)";
        foreach (var c in conResumen)
        {
            ws.Cell(MesTotal, c).FormulaA1 = $"SUM({Rango(c)})";
            ws.Cell(MesPromedio, c).FormulaA1 = $"IFERROR(AVERAGEIF({Rango(c)},\"<>0\"),0)";
            ws.Cell(MesMaximo, c).FormulaA1 = $"MAX({Rango(c)})";
            // El menor distinto de cero, aunque sea negativo (neto con más NC que facturas).
            ws.Cell(MesMinimo, c).FormulaA1 = MenorSinCeros(Rango(c));
        }
        ws.Cell(MesTotal, 8).FormulaA1 = $"SUM({Rango(8)})";
        ws.Cell(MesTotal, 10).FormulaA1 = $"G{MesTotal}";

        ws.Range(MesTotal, 2, MesTotal, 21).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin).Border.SetTopBorderColor(Color(fondo))
            .Fill.SetBackgroundColor(Color(recibidos ? "E0E7FF" : "DDEBF7"));
        ws.Range(MesPromedio, 2, MesMinimo, 21).Style.Font.SetItalic().Font.SetFontColor(Color("404040"));

        foreach (var c in new[] { 4, 6, 7, 10, 11, 12, 13, 15, 17, 20 })
            ws.Range(MesPrimero, c, MesMinimo, c).Style.NumberFormat.Format = Moneda;
        foreach (var c in new[] { 3, 5, 14, 16, 18, 19, 21 })
            ws.Range(MesPrimero, c, MesMinimo, c).Style.NumberFormat.SetFormat("#,##0").Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(MesPrimero, 8, MesTotal, 9).Style.NumberFormat.SetFormat("0.0%").Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(MesPromedio, 3, MesPromedio, 21).Style.NumberFormat.Format = Moneda;
        foreach (var c in new[] { 3, 5, 14, 16, 18, 19, 21 }) ws.Cell(MesPromedio, c).Style.NumberFormat.Format = "#,##0.0";

        ws.Range(MesPrimero, 2, MesUltimo, 21).AddConditionalFormat().WhenIsTrue("MOD(ROW(),2)=0").Fill.SetBackgroundColor(Color("F1F5F9"));
        ws.Range(Rango(4)).AddConditionalFormat().DataBar(Color(recibidos ? "60A5FA" : "00A0DC")).LowestValue().HighestValue();
        ws.Range(Rango(7)).AddConditionalFormat().DataBar(Color(recibidos ? "A855F7" : "66CFF7")).LowestValue().HighestValue();
        ws.Range(Rango(9)).AddConditionalFormat().ColorScale()
            .Minimum(XLCFContentType.Number, -0.2, Color("FECACA")).Midpoint(XLCFContentType.Number, 0, Color("FFFFFF")).Maximum(XLCFContentType.Number, 0.2, Color("BBF7D0"));
        ws.Range(Rango(8)).AddConditionalFormat().ColorScale().LowestValue(Color("FFFFFF")).HighestValue(Color(recibidos ? "C7D2FE" : "9FDCF5"));

        ws.SheetView.Freeze(MesEncabezado, 2);
    }

    // ---------- Mensual por contraparte ----------

    private static void EscribirMensualPorContraparte(IXLWorksheet ws, List<NetoContraparte> netos, string contraparte, bool recibidos)
    {
        ws.SetTabColor(XLColor.FromHtml(recibidos ? "#2563EB" : "#00B0F0"));
        string[] columnas = [$"RFC {contraparte}", $"Nombre {contraparte}", .. Meses.Select(m => m[..3]), "Total", "% del año", "Meses con movimiento"];
        for (var c = 0; c < columnas.Length; c++) ws.Cell(1, c + 1).Value = columnas[c];

        var r = 2;
        foreach (var n in netos)
        {
            ws.Cell(r, 1).Value = n.Rfc;
            ws.Cell(r, 2).Value = n.Nombre;
            for (var m = 0; m < 12; m++) ws.Cell(r, 3 + m).Value = n.PorMes[m];
            ws.Cell(r, 15).FormulaA1 = $"SUM(C{r}:N{r})";
            r++;
        }
        var ultima = Math.Max(2, r - 1);
        for (var i = 2; i < r; i++)
        {
            ws.Cell(i, 16).FormulaA1 = $"IFERROR(O{i}/SUM($O$2:$O${ultima}),0)";
            ws.Cell(i, 17).FormulaA1 = $"COUNTIF(C{i}:N{i},\"<>0\")";
        }

        var tabla = ws.Range(1, 1, ultima, columnas.Length).CreateTable(recibidos ? "TblProveedoresMes" : "TblClientesMes");
        tabla.Theme = XLTableTheme.TableStyleMedium2;
        tabla.ShowTotalsRow = true;
        tabla.Field(columnas[0]).TotalsRowLabel = "Total";
        foreach (var c in columnas[2..15]) tabla.Field(c).TotalsRowFunction = XLTotalsRowFunction.Sum;
        ws.Range(1, 3, ultima + 1, 15).Style.NumberFormat.Format = Contable;
        ws.Range(2, 16, ultima, 16).Style.NumberFormat.Format = "0.0%";
        ws.Range(2, 17, ultima, 17).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        if (r > 2)
            ws.Range(2, 3, ultima, 14).AddConditionalFormat().ColorScale()
                .LowestValue(Color("FFFFFF")).HighestValue(Color(recibidos ? "93C5FD" : "7DD3FC"));
        ws.SheetView.Freeze(1, 2);
        ws.Columns(1, 2).AdjustToContents(1, Math.Min(r, 300), 8, 45);
        ws.Columns(3, 15).Width = 19;
        ws.Columns(16, 17).Width = 12;
    }

    // ---------- Resumen Anual ----------

    private static void EscribirResumenAnual(IXLWorksheet ws, IReadOnlyList<AdminXmlFilaDto> filas, List<NetoContraparte> netos,
        string rfc, int anio, bool recibidos, string contraparte, string busqueda)
    {
        var fondo = recibidos ? "1E3A8A" : "0B2E4F";
        var claro = recibidos ? "2563EB" : "0084BE";
        ws.SetTabColor(XLColor.FromHtml("#" + fondo));
        ws.ShowGridLines = false;
        ws.Style.Font.SetFontName("Segoe UI").Font.SetFontSize(9);
        ws.Column(1).Width = 2;
        ws.Columns(2, 11).Width = 16;
        ws.Column(12).Width = 2;
        ws.Row(2).Height = 32;
        ws.Row(3).Height = 18;

        const string M = RefMensual;
        string neto = recibidos ? "COMPRA NETA" : "VENTA NETA";
        Banda(ws, "B2:K2", $"REPORTE ANUAL {anio} · CFDI {(recibidos ? "RECIBIDOS" : "EMITIDOS")}", fondo, 15, bold: true);
        Banda(ws, "B3:K3", null, claro, 9, bold: false);
        var vigentes = filas.Count(x => !EsCancelado(x));
        ws.Cell("B3").Value = $"{(recibidos ? "Receptor" : "Emisor")} {rfc} · {filas.Count:#,##0} CFDI ({vigentes:#,##0} vigentes)" +
                              (string.IsNullOrWhiteSpace(busqueda) ? "" : $" · búsqueda: \"{busqueda.Trim()}\"") + " · importes en MXN";

        // ---------- KPIs: dos renglones de cinco tarjetas de dos columnas ----------
        string G = $"{M}$G${MesPrimero}:$G${MesUltimo}";
        string B = $"{M}$B${MesPrimero}:$B${MesUltimo}";
        string menor = MenorSinCeros(G);
        string[] azules = recibidos ? ["0F2A6B", "17399A", "2563EB"] : ["003A55", "00587F", "0084BE"];
        string[] rojos = ["7F0000", "A80000", "C00000"];
        string[] verdes = ["14532D", "166534", "15803D"];
        string[] morados = ["3B0F63", "5B1BA0", "7C3AED"];
        string[] ambar = ["78350F", "92400E", "B45309"];
        string[] grises = ["1F2937", "374151", "4B5563"];

        var tarjetas = new (string Titulo, string Valor, string Sub, string Formato, string[] Tonos)[]
        {
            ("TOTAL FACTURADO", $"{M}D{MesTotal}", $"TEXT({M}C{MesTotal},\"#,##0\")&\" facturas vigentes\"", Moneda, azules),
            ("NOTAS DE CRÉDITO", $"-{M}F{MesTotal}", $"IFERROR(TEXT({M}F{MesTotal}/{M}D{MesTotal},\"0.0%\"),\"0.0%\")&\" del facturado · \"&{M}E{MesTotal}&\" NC\"", Moneda, rojos),
            (neto, $"{M}G{MesTotal}", $"\"Base \"&TEXT({M}K{MesTotal},\"$#,##0\")", Moneda, verdes),
            ("PROMEDIO MENSUAL", $"{M}G{MesPromedio}", $"COUNTIF({G},\"<>0\")&\" meses con movimiento\"", Moneda, azules),
            ("IVA NETO", $"{M}L{MesTotal}", $"\"Retenciones \"&TEXT({M}M{MesTotal},\"$#,##0\")", Moneda, morados),
            ("MEJOR MES", $"IF(MAX({G})=0,\"—\",INDEX({B},MATCH(MAX({G}),{G},0)))", $"TEXT(MAX({G}),\"$#,##0\")", "General", verdes),
            ("MES MÁS BAJO", $"IFERROR(INDEX({B},MATCH({menor},{G},0)),\"—\")", $"IFERROR(TEXT({menor},\"$#,##0\"),\"\")", "General", ambar),
            ("2º SEMESTRE VS. 1º", $"IFERROR(SUM({M}G12:G17)/SUM({M}G6:G11)-1,\"—\")",
                $"\"1º \"&TEXT(SUM({M}G6:G11),\"$#,##0\")&\" · 2º \"&TEXT(SUM({M}G12:G17),\"$#,##0\")", "+0.0%;-0.0%;0.0%", morados),
            (recibidos ? "PROVEEDORES" : "CLIENTES", $"{netos.Count}",
                netos.Count == 0 ? "\"sin facturas vigentes\"" : $"\"Top 10: \"&TEXT(IFERROR({netos.Take(10).Sum(n => n.Total).ToString(Inv)}/{M}G{MesTotal},0),\"0.0%\")&\" del neto\"", "#,##0", azules),
            ("CANCELADOS", $"{M}S{MesTotal}", $"TEXT({M}T{MesTotal},\"$#,##0\")&\" cancelado\"", "#,##0", grises),
        };

        for (var i = 0; i < tarjetas.Length; i++)
        {
            var k = tarjetas[i];
            var fila = i < 5 ? 5 : 9;
            var col = 2 + (i % 5) * 2;
            for (var j = 0; j < 3; j++)
            {
                ws.Range(fila + j, col, fila + j, col + 1).Merge().Style.Fill.SetBackgroundColor(Color(k.Tonos[j])).Font.SetFontColor(XLColor.White)
                    .Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center).Alignment.SetVertical(XLAlignmentVerticalValues.Center);
            }
            ws.Cell(fila, col).Value = k.Titulo;
            ws.Cell(fila, col).Style.Font.SetFontSize(8).Font.SetBold();
            ws.Cell(fila + 1, col).FormulaA1 = k.Valor;
            ws.Cell(fila + 1, col).Style.Font.SetFontSize(13).Font.SetBold().NumberFormat.Format = k.Formato;
            ws.Cell(fila + 2, col).FormulaA1 = k.Sub;
            ws.Cell(fila + 2, col).Style.Font.SetFontSize(7.5);
        }
        foreach (var fila in new[] { 5, 9 }) ws.Row(fila).Height = 16;
        foreach (var fila in new[] { 6, 10 }) ws.Row(fila).Height = 24;
        foreach (var fila in new[] { 7, 11 }) ws.Row(fila).Height = 16;
        ws.Row(8).Height = 6;
        ws.Row(12).Height = 8;

        // ---------- Gráfico mensual (lo agrega AgregarGraficoAnual) ----------
        Banda(ws, $"B{AnualBandaGrafico}:K{AnualBandaGrafico}", $"FACTURADO, NOTAS DE CRÉDITO Y {neto} POR MES", fondo, 9, bold: true);

        // ---------- Análisis anual por tipo ----------
        const string t = TablaAnual;
        var r = AnualBandaGrafico + AnualAltoGrafico + 2;
        Banda(ws, $"B{r}:K{r}", "ANÁLISIS ANUAL POR TIPO DE CFDI (VIGENTES)", fondo, 9, bold: true);
        r++;
        string[] encTipo = ["TIPO", "CFDI", "SUBTOTAL", "DESCUENTO", "IVA", "IEPS", "RET. IVA", "RET. ISR", "TOTAL", "CANCELADOS"];
        string[] colTipo = ["", "", "SubTotal", "Descuento", "IVA", "IEPS", "Ret IVA", "Ret ISR", "Total", ""];
        for (var i = 0; i < encTipo.Length; i++) EncabezadoCxp(ws, ws.Cell(r, 2 + i).Address.ToString()!, encTipo[i]);
        ws.Row(r).Height = 22;
        var primeraTipo = r + 1;
        foreach (var (tipo, etiqueta) in new[] { ("Factura", "Facturas"), ("NotaCredito", "Notas de crédito"), ("Pago", "Pagos (monto pagado)"), ("Traslado", "Traslados"), ("Nomina", "Nómina") })
        {
            r++;
            ws.Cell(r, 2).Value = etiqueta;
            ws.Cell(r, 3).FormulaA1 = $"COUNTIFS({t}[Tipo],\"{tipo}\",{t}[Estatus],\"Vigente\")";
            for (var c = 4; c <= 10; c++)
                ws.Cell(r, c).FormulaA1 = $"SUMIFS({t}[{colTipo[c - 2]}],{t}[Tipo],\"{tipo}\",{t}[Estatus],\"Vigente\")";
            ws.Cell(r, 11).FormulaA1 = $"COUNTIFS({t}[Tipo],\"{tipo}\",{t}[Estatus],\"Cancelado\")";
        }
        r++;
        ws.Cell(r, 2).Value = $"{neto} (Facturas − NC)";
        for (var c = 4; c <= 10; c++) ws.Cell(r, c).FormulaA1 = $"{ws.Cell(primeraTipo, c).Address}-{ws.Cell(primeraTipo + 1, c).Address}";
        ws.Range(r, 2, r, 11).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin).Border.SetTopBorderColor(Color(fondo));
        ws.Range(primeraTipo, 4, r, 10).Style.NumberFormat.Format = Moneda;
        ws.Range(primeraTipo, 3, r, 3).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(primeraTipo, 11, r, 11).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(primeraTipo, 2, r - 1, 11).AddConditionalFormat().WhenIsTrue("MOD(ROW(),2)=0").Fill.SetBackgroundColor(Color("F1F5F9"));

        // ---------- Por trimestre ----------
        r += 3;
        Banda(ws, $"B{r}:K{r}", "ANÁLISIS POR TRIMESTRE", fondo, 9, bold: true);
        r++;
        string[] encTrim = ["TRIMESTRE", "FACTURAS", "FACTURADO", "NOTAS DE CRÉDITO", neto, "% DEL AÑO", "VS. TRIM. ANTERIOR", "IVA NETO", "CANCELADOS", "CFDI"];
        for (var i = 0; i < encTrim.Length; i++) EncabezadoCxp(ws, ws.Cell(r, 2 + i).Address.ToString()!, encTrim[i]);
        ws.Row(r).Height = 22;
        var primeraTrim = r + 1;
        string[] nombresTrim = ["T1 · ENE – MAR", "T2 · ABR – JUN", "T3 · JUL – SEP", "T4 · OCT – DIC"];
        for (var q = 0; q < 4; q++)
        {
            r++;
            var (desde, hasta) = (MesPrimero + q * 3, MesPrimero + q * 3 + 2);
            string S(string col) => $"SUM({M}{col}{desde}:{col}{hasta})";
            ws.Cell(r, 2).Value = nombresTrim[q];
            ws.Cell(r, 3).FormulaA1 = S("C");
            ws.Cell(r, 4).FormulaA1 = S("D");
            ws.Cell(r, 5).FormulaA1 = S("F");
            ws.Cell(r, 6).FormulaA1 = $"D{r}-E{r}";
            ws.Cell(r, 7).FormulaA1 = $"IFERROR(F{r}/{M}G{MesTotal},0)";
            ws.Cell(r, 8).FormulaA1 = q == 0 ? "\"\"" : $"IF(F{r - 1}=0,\"\",(F{r}-F{r - 1})/ABS(F{r - 1}))";
            ws.Cell(r, 9).FormulaA1 = S("L");
            ws.Cell(r, 10).FormulaA1 = S("S");
            ws.Cell(r, 11).FormulaA1 = S("U");
        }
        r++;
        ws.Cell(r, 2).Value = $"TOTAL {anio}";
        foreach (var c in new[] { 3, 4, 5, 6, 7, 9, 10, 11 })
            ws.Cell(r, c).FormulaA1 = $"SUM({ws.Cell(primeraTrim, c).Address}:{ws.Cell(r - 1, c).Address})";
        ws.Range(r, 2, r, 11).Style.Font.SetBold().Border.SetTopBorder(XLBorderStyleValues.Thin).Border.SetTopBorderColor(Color(fondo));
        ws.Range(primeraTrim, 4, r, 6).Style.NumberFormat.Format = Moneda;
        ws.Range(primeraTrim, 9, r, 9).Style.NumberFormat.Format = Moneda;
        ws.Range(primeraTrim, 7, r, 8).Style.NumberFormat.SetFormat("0.0%").Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        foreach (var c in new[] { 3, 10, 11 }) ws.Range(primeraTrim, c, r, c).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Range(primeraTrim, 6, r - 1, 6).AddConditionalFormat().DataBar(Color(recibidos ? "A855F7" : "66CFF7")).LowestValue().HighestValue();
        ws.Range(primeraTrim, 8, r - 1, 8).AddConditionalFormat().ColorScale()
            .Minimum(XLCFContentType.Number, -0.2, Color("FECACA")).Midpoint(XLCFContentType.Number, 0, Color("FFFFFF")).Maximum(XLCFContentType.Number, 0.2, Color("BBF7D0"));

        // ---------- Top 10 contrapartes ----------
        r += 3;
        Banda(ws, $"B{r}:K{r}", $"TOP 10 {(recibidos ? "PROVEEDORES" : "CLIENTES")} DEL AÑO ({neto})", fondo, 9, bold: true);
        r++;
        EncabezadoCxp(ws, $"B{r}", "#");
        EncabezadoCxp(ws, $"C{r}", "RFC");
        EncabezadoCxp(ws, $"D{r}:F{r}", "NOMBRE");
        EncabezadoCxp(ws, $"G{r}", "FACTURAS");
        EncabezadoCxp(ws, $"H{r}", neto);
        EncabezadoCxp(ws, $"I{r}", "% DEL AÑO");
        EncabezadoCxp(ws, $"J{r}", "% ACUMULADO");
        EncabezadoCxp(ws, $"K{r}", "MESES CON MOVIMIENTO");
        ws.Row(r).Height = 22;
        var primeraTop = r + 1;
        var top = netos.Take(10).ToList();
        for (var i = 0; i < top.Count; i++)
        {
            r++;
            var n = top[i];
            ws.Cell(r, 2).Value = i + 1;
            ws.Cell(r, 3).Value = n.Rfc;
            ws.Range(r, 4, r, 6).Merge();
            ws.Cell(r, 4).Value = n.Nombre;
            ws.Cell(r, 7).Value = n.Facturas;
            ws.Cell(r, 8).Value = n.Total;
            ws.Cell(r, 9).FormulaA1 = $"IFERROR(H{r}/{M}$G${MesTotal},0)";
            ws.Cell(r, 10).FormulaA1 = $"SUM($I${primeraTop}:I{r})";
            ws.Cell(r, 11).Value = n.PorMes.Count(v => v != 0);
        }
        if (top.Count == 0)
        {
            r++;
            ws.Range(r, 2, r, 11).Merge().FirstCell().Value = $"Sin facturas vigentes en {anio}.";
        }
        else
        {
            ws.Range(primeraTop, 8, r, 8).Style.NumberFormat.Format = Moneda;
            ws.Range(primeraTop, 9, r, 10).Style.NumberFormat.Format = "0.0%";
            foreach (var c in new[] { 2, 7, 9, 10, 11 }) ws.Range(primeraTop, c, r, c).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Range(primeraTop, 2, r, 11).AddConditionalFormat().WhenIsTrue("MOD(ROW(),2)=0").Fill.SetBackgroundColor(Color("F1F5F9"));
            ws.Range(primeraTop, 8, r, 8).AddConditionalFormat().DataBar(Color(recibidos ? "60A5FA" : "00A0DC")).LowestValue().HighestValue();
        }

        r += 2;
        var nota = ws.Range(r, 2, r, 11).Merge();
        nota.FirstCell().Value = $"Generado por CFDI Manager el {DateTime.Now:dd/MM/yyyy HH:mm} · Fuente: hojas {HojaMensual} y Detalle. " +
                                 "Neto = facturas − notas de crédito vigentes, en MXN con el tipo de cambio del CFDI; los cancelados no suman.";
        nota.Style.Font.SetFontSize(8).Font.SetFontColor(Color("808080")).Alignment.SetWrapText();
        ws.Row(r).Height = 24;
    }

    private static void AgregarGraficoAnual(MemoryStream stream, bool recibidos)
    {
        using var doc = SpreadsheetDocument.Open(stream, true);
        var wbPart = doc.WorkbookPart!;
        var resumen = (WorksheetPart)wbPart.GetPartById(wbPart.Workbook.Sheets!.Elements<S.Sheet>().Single(x => x.Name == "Resumen Anual").Id!);

        const string hoja = "'Análisis Mensual'";
        (string Columna, string Color)[] series = recibidos
            ? [("D", "2563EB"), ("F", "C2410C"), ("G", "7C3AED")]
            : [("D", "0084BE"), ("F", "C00000"), ("G", "00B0F0")];

        var xmlSeries = string.Concat(series.Select((s, i) => $"""
            <c:ser><c:idx val="{i}"/><c:order val="{i}"/><c:tx><c:strRef><c:f>{hoja}!${s.Columna}${MesEncabezado}</c:f></c:strRef></c:tx>
            <c:spPr><a:solidFill><a:srgbClr val="{s.Color}"/></a:solidFill></c:spPr><c:invertIfNegative val="0"/>
            <c:cat><c:strRef><c:f>{hoja}!$B${MesPrimero}:$B${MesUltimo}</c:f></c:strRef></c:cat>
            <c:val><c:numRef><c:f>{hoja}!${s.Columna}${MesPrimero}:${s.Columna}${MesUltimo}</c:f></c:numRef></c:val></c:ser>
            """));
        // La línea del neto acumulado, en el eje secundario.
        var acumulado = $"""
            <c:ser><c:idx val="3"/><c:order val="3"/><c:tx><c:strRef><c:f>{hoja}!$J${MesEncabezado}</c:f></c:strRef></c:tx>
            <c:spPr><a:ln w="28575"><a:solidFill><a:srgbClr val="{(recibidos ? "CA8A04" : "15803D")}"/></a:solidFill></a:ln></c:spPr>
            <c:marker><c:symbol val="circle"/><c:size val="5"/></c:marker>
            <c:cat><c:strRef><c:f>{hoja}!$B${MesPrimero}:$B${MesUltimo}</c:f></c:strRef></c:cat>
            <c:val><c:numRef><c:f>{hoja}!$J${MesPrimero}:$J${MesUltimo}</c:f></c:numRef></c:val><c:smooth val="0"/></c:ser>
            """;
        const string texto = """<c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr sz="800"><a:solidFill><a:srgbClr val="595959"/></a:solidFill></a:defRPr></a:pPr><a:endParaRPr lang="es-MX"/></a:p></c:txPr>""";
        const string linea = """<c:spPr><a:ln w="9525"><a:solidFill><a:srgbClr val="D9D9D9"/></a:solidFill></a:ln></c:spPr>""";
        const string numero = """<c:numFmt formatCode="&quot;$&quot;#,##0" sourceLinked="0"/>""";

        var dibujo = resumen.AddNewPart<DrawingsPart>();
        var grafico = dibujo.AddNewPart<ChartPart>();
        Escribir(grafico, $"""
            <c:chartSpace xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
            <c:roundedCorners val="0"/>
            <c:chart><c:autoTitleDeleted val="1"/>
            <c:plotArea><c:layout/>
            <c:barChart><c:barDir val="col"/><c:grouping val="clustered"/><c:varyColors val="0"/>{xmlSeries}
            <c:gapWidth val="80"/><c:axId val="61001"/><c:axId val="61002"/></c:barChart>
            <c:lineChart><c:grouping val="standard"/><c:varyColors val="0"/>{acumulado}<c:marker val="1"/><c:axId val="61003"/><c:axId val="61004"/></c:lineChart>
            <c:catAx><c:axId val="61001"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="b"/><c:numFmt formatCode="General" sourceLinked="1"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="low"/>{linea}{texto}<c:crossAx val="61002"/><c:crosses val="autoZero"/><c:auto val="1"/><c:lblAlgn val="ctr"/><c:lblOffset val="100"/><c:tickLblSkip val="1"/><c:noMultiLvlLbl val="0"/></c:catAx>
            <c:valAx><c:axId val="61002"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="l"/><c:majorGridlines>{linea}</c:majorGridlines>{numero}<c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/><c:spPr><a:ln><a:noFill/></a:ln></c:spPr>{texto}<c:crossAx val="61001"/><c:crosses val="autoZero"/><c:crossBetween val="between"/></c:valAx>
            <c:catAx><c:axId val="61003"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="1"/><c:axPos val="b"/><c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/><c:crossAx val="61004"/><c:crosses val="autoZero"/><c:auto val="1"/><c:lblAlgn val="ctr"/><c:lblOffset val="100"/><c:noMultiLvlLbl val="0"/></c:catAx>
            <c:valAx><c:axId val="61004"/><c:scaling><c:orientation val="minMax"/></c:scaling><c:delete val="0"/><c:axPos val="r"/>{numero}<c:majorTickMark val="none"/><c:minorTickMark val="none"/><c:tickLblPos val="nextTo"/><c:spPr><a:ln><a:noFill/></a:ln></c:spPr>{texto}<c:crossAx val="61003"/><c:crosses val="max"/><c:crossBetween val="between"/></c:valAx>
            <c:spPr><a:noFill/></c:spPr>
            </c:plotArea>
            <c:legend><c:legendPos val="t"/><c:overlay val="0"/>{texto}</c:legend>
            <c:plotVisOnly val="1"/><c:dispBlanksAs val="gap"/>
            </c:chart>
            <c:spPr><a:solidFill><a:srgbClr val="FFFFFF"/></a:solidFill><a:ln w="9525"><a:solidFill><a:srgbClr val="D9D9D9"/></a:solidFill></a:ln></c:spPr>
            </c:chartSpace>
            """);
        // Debajo de la banda del gráfico, de B a K (columnas 1 a 11, base 0).
        Escribir(dibujo, $"""
            <xdr:wsDr xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing" xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
            <xdr:twoCellAnchor editAs="oneCell"><xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{AnualBandaGrafico}</xdr:row><xdr:rowOff>38100</xdr:rowOff></xdr:from><xdr:to><xdr:col>11</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{AnualBandaGrafico + AnualAltoGrafico}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
            <xdr:graphicFrame macro=""><xdr:nvGraphicFramePr><xdr:cNvPr id="2" name="g_anual"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr><xdr:xfrm><a:off x="0" y="0"/><a:ext cx="0" cy="0"/></xdr:xfrm>
            <a:graphic><a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/chart"><c:chart xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships" r:id="{dibujo.GetIdOfPart(grafico)}"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>
            </xdr:wsDr>
            """);
        InsertarDibujo(resumen, resumen.GetIdOfPart(dibujo));
    }
}
