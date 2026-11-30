using ClosedXML.Excel;
using CFDIParser.Models;

namespace CFDIManager.Web.Services.AdministracionXml;

/// <summary>
/// "Resumen general" de Administración de XML: un Excel con una hoja por empresa (nombre de la hoja = RFC) con la
/// cantidad, subtotal y total por tipo de comprobante del periodo, de emitidos y de recibidos, con el formato de la
/// hoja Resumen de Exportaciones.
/// </summary>
public static class ResumenGeneral
{
    public sealed record Empresa(
        EmpresaDto Datos,
        List<(string Tipo, int Cantidad, decimal Subtotal, decimal Total)> Emitidos,
        List<(string Tipo, int Cantidad, decimal Subtotal, decimal Total)> Recibidos);

    private static readonly (string Tipo, string Nombre)[] Tipos =
        [("I", "Ingresos"), ("N", "Nómina"), ("E", "Egresos"), ("T", "Traslados"), ("P", "Pagos")];

    public static byte[] Generar(IReadOnlyList<Empresa> empresas, string periodo)
    {
        using var libro = new XLWorkbook();
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Empresa e in empresas)
        {
            string nombre = NombreHoja(e.Datos.Rfc, usados);
            string clave = new string(nombre.Where(char.IsLetterOrDigit).ToArray());
            IXLWorksheet hoja = libro.Worksheets.Add(nombre);
            hoja.ShowGridLines = false;

            hoja.Cell("A1").Value = "Empresa";
            hoja.Cell("B1").Value = e.Datos.NombreParaMostrar;
            hoja.Cell("A2").Value = "RFC";
            hoja.Cell("B2").Value = e.Datos.Rfc;
            hoja.Cell("A3").Value = "Periodo";
            hoja.Cell("B3").Value = periodo;
            hoja.Range("A1:A3").Style.Font.Bold = true;

            Bloque(hoja, 5, "CFDI EMITIDOS", "#1D4ED8", e.Emitidos, "Emitidos_" + clave);
            Bloque(hoja, 16, "CFDI RECIBIDOS", "#B91C1C", e.Recibidos, "Recibidos_" + clave);

            hoja.Columns("A:D").AdjustToContents();
        }

        using var memoria = new MemoryStream();
        libro.SaveAs(memoria);
        return memoria.ToArray();
    }

    // Título, registros y la tabla de tipos: ocupa 10 renglones desde "fila".
    private static void Bloque(IXLWorksheet hoja, int fila, string titulo, string color,
        List<(string Tipo, int Cantidad, decimal Subtotal, decimal Total)> filas, string tabla)
    {
        IXLRange banda = hoja.Range(fila, 1, fila, 4).Merge();
        banda.Value = titulo;
        banda.Style.Font.Bold = true;
        banda.Style.Font.FontSize = 17;
        banda.Style.Font.FontColor = XLColor.White;
        banda.Style.Fill.BackgroundColor = XLColor.FromHtml(color);
        banda.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        hoja.Cell(fila + 1, 1).Value = "Registros";
        hoja.Cell(fila + 1, 2).Value = filas.Sum(f => f.Cantidad);

        int encabezado = fila + 3;
        hoja.Cell(encabezado, 1).Value = "Tipo";
        hoja.Cell(encabezado, 2).Value = "Cantidad";
        hoja.Cell(encabezado, 3).Value = "Subtotal";
        hoja.Cell(encabezado, 4).Value = "Total";

        for (int i = 0; i < Tipos.Length; i++)
        {
            var grupo = filas.Where(f => f.Tipo == Tipos[i].Tipo).ToList();
            int r = encabezado + 1 + i;
            hoja.Cell(r, 1).Value = Tipos[i].Nombre;
            hoja.Cell(r, 2).Value = grupo.Sum(f => f.Cantidad);
            hoja.Cell(r, 3).Value = grupo.Sum(f => f.Subtotal);
            hoja.Cell(r, 4).Value = grupo.Sum(f => f.Total);
        }

        int ultima = encabezado + Tipos.Length;
        // El nombre de una tabla de Excel es único en el libro y solo admite letras, números y "_".
        hoja.Range(encabezado, 1, ultima, 4).CreateTable(tabla);
        hoja.Range(encabezado + 1, 3, ultima, 4).Style.NumberFormat.Format = "$#,##0.00";
    }

    // Excel: máximo 31 caracteres, sin : \ / ? * [ ] y sin repetir (sin distinguir mayúsculas).
    private static string NombreHoja(string rfc, HashSet<string> usados)
    {
        string limpio = new string((rfc ?? "").Trim().Where(c => !":\\/?*[]".Contains(c)).ToArray());
        if (limpio == "") limpio = "Empresa";
        if (limpio.Length > 28) limpio = limpio[..28];

        string nombre = limpio;
        for (int n = 2; !usados.Add(nombre); n++)
            nombre = $"{limpio}_{n}";

        return nombre;
    }
}
