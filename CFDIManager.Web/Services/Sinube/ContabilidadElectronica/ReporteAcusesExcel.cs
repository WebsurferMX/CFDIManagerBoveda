using ClosedXML.Excel;
using CFDIManager.Web.Services.Sat;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>
/// Excel de la consulta de acuses con el formato del "Exportar Excel" del SAT: logo, título "Consulta Acuses" con la empresa,
/// encabezado gris y renglones centrados. Además, filtros y encabezado fijo como los demás reportes de la aplicación.
/// </summary>
public static class ReporteAcusesExcel
{
    private const string Fuente = "Arial";
    private const int FilaEncabezado = 4;

    private static readonly (string Titulo, double Ancho)[] Columnas =
    [
        ("No.", 6), ("Período", 11), ("Motivo", 17), ("Tipo de Documento", 26), ("Tipo de Envío", 17),
        ("Nombre de Archivo", 27), ("Folio", 26), ("Fecha de Recepción", 21), ("Estatus", 12)
    ];

    public static byte[] Generar(IReadOnlyList<AcuseContabilidadSat> acuses, string razonSocial, string rfc, string? logo)
    {
        using var libro = new XLWorkbook();
        IXLWorksheet hoja = libro.AddWorksheet("Consulta Acuses");
        hoja.Style.Font.FontName = Fuente;
        hoja.Style.Font.FontSize = 8;
        hoja.ShowGridLines = false;
        int ultima = Columnas.Length;

        for (int i = 0; i < ultima; i++)
            hoja.Column(i + 1).Width = Columnas[i].Ancho;

        // Encabezado del reporte: logo, título y empresa, con una línea abajo.
        hoja.Row(1).Height = 14;
        hoja.Row(2).Height = 28;

        if (logo is not null && File.Exists(logo))
            hoja.AddPicture(logo).MoveTo(hoja.Cell(1, 1), 4, 6).WithSize(86, 27);

        // Como el SAT: el título sobre la columna de Tipo de Documento y, a su derecha, la razón social y el RFC de la
        // empresa consultada, en la misma línea (desde Tipo de Envío hasta Folio).
        IXLCell titulo = hoja.Cell(2, 4);
        titulo.Value = "Consulta Acuses";
        titulo.Style.Font.FontSize = 15;
        titulo.Style.Font.Bold = true;
        titulo.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        titulo.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        IXLRange contribuyente = hoja.Range(2, 5, 2, 7).Merge();
        contribuyente.Value = $"{razonSocial} {rfc}".Trim();
        contribuyente.Style.Font.FontSize = 11;
        contribuyente.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
        contribuyente.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        contribuyente.Style.Alignment.Indent = 1;

        hoja.Range(2, 1, 2, ultima).Style.Border.BottomBorder = XLBorderStyleValues.Thin;
        hoja.Range(2, 1, 2, ultima).Style.Border.BottomBorderColor = XLColor.FromHtml("#808080");

        // Encabezado de columnas en gris, como el del SAT.
        hoja.Row(FilaEncabezado).Height = 30;

        for (int i = 0; i < ultima; i++)
            hoja.Cell(FilaEncabezado, i + 1).Value = Columnas[i].Titulo;

        IXLRange encabezado = hoja.Range(FilaEncabezado, 1, FilaEncabezado, ultima);
        encabezado.Style.Fill.BackgroundColor = XLColor.FromHtml("#D3D3D3");
        encabezado.Style.Font.Bold = true;
        encabezado.Style.Font.FontSize = 10;
        encabezado.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        encabezado.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;

        int fila = FilaEncabezado + 1;

        foreach (AcuseContabilidadSat a in acuses)
        {
            hoja.Cell(fila, 1).Value = fila - FilaEncabezado;
            hoja.Cell(fila, 2).Value = $"{a.Anio}-{a.Mes:00}";
            hoja.Cell(fila, 3).Value = a.Motivo;
            hoja.Cell(fila, 4).Value = a.TipoArchivo;
            hoja.Cell(fila, 5).Value = a.TipoEnvio;
            hoja.Cell(fila, 6).Value = a.NombreArchivo.ToUpperInvariant();
            hoja.Cell(fila, 7).SetValue(a.Folio); // texto: 22 dígitos no caben en un número

            if (a.FechaRecepcion is DateTime recepcion)
            {
                hoja.Cell(fila, 8).Value = recepcion;
                hoja.Cell(fila, 8).Style.DateFormat.Format = "dd/MM/yyyy HH:mm:ss";
            }

            hoja.Cell(fila, 9).Value = a.Estatus;
            fila++;
        }

        IXLRange tabla = hoja.Range(FilaEncabezado, 1, Math.Max(fila - 1, FilaEncabezado), ultima);
        tabla.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        tabla.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        tabla.Style.Border.OutsideBorderColor = XLColor.FromHtml("#D9D9D9");
        tabla.Style.Border.InsideBorderColor = XLColor.FromHtml("#D9D9D9");

        if (fila > FilaEncabezado + 1)
        {
            IXLRange datos = hoja.Range(FilaEncabezado + 1, 1, fila - 1, ultima);
            datos.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            datos.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            tabla.SetAutoFilter();
        }

        hoja.SheetView.FreezeRows(FilaEncabezado);
        hoja.PageSetup.PageOrientation = XLPageOrientation.Landscape;
        hoja.PageSetup.FitToPages(1, 0);
        hoja.PageSetup.SetRowsToRepeatAtTop(FilaEncabezado, FilaEncabezado);

        using var memoria = new MemoryStream();
        libro.SaveAs(memoria);
        return memoria.ToArray();
    }
}
