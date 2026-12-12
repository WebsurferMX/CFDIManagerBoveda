using System.Globalization;
using ClosedXML.Excel;
using CFDIParser.Models;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>Excel de una evaluación de riesgo: hoja Resumen (módulos y hallazgos) y una hoja por regla con sus CFDI.</summary>
public static class ExcelRiesgo
{
    private static readonly CultureInfo Mx = new("es-MX");
    private const string Moneda = "\"$\"#,##0.00";

    public static byte[] Generar(EvaluacionRiesgoDto e, string rfc, string nombre, IReadOnlyDictionary<long, List<HallazgoCfdiDto>> cfdi)
    {
        using var libro = new XLWorkbook();
        libro.Style.Font.FontName = "Segoe UI";
        libro.Style.Font.FontSize = 10;

        IXLWorksheet ws = libro.AddWorksheet("Resumen");
        string periodo = new DateTime(e.Anio, e.Mes, 1).ToString("MMMM yyyy", Mx).ToUpper(Mx);
        ws.Cell("A1").Value = $"RIESGO FISCAL · {periodo} · {rfc} {nombre}";
        ws.Cell("A1").Style.Font.Bold = true;
        ws.Cell("A1").Style.Font.FontSize = 12;
        ws.Cell("A2").Value = $"Puntaje {e.Puntaje:N2} · {e.Semaforo} · esquema {e.Esquema}" +
                              (e.Regimen is { Length: > 0 } r ? $" (régimen {r})" : "") +
                              $" · penalización {e.Penalizacion:N2} · evaluado el {e.Fecha:dd/MM/yyyy HH:mm}" +
                              (e.Usuario is { Length: > 0 } u ? $" por {u}" : $" ({e.Origen.ToLower(Mx)})");
        ws.Cell("A2").Style.Fill.BackgroundColor = Color(e.Semaforo);

        int fila = 4;
        Encabezado(ws, fila, "Módulo", "Puntaje (S)", "Peso", "Aporta");
        foreach (EvaluacionModuloDto m in e.Modulos.OrderBy(m => m.ModuloId))
        {
            fila++;
            ws.Cell(fila, 1).Value = $"{m.ModuloId}. {m.Nombre}";
            ws.Cell(fila, 2).Value = m.Puntaje;
            ws.Cell(fila, 3).Value = m.Peso;
            ws.Cell(fila, 3).Style.NumberFormat.Format = "0.00%";
            ws.Cell(fila, 4).Value = Math.Round(m.Puntaje * m.Peso, 2);
        }

        fila += 2;
        Encabezado(ws, fila, "Regla", "Nombre", "Valor", "Puntos", "Penalización", "Monto", "CFDI", "Clave", "Mensaje");
        foreach (HallazgoRiesgoDto h in Ordenados(e))
        {
            fila++;
            ws.Cell(fila, 1).Value = h.ReglaId;
            ws.Cell(fila, 2).Value = h.NombreRegla;
            ws.Cell(fila, 3).Value = h.Valor;
            ws.Cell(fila, 4).Value = h.Puntos;
            ws.Cell(fila, 5).Value = h.Penalizacion;
            if (h.Monto is decimal monto)
            {
                ws.Cell(fila, 6).Value = monto;
                ws.Cell(fila, 6).Style.NumberFormat.Format = Moneda;
            }
            ws.Cell(fila, 7).Value = h.NumCfdi;
            ws.Cell(fila, 8).Value = h.Clave ?? "";
            ws.Cell(fila, 9).Value = h.Mensaje;
            if (h.Critico)
                ws.Range(fila, 1, fila, 9).Style.Font.FontColor = XLColor.FromHtml("#b91c1c");
        }

        ws.Columns(1, 8).AdjustToContents();
        ws.Column(9).Width = 120;
        ws.Column(9).Style.Alignment.WrapText = true;

        foreach (HallazgoRiesgoDto h in Ordenados(e))
        {
            if (!cfdi.TryGetValue(h.HallazgoId, out List<HallazgoCfdiDto>? lista) || lista.Count == 0)
                continue;

            IXLWorksheet hoja = libro.AddWorksheet(h.ReglaId);
            hoja.Cell("A1").Value = $"{h.ReglaId} · {h.NombreRegla}";
            hoja.Cell("A1").Style.Font.Bold = true;
            hoja.Cell("A2").Value = h.Mensaje;
            Encabezado(hoja, 4, "UUID", "Monto", "Detalle");
            int f = 4;
            foreach (HallazgoCfdiDto c in lista)
            {
                f++;
                hoja.Cell(f, 1).Value = c.Uuid;
                if (c.Monto is decimal m)
                {
                    hoja.Cell(f, 2).Value = m;
                    hoja.Cell(f, 2).Style.NumberFormat.Format = Moneda;
                }
                hoja.Cell(f, 3).Value = c.Detalle ?? "";
            }

            hoja.Column(1).Width = 40;
            hoja.Column(2).Width = 16;
            hoja.Column(3).Width = 110;
            hoja.SheetView.FreezeRows(4);
        }

        using var ms = new MemoryStream();
        libro.SaveAs(ms);
        return ms.ToArray();
    }

    private static IEnumerable<HallazgoRiesgoDto> Ordenados(EvaluacionRiesgoDto e) =>
        e.Hallazgos.OrderBy(h => h.ModuloId).ThenBy(h => h.ReglaId);

    private static void Encabezado(IXLWorksheet ws, int fila, params string[] titulos)
    {
        for (int i = 0; i < titulos.Length; i++)
            ws.Cell(fila, i + 1).Value = titulos[i];

        IXLRange r = ws.Range(fila, 1, fila, titulos.Length);
        r.Style.Font.Bold = true;
        r.Style.Font.FontColor = XLColor.White;
        r.Style.Fill.BackgroundColor = XLColor.FromHtml("#334155");
    }

    private static XLColor Color(string semaforo) => semaforo switch
    {
        "ROJO" => XLColor.FromHtml("#fee2e2"),
        "AMARILLO" => XLColor.FromHtml("#fef9c3"),
        _ => XLColor.FromHtml("#dcfce7")
    };
}
