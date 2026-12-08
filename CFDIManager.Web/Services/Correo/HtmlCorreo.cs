using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Correo;

/// <summary>
/// HTML escrito en el editor de correos (mensaje y firma): solo quedan etiquetas de formato y atributos seguros
/// (sin scripts, eventos, formularios ni estilos externos). Imágenes: data:image/* (pegadas; se envían como CID) o http(s).
/// Basado en HtmlCorreo de CFDISender, con HtmlAgilityPack en lugar de AngleSharp.
/// </summary>
public static partial class HtmlCorreo
{
    private static readonly HashSet<string> Etiquetas = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "br", "span", "b", "strong", "i", "em", "u", "s", "strike", "font", "small", "big",
        "ul", "ol", "li", "blockquote", "h1", "h2", "h3", "h4", "hr", "img", "a", "sub", "sup",
        "table", "thead", "tbody", "tr", "td", "th"
    };

    // Se quitan con todo y contenido.
    private static readonly HashSet<string> Prohibidas = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "iframe", "object", "embed", "form", "input", "button", "select", "textarea",
        "link", "meta", "base", "svg", "math", "frame", "frameset", "template", "noscript", "title", "head"
    };

    private static readonly HashSet<string> Atributos = new(StringComparer.OrdinalIgnoreCase)
    {
        "style", "align", "color", "size", "face", "width", "height", "alt", "title", "colspan", "rowspan", "border",
        "cellpadding", "cellspacing"
    };

    [GeneratedRegex(@"^data:image/(png|jpe?g|gif|webp|bmp);base64,[A-Za-z0-9+/=\s]+$", RegexOptions.IgnoreCase)]
    private static partial Regex ImagenDatos();

    [GeneratedRegex(@"url\s*\(|expression\s*\(|javascript:|behavior\s*:|@import", RegexOptions.IgnoreCase)]
    private static partial Regex EstiloPeligroso();

    /// <summary>HTML saneado, o "" si no queda nada visible.</summary>
    public static string Sanitizar(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";

        var documento = new HtmlDocument();
        documento.LoadHtml($"<div>{html}</div>");
        HtmlNode cuerpo = documento.DocumentNode.FirstChild!; // el <div> que envuelve: siempre existe

        Limpiar(cuerpo);

        bool vacio = string.IsNullOrWhiteSpace(HtmlEntity.DeEntitize(cuerpo.InnerText)) && cuerpo.SelectSingleNode(".//img") is null;
        return vacio ? "" : cuerpo.InnerHtml.Trim();
    }

    private static void Limpiar(HtmlNode padre)
    {
        foreach (HtmlNode nodo in padre.ChildNodes.ToList())
        {
            switch (nodo.NodeType)
            {
                case HtmlNodeType.Comment:
                    nodo.Remove();
                    break;

                case HtmlNodeType.Element when Prohibidas.Contains(nodo.Name):
                    nodo.Remove();
                    break;

                case HtmlNodeType.Element when !Etiquetas.Contains(nodo.Name):
                    // Etiqueta desconocida (o:p, section…): se conserva su contenido, sin la etiqueta.
                    Limpiar(nodo);
                    foreach (HtmlNode hijo in nodo.ChildNodes.ToList())
                        padre.InsertBefore(hijo, nodo);
                    nodo.Remove();
                    break;

                case HtmlNodeType.Element:
                    if (LimpiarAtributos(nodo))
                        Limpiar(nodo);
                    break;
            }
        }
    }

    /// <summary>Quita los atributos no permitidos; false si el elemento se quitó (imagen sin origen válido).</summary>
    private static bool LimpiarAtributos(HtmlNode e)
    {
        foreach (HtmlAttribute atributo in e.Attributes.ToList())
        {
            string nombre = atributo.Name;
            string valor = HtmlEntity.DeEntitize(atributo.Value ?? "").Trim();

            bool conservar = nombre.ToLowerInvariant() switch
            {
                "src" => e.Name == "img" && (ImagenDatos().IsMatch(valor) || EsWeb(valor)),
                "href" => e.Name == "a" && (EsWeb(valor) || valor.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)),
                "style" => !EstiloPeligroso().IsMatch(valor),
                _ => Atributos.Contains(nombre)
            };

            if (!conservar)
                e.Attributes.Remove(atributo);
        }

        if (e.Name == "img")
        {
            if (e.GetAttributeValue("src", "") == "")
            {
                e.Remove();
                return false;
            }

            // Nunca más ancha que la tarjeta del correo.
            string estilo = e.GetAttributeValue("style", "");
            if (!estilo.Contains("max-width", StringComparison.OrdinalIgnoreCase))
                e.SetAttributeValue("style", $"{estilo.TrimEnd(';', ' ')}{(estilo.Length > 0 ? ";" : "")}max-width:100%;height:auto");
        }

        if (e.Name == "a" && e.GetAttributeValue("href", "") != "")
            e.SetAttributeValue("target", "_blank");

        return true;
    }

    private static bool EsWeb(string valor) =>
        Uri.TryCreate(valor, UriKind.Absolute, out Uri? uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);

    /// <summary>Texto del HTML (parte en texto plano del correo).</summary>
    public static string ATexto(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return "";

        var documento = new HtmlDocument();
        documento.LoadHtml($"<div>{html}</div>");

        var texto = new StringBuilder();
        Texto(documento.DocumentNode.FirstChild!, texto);

        return Regex.Replace(texto.ToString(), @"[ \t]*\n[ \t]*(\n[ \t]*)+", "\n\n").Trim();
    }

    private static void Texto(HtmlNode nodo, StringBuilder texto)
    {
        foreach (HtmlNode hijo in nodo.ChildNodes)
        {
            if (hijo.NodeType == HtmlNodeType.Text)
            {
                texto.Append(HtmlEntity.DeEntitize(hijo.InnerText).Replace('\n', ' '));
                continue;
            }

            if (hijo.NodeType != HtmlNodeType.Element)
                continue;

            if (hijo.Name == "br")
            {
                texto.Append('\n');
                continue;
            }

            if (hijo.Name == "img")
            {
                texto.Append("[imagen]");
                continue;
            }

            bool bloque = hijo.Name is "p" or "div" or "li" or "tr" or "h1" or "h2" or "h3" or "h4" or "blockquote" or "ul" or "ol" or "table";

            if (hijo.Name == "li")
                texto.Append("• ");

            Texto(hijo, texto);

            if (bloque && (texto.Length == 0 || texto[^1] != '\n'))
                texto.Append('\n');
        }
    }

    /// <summary>HTML para el editor a partir de un mensaje en texto (un renglón por línea).</summary>
    public static string DesdeTexto(string? texto) =>
        string.Concat((texto ?? "").Replace("\r", "").Split('\n')
            .Select(l => l.Trim().Length == 0 ? "<div><br></div>" : $"<div>{WebUtility.HtmlEncode(l.Trim())}</div>"));

    [GeneratedRegex("""src\s*=\s*(["'])data:(image/[a-z0-9.+-]+);base64,([A-Za-z0-9+/=\s]+)\1""", RegexOptions.IgnoreCase)]
    private static partial Regex ImagenEnDatos();

    /// <summary>Cambia cada src="data:image/…" por cid:… y regresa las imágenes que van en línea en el correo.</summary>
    public static (string Html, List<ImagenEnLinea> Imagenes) ImagenesEnLinea(string html)
    {
        var imagenes = new List<ImagenEnLinea>();

        string resultado = ImagenEnDatos().Replace(html, m =>
        {
            byte[] contenido;

            try
            {
                contenido = Convert.FromBase64String(Regex.Replace(m.Groups[3].Value, @"\s", ""));
            }
            catch (FormatException)
            {
                return m.Value; // base64 inválido: se deja (el cliente de correo no la mostrará)
            }

            string tipo = m.Groups[2].Value.ToLowerInvariant();
            string extension = tipo switch { "image/jpeg" or "image/jpg" => "jpg", "image/gif" => "gif", "image/webp" => "webp", "image/bmp" => "bmp", _ => "png" };
            string id = $"img{imagenes.Count + 1}.{Guid.NewGuid():N}@cfdimanager";

            imagenes.Add(new ImagenEnLinea(id, $"imagen{imagenes.Count + 1}.{extension}", contenido, tipo));
            return $"src=\"cid:{id}\"";
        });

        return (resultado, imagenes);
    }
}
