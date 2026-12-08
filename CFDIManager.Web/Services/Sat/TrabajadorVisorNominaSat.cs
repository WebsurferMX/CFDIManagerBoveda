using System.Globalization;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Un trabajador en el visor de nómina del patrón del SAT ("Consultar información de un trabajador"): su
/// "Acumulado Anual por Patrón" (Home/Consulta, árbol de conceptos) y su "Detalle mensual" (Home/DetalleMensualCFDIParametros).
/// </summary>
public sealed class TrabajadorVisorNominaSat
{
    public string Rfc { get; init; } = "";
    public string Nombre { get; init; } = "";

    /// <summary>Árbol del Acumulado Anual por Patrón; vacío si el SAT no tiene información del RFC con este patrón.</summary>
    public List<NodoVisorNominaSat> Arbol { get; init; } = [];

    public DetalleMensualSat? Mensual { get; init; }

    public string HtmlAcumulado { get; init; } = "";
    public string HtmlMensual { get; init; } = "";

    public bool ConDatos => Arbol.Count > 0 || Mensual is { Filas.Count: > 0 };

    public static TrabajadorVisorNominaSat Leer(string rfc, string htmlAcumulado, string htmlMensual)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(htmlAcumulado);
        DetalleMensualSat? mensual = htmlMensual == "" ? null : DetalleMensualSat.Leer(htmlMensual);

        return new TrabajadorVisorNominaSat
        {
            Rfc = mensual?.Rfc is { Length: > 0 } r ? r : rfc.Trim().ToUpperInvariant(),
            Nombre = mensual?.Nombre is { Length: > 0 } n ? n : NombreDelAcumulado(doc),
            Arbol = VisorNominaSat.LeerArbol(doc),
            Mensual = mensual,
            HtmlAcumulado = htmlAcumulado,
            HtmlMensual = htmlMensual
        };
    }

    // "RFC del contribuyente | Nombre del contribuyente" y abajo sus datos; el nombre es el segundo dato.
    private static string NombreDelAcumulado(HtmlDocument doc)
    {
        HtmlNode? titulo = doc.DocumentNode.SelectNodes("//*[normalize-space(text())='Nombre del contribuyente']")?.FirstOrDefault();
        HtmlNode? fila = titulo?.ParentNode?.NextSibling;
        while (fila is not null && fila.NodeType != HtmlNodeType.Element)
            fila = fila.NextSibling;

        var datos = fila?.Elements("div").Select(d => HtmlEntity.DeEntitize(d.InnerText).Trim()).Where(t => t != "").ToList() ?? [];
        return datos.Count > 1 ? datos[1] : "";
    }

    /// <summary>Renglón del Detalle mensual por su concepto (busca también en los hijos), o null.</summary>
    public FilaMensualSat? Fila(string concepto)
    {
        FilaMensualSat? Buscar(IEnumerable<FilaMensualSat> filas)
        {
            foreach (FilaMensualSat f in filas)
            {
                if (string.Equals(f.Concepto.Trim(), concepto, StringComparison.OrdinalIgnoreCase))
                    return f;
                if (Buscar(f.Hijos) is FilaMensualSat h)
                    return h;
            }
            return null;
        }

        return Mensual is null ? null : Buscar(Mensual.Filas);
    }

    /// <summary>Valor del concepto en el ejercicio (mes 0) o en el mes 1..12 que trae el Detalle mensual; 0 si no está.</summary>
    public decimal Valor(string concepto, int mes = 0)
    {
        if (Fila(concepto) is not FilaMensualSat f)
            return 0;

        string texto = mes == 0 ? f.Total
            : Mensual!.Meses.FindIndex(m => m.Equals(Abreviaturas[mes - 1], StringComparison.OrdinalIgnoreCase)) is int i and >= 0 && i < f.Meses.Count ? f.Meses[i]
            : "";

        return decimal.TryParse(texto.Replace("$", "").Replace(",", "").Replace(" ", ""), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal v) ? v : 0;
    }

    private static readonly string[] Abreviaturas = ["ENE", "FEB", "MAR", "ABR", "MAY", "JUN", "JUL", "AGO", "SEP", "OCT", "NOV", "DIC"];
}
