using ClosedXML.Excel;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CFDIManager.Web.Services.Exportacion;

/// <summary>Cómo se escribe una columna: texto, número, fecha dd/MM/yyyy, sentido de opinión (color por resultado) o clave (RFC, UUID).</summary>
public enum TipoColumna { Texto, Numero, Fecha, Sentido, Clave }

/// <summary>Columna de una tabla exportable. <paramref name="AnchoPdf"/> en puntos; null reparte lo que sobra.</summary>
public sealed record ColumnaExportable(string Titulo, TipoColumna Tipo = TipoColumna.Texto, float? AnchoPdf = null);

/// <summary>
/// Tabla que se ve en pantalla, lista para bajarse en Excel o PDF con el mismo formato en toda la app:
/// encabezado azul, filtros y primera fila fija en Excel; carta horizontal, renglones alternados y
/// "Página N de M" en PDF. Cada pantalla arma sus columnas y renglones (como texto, tal como se ven).
/// </summary>
public sealed class TablaExportable
{
    public required string Titulo { get; init; }

    /// <summary>Base del nombre de archivo; se le agrega la fecha y la extensión.</summary>
    public required string NombreArchivo { get; init; }

    public required IReadOnlyList<ColumnaExportable> Columnas { get; init; }

    public required IReadOnlyList<IReadOnlyList<string>> Renglones { get; init; }

    /// <summary>Texto bajo el título del PDF (empresa, periodo…); la cuenta y la fecha se agregan solas.</summary>
    public string? Subtitulo { get; init; }

    /// <summary>Logos para la esquina del PDF (rutas a PNG en disco), con su fondo si lo necesitan.</summary>
    public IReadOnlyList<(string Ruta, string? Fondo)> Logos { get; init; } = [];
}

public static class ExportadorTabla
{
    public const string TipoExcel = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    public const string TipoPdf = "application/pdf";

    private const string Azul = "#113859";

    public static (byte[] Contenido, string Nombre) Excel(TablaExportable tabla)
    {
        using var libro = new XLWorkbook();
        IXLWorksheet hoja = libro.AddWorksheet(NombreHoja(tabla.Titulo));
        int columnas = tabla.Columnas.Count;

        for (int i = 0; i < columnas; i++)
            hoja.Cell(1, i + 1).Value = tabla.Columnas[i].Titulo;

        IXLRange encabezado = hoja.Range(1, 1, 1, columnas);
        encabezado.Style.Font.Bold = true;
        encabezado.Style.Font.FontColor = XLColor.White;
        encabezado.Style.Fill.BackgroundColor = XLColor.FromHtml(Azul);

        int fila = 2;

        foreach (IReadOnlyList<string> renglon in tabla.Renglones)
        {
            for (int i = 0; i < columnas; i++)
                Escribir(hoja.Cell(fila, i + 1), tabla.Columnas[i].Tipo, i < renglon.Count ? renglon[i] : "");

            fila++;
        }

        if (fila > 2)
            hoja.Range(1, 1, fila - 1, columnas).SetAutoFilter();

        hoja.SheetView.FreezeRows(1);
        hoja.Columns(1, columnas).AdjustToContents(1, Math.Max(fila - 1, 1), 6, 70);

        using var memoria = new MemoryStream();
        libro.SaveAs(memoria);
        return (memoria.ToArray(), $"{tabla.NombreArchivo}_{DateTime.Now:yyyyMMdd_HHmm}.xlsx");
    }

    public static (byte[] Contenido, string Nombre) Pdf(TablaExportable tabla)
    {
        List<(byte[] Imagen, string? Fondo)> logos = tabla.Logos
            .Where(l => File.Exists(l.Ruta))
            .Select(l => (File.ReadAllBytes(l.Ruta), l.Fondo))
            .ToList();

        string detalle = $"{tabla.Renglones.Count} renglón(es) · {DateTime.Now:dd/MM/yyyy HH:mm}";

        byte[] pdf = FuentesPdf.Generar(() => Document.Create(doc => doc.Page(pagina =>
        {
            pagina.Size(PageSizes.Letter.Landscape());
            pagina.Margin(24);
            pagina.DefaultTextStyle(t => t.FontSize(7.5f).FontColor("#1f2937"));

            pagina.Header().PaddingBottom(8).Row(fila =>
            {
                fila.RelativeItem().Column(c =>
                {
                    c.Item().Text(tabla.Titulo).FontSize(12).Bold().FontColor(Azul);
                    c.Item().Text(tabla.Subtitulo is { Length: > 0 } s ? $"{s} · {detalle}" : detalle).FontSize(8).FontColor("#64748b");
                });

                foreach ((byte[] imagen, string? fondo) in logos)
                {
                    IContainer caja = fila.ConstantItem(44).PaddingLeft(6).AlignMiddle().Height(20);
                    if (fondo is not null)
                        caja = caja.Background(fondo).Padding(2);

                    caja.Image(imagen).FitArea();
                }
            });

            pagina.Content().Table(t =>
            {
                t.ColumnsDefinition(c =>
                {
                    foreach (ColumnaExportable col in tabla.Columnas)
                    {
                        if (col.AnchoPdf is float ancho) c.ConstantColumn(ancho);
                        else c.RelativeColumn();
                    }
                });

                t.Header(h =>
                {
                    foreach (ColumnaExportable col in tabla.Columnas)
                        h.Cell().Background(Azul).Padding(3).Text(col.Titulo).FontColor(Colors.White).Bold();
                });

                int numero = 0;

                foreach (IReadOnlyList<string> renglon in tabla.Renglones)
                {
                    string fondo = numero++ % 2 == 1 ? "#f8fafc" : "#ffffff";

                    for (int i = 0; i < tabla.Columnas.Count; i++)
                    {
                        string valor = i < renglon.Count ? renglon[i] : "";
                        TextBlockDescriptor texto = t.Cell()
                            .Background(fondo).BorderBottom(0.5f).BorderColor("#e2e8f0").PaddingVertical(3).PaddingHorizontal(3)
                            .Text(valor);

                        switch (tabla.Columnas[i].Tipo)
                        {
                            case TipoColumna.Sentido:
                                texto.Bold().FontColor(ColorSentido(valor));
                                break;
                            case TipoColumna.Clave:
                                // Sin Courier: QuestPDF ya no usa fuentes del sistema y una que falte detiene el PDF.
                                texto.FontColor("#334155").LetterSpacing(0.02f);
                                break;
                        }
                    }
                }
            });

            pagina.Footer().AlignRight().Text(t =>
            {
                t.DefaultTextStyle(s => s.FontSize(7).FontColor("#94a3b8"));
                t.Span("CFDI Manager · Página ");
                t.CurrentPageNumber();
                t.Span(" de ");
                t.TotalPages();
            });
        })).GeneratePdf());

        return (pdf, $"{tabla.NombreArchivo}_{DateTime.Now:yyyyMMdd_HHmm}.pdf");
    }

    private static void Escribir(IXLCell celda, TipoColumna tipo, string valor)
    {
        switch (tipo)
        {
            case TipoColumna.Numero when decimal.TryParse(valor, out decimal n):
                celda.Value = n;
                break;

            case TipoColumna.Fecha when DateTime.TryParseExact(valor, "dd/MM/yyyy", null, System.Globalization.DateTimeStyles.None, out DateTime f):
                celda.Value = f;
                celda.Style.DateFormat.Format = "dd/MM/yyyy";
                break;

            case TipoColumna.Sentido when valor != "":
                celda.Value = valor;
                celda.Style.Font.Bold = true;
                celda.Style.Font.FontColor = XLColor.FromHtml(ColorSentido(valor));
                break;

            default:
                celda.Value = valor;
                break;
        }
    }

    /// <summary>Mismos colores que los chips de las opiniones en pantalla; ACTIVO (estatus en el padrón) va en verde.</summary>
    private static string ColorSentido(string sentido) => sentido switch
    {
        "POSITIVO" or "ACTIVO" => "#15803d",
        "NEGATIVO" => "#b91c1c",
        "SIN OBLIGACIONES" or "NO INSCRITO" => "#3730a3",
        "" or "—" => "#1f2937",
        _ => "#b45309"
    };

    /// <summary>Excel no admite \ / ? * [ ] : en el nombre de hoja ni más de 31 caracteres.</summary>
    private static string NombreHoja(string titulo)
    {
        string limpio = new(titulo.Where(c => c is not ('\\' or '/' or '?' or '*' or '[' or ']' or ':')).ToArray());
        return limpio.Length > 31 ? limpio[..31] : limpio == "" ? "Hoja1" : limpio;
    }
}
