using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Un renglón del "Detalle mensual" del visor de nómina del SAT: concepto, signo ((–), (+), (=) o vacío), total y un importe
/// por mes, con los textos tal como los presenta el SAT. Un padre (sección que se contrae) trae sus renglones en Hijos.
/// </summary>
public sealed record FilaMensualSat(string Clave, string Concepto, string Signo, string Total, List<string> Meses, List<FilaMensualSat> Hijos)
{
    public bool EsPadre => Clave != "";
}

/// <summary>
/// Pantalla "Detalle mensual" del visor de nómina del SAT (Home/DetalleMensualCFDIParametros): encabezado (trabajadores,
/// comprobantes vigentes y cancelados, periodo) y la tabla de conceptos por mes.
/// </summary>
public sealed class DetalleMensualSat
{
    public string Rfc { get; init; } = "";
    public string Nombre { get; init; } = "";
    public string Trabajadores { get; init; } = "";
    public string Vigentes { get; init; } = "";
    public string Cancelados { get; init; } = "";
    public string Informacion { get; init; } = "";

    /// <summary>Encabezados de los meses que trae el SAT (ENE, FEB… hasta el último mes con información).</summary>
    public List<string> Meses { get; init; } = [];

    public List<FilaMensualSat> Filas { get; init; } = [];

    /// <summary>Lee la pantalla; null si no trae la tabla del detalle mensual.</summary>
    public static DetalleMensualSat? Leer(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return null;

        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        HtmlNode? encabezadoTabla = doc.DocumentNode.SelectSingleNode("//div[contains(@class,'table_detail-th')]");
        if (encabezadoTabla is null)
            return null;

        // Encabezado: RFC y nombre en el primer table_detail-tbody; trabajadores, vigentes, cancelados y periodo en el segundo.
        var cuerpos = (doc.DocumentNode.SelectNodes("//div[contains(@class,'table_detail-tbody')]") ?? Enumerable.Empty<HtmlNode>())
            .Select(c => c.Elements("div").Select(Texto).ToList()).ToList();
        string Dato(int cuerpo, int i) => cuerpo < cuerpos.Count && i < cuerpos[cuerpo].Count ? cuerpos[cuerpo][i] : "";

        // CONCEPTO, TOTAL y un bloque con un div por mes.
        var meses = encabezadoTabla.Elements("div").Skip(2).FirstOrDefault()?
            .SelectNodes(".//div[contains(@class,'columna-mensual')]")?.Select(Texto).Where(t => t != "").ToList() ?? [];

        HtmlNode raiz = encabezadoTabla.ParentNode ?? doc.DocumentNode;
        return new DetalleMensualSat
        {
            Rfc = Dato(0, 0),
            Nombre = Dato(0, 1),
            Trabajadores = Dato(1, 0),
            Vigentes = Dato(1, 1),
            Cancelados = Dato(1, 2),
            Informacion = Dato(1, 3),
            Meses = meses,
            Filas = LeerFilas(doc, raiz, null, meses.Count)
        };
    }

    // Un padre es div#titulos-X (sus hijos en div#panelSeccion-X) y una hoja es div.table_detail-tcell; cada uno pertenece
    // al panelSeccion-* más cercano que lo contiene. Sus celdas: [0] ícono, [1] concepto, [2] total, [3…] meses.
    private static List<FilaMensualSat> LeerFilas(HtmlDocument doc, HtmlNode contenedor, HtmlNode? panel, int meses)
    {
        var filas = new List<FilaMensualSat>();

        foreach (HtmlNode e in contenedor.Descendants("div"))
        {
            bool padre = e.Id?.StartsWith("titulos-", StringComparison.Ordinal) == true;
            bool hoja = !padre && Clases(e).Contains("table_detail-tcell");
            if (!padre && !hoja || PanelDe(e) != panel)
                continue;

            var celdas = e.Elements("div").ToList();
            string signo = celdas.Skip(2).Select(c => c.Elements("div").FirstOrDefault(d => Clases(d).Contains("col-xs-1")))
                .Where(s => s is not null).Select(s => Texto(s!)).FirstOrDefault() ?? "";
            string Valor(int i) => i < celdas.Count ? ValorCelda(celdas[i]) : "";

            string clave = padre ? e.Id!["titulos-".Length..] : "";
            HtmlNode? subpanel = padre ? doc.GetElementbyId($"panelSeccion-{clave}") : null;
            filas.Add(new FilaMensualSat(
                clave,
                Valor(1),
                signo,
                Valor(2),
                Enumerable.Range(3, meses).Select(Valor).ToList(),
                subpanel is null ? [] : LeerFilas(doc, subpanel, subpanel, meses)));
        }

        return filas;
    }

    // Texto de la celda sin el signo (div.col-xs-1), que va en su propia columna.
    private static string ValorCelda(HtmlNode celda) =>
        HtmlEntity.DeEntitize(string.Concat(celda.ChildNodes.Where(n => !Clases(n).Contains("col-xs-1")).Select(n => n.InnerText))).Trim();

    private static HtmlNode? PanelDe(HtmlNode e) =>
        e.Ancestors("div").FirstOrDefault(a => a.Id?.StartsWith("panelSeccion-", StringComparison.Ordinal) == true);

    private static string[] Clases(HtmlNode e) =>
        e.GetAttributeValue("class", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static string Texto(HtmlNode n) => HtmlEntity.DeEntitize(n.InnerText).Trim();
}
