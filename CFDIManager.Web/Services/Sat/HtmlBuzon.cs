using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// HTML de un comunicado del Buzón Tributario reducido a lo que da formato (párrafos, negritas, listas y tablas), para
/// mostrarlo en la app como lo muestra el SAT. Se queda solo con etiquetas de una lista fija y sin atributos: los
/// estilos del SAT (Noto Sans 12pt, colores, fondos) se descartan y la alineación pasa a una clase. Las etiquetas que no
/// están en la lista se quitan dejando su texto (span, a, font…); script, style y similares se quitan completas.
/// </summary>
public static class HtmlBuzon
{
    private static readonly HashSet<string> Permitidas =
        ["p", "br", "strong", "b", "em", "i", "u", "ol", "ul", "li", "table", "thead", "tbody", "tr", "td", "th", "div", "h1", "h2", "h3", "h4"];

    private static readonly HashSet<string> Prohibidas =
        ["script", "style", "iframe", "object", "embed", "img", "input", "button", "select", "textarea", "form", "noscript", "svg", "math", "link", "meta", "colgroup", "col"];

    private static readonly HashSet<string> Vacias = ["br"];

    /// <summary>HTML limpio del contenido del nodo (sus hijos), o "" si no queda texto.</summary>
    public static string Limpiar(HtmlNode? nodo)
    {
        if (nodo is null)
            return "";

        var sb = new StringBuilder();
        foreach (HtmlNode hijo in nodo.ChildNodes)
            Escribir(hijo, sb);

        string html = Regex.Replace(sb.ToString(), @"(<br>\s*){3,}", "<br><br>").Trim();
        return Regex.IsMatch(WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", "")), @"\S") ? html : "";
    }

    private static void Escribir(HtmlNode n, StringBuilder sb)
    {
        switch (n.NodeType)
        {
            case HtmlNodeType.Text:
                // Se decodifica y se vuelve a codificar: ningún texto del SAT entra como HTML.
                sb.Append(WebUtility.HtmlEncode(HtmlEntity.DeEntitize(((HtmlTextNode)n).Text)));
                return;
            case HtmlNodeType.Comment:
                return;
        }

        string nombre = n.Name.ToLowerInvariant();
        if (Prohibidas.Contains(nombre))
            return;

        if (!Permitidas.Contains(nombre))
        {
            foreach (HtmlNode hijo in n.ChildNodes)
                Escribir(hijo, sb);
            return;
        }

        sb.Append('<').Append(nombre);
        if (Alineacion(n) is string clase)
            sb.Append(" class=\"").Append(clase).Append('"');
        foreach (string a in new[] { "colspan", "rowspan" })
            if (int.TryParse(n.GetAttributeValue(a, ""), out int v) && v is > 1 and < 50)
                sb.Append(' ').Append(a).Append("=\"").Append(v).Append('"');
        sb.Append('>');

        if (Vacias.Contains(nombre))
            return;

        foreach (HtmlNode hijo in n.ChildNodes)
            Escribir(hijo, sb);
        sb.Append("</").Append(nombre).Append('>');
    }

    /// <summary>text-align (en style o align) como clase al-centro, al-derecha o al-justificado.</summary>
    private static string? Alineacion(HtmlNode n)
    {
        string estilo = n.GetAttributeValue("style", "");
        Match m = Regex.Match(estilo, @"text-align\s*:\s*(\w+)", RegexOptions.IgnoreCase);
        string valor = (m.Success ? m.Groups[1].Value : n.GetAttributeValue("align", "")).ToLowerInvariant();

        return valor switch
        {
            "center" => "al-centro",
            "right" => "al-derecha",
            "justify" => "al-justificado",
            _ => null
        };
    }
}
