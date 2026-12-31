using ClosedXML.Excel;

namespace CFDIManager.Web.Services.Sinube.GrupoBh;

/// <summary>Resultado de una carga: un renglón por empresa, lado (clientes o proveedores) y mes.</summary>
public sealed class ReporteGrupoBh
{
    public DateTime Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public string Origen { get; set; } = "";
    public string Estado { get; set; } = "";

    /// <summary>A quién se mandó el reporte, o por qué no salió.</summary>
    public string Correo { get; set; } = "";

    public List<FilaGrupoBh> Filas { get; set; } = [];

    public int PorSubir => Filas.Sum(f => f.PorSubir);
    public int Subidos => Filas.Sum(f => f.Subidos);
    public int PorRevisar => Filas.Sum(f => f.PorRevisar);
    public int ConAviso => Filas.Count(f => f.Aviso != "");
}

public sealed class FilaGrupoBh
{
    public long EmpresaId { get; set; }
    public string Rfc { get; set; } = "";
    public string Empresa { get; set; } = "";
    public bool Clientes { get; set; }
    public DateTime Periodo { get; set; }

    /// <summary>XML del periodo en la bóveda (en clientes sin nómina).</summary>
    public int Xml { get; set; }

    public int YaEnSinube { get; set; }
    public int PorSubir { get; set; }

    /// <summary>No se pudo revisar o enviar (sin acceso, SINUBE no contestó, se detuvo…).</summary>
    public string Aviso { get; set; } = "";

    public List<DetalleGrupoBh> Detalle { get; set; } = [];

    public int Subidos => Detalle.Count(d => d.Estatus == "OK");
    public int PorRevisar => Detalle.Count(d => d.RequiereRevision);
    public string Lado => Clientes ? "Clientes" : "Proveedores";
}

public sealed class DetalleGrupoBh
{
    /// <summary>Los de SinubeEnvioDto más BORRADO, SIN UUID y FOLIO, que la carga automática no envía.</summary>
    public string Estatus { get; set; } = "";

    public string Tipo { get; set; } = "";
    public string Serie { get; set; } = "";
    public string Folio { get; set; } = "";
    public DateTime? Fecha { get; set; }
    public string Rfc { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string Mensaje { get; set; } = "";

    public bool RequiereRevision => Estatus is not ("OK" or "OMITIDO" or "NOMINA");
}

public static class ReporteGrupoBhExcel
{
    public const string TipoContenido = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public static string Nombre(ReporteGrupoBh r) => $"GrupoBH_SINUBE_{r.Inicio:yyyyMMdd_HHmm}.xlsx";

    public static byte[] Generar(ReporteGrupoBh r)
    {
        using var libro = new XLWorkbook();

        Hoja(libro, "Resumen", $"Grupo BH · Carga a SINUBE · {r.Inicio:dd/MM/yyyy HH:mm} · {r.Origen} · {r.Estado}",
            [("RFC", 16), ("Empresa", 34), ("Lado", 13), ("Periodo", 10), ("XML", 9), ("Ya en SINUBE", 13), ("Por subir", 11),
             ("Subidos", 10), ("Por revisar", 12), ("Aviso", 60)],
            r.Filas.Select(f => new XLCellValue[]
                { f.Rfc, f.Empresa, f.Lado, f.Periodo.ToString("yyyy-MM"), f.Xml, f.YaEnSinube, f.PorSubir, f.Subidos, f.PorRevisar, f.Aviso }));

        Hoja(libro, "Detalle", "Comprobantes enviados y por revisar",
            [("RFC empresa", 16), ("Empresa", 30), ("Lado", 13), ("Periodo", 10), ("Resultado", 12), ("Tipo", 7), ("Serie", 10), ("Folio", 14),
             ("Fecha", 12), ("RFC", 16), ("Nombre", 36), ("UUID", 38), ("Mensaje", 80)],
            r.Filas.SelectMany(f => f.Detalle.OrderByDescending(d => d.RequiereRevision).Select(d => new XLCellValue[]
                { f.Rfc, f.Empresa, f.Lado, f.Periodo.ToString("yyyy-MM"), d.Estatus, d.Tipo, d.Serie, d.Folio,
                  d.Fecha is DateTime fecha ? fecha.Date : Blank.Value, d.Rfc, d.Nombre, d.Uuid, d.Mensaje })));

        using var ms = new MemoryStream();
        libro.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Hoja(XLWorkbook libro, string nombre, string titulo, (string Titulo, double Ancho)[] columnas, IEnumerable<XLCellValue[]> renglones)
    {
        IXLWorksheet hoja = libro.AddWorksheet(nombre);
        hoja.Cell(1, 1).Value = titulo;
        hoja.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(13);

        for (int i = 0; i < columnas.Length; i++)
        {
            hoja.Cell(3, i + 1).Value = columnas[i].Titulo;
            hoja.Column(i + 1).Width = columnas[i].Ancho;
        }

        IXLRange encabezado = hoja.Range(3, 1, 3, columnas.Length);
        encabezado.Style.Fill.BackgroundColor = XLColor.FromHtml("#1E3A5F");
        encabezado.Style.Font.SetBold().Font.SetFontColor(XLColor.White);

        int fila = 4;

        foreach (XLCellValue[] valores in renglones)
        {
            for (int i = 0; i < valores.Length; i++)
            {
                IXLCell celda = hoja.Cell(fila, i + 1);
                celda.Value = valores[i];

                if (valores[i].IsDateTime)
                    celda.Style.DateFormat.Format = "dd/MM/yyyy";
            }

            fila++;
        }

        hoja.Range(3, 1, Math.Max(fila - 1, 3), columnas.Length).SetAutoFilter();
        hoja.SheetView.FreezeRows(3);
    }
}
