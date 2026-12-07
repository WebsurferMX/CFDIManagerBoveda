using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>Un dato de un renglón del buzón: título de la columna y texto de la celda.</summary>
public sealed record CampoBuzon(string Titulo, string Valor);

/// <summary>Un renglón de una tabla del Buzón Tributario (comunicado o notificación), con la liga a su documento si la trae.</summary>
public sealed class RenglonBuzon
{
    public List<CampoBuzon> Campos { get; set; } = [];

    /// <summary>Liga absoluta al documento (PDF o detalle) del renglón, o null.</summary>
    public string? Liga { get; set; }

    public string Valor(params string[] titulos) =>
        Campos.FirstOrDefault(c => titulos.Any(t => c.Titulo.Contains(t, StringComparison.OrdinalIgnoreCase)))?.Valor ?? "";
}

/// <summary>
/// Lo leído del Buzón Tributario de una empresa (Mis comunicados y Mis notificaciones del portal del SAT).
/// Se guarda por empresa en Storage\BuzonTributario\{empresa}.json para mostrarlo sin volver a entrar al SAT.
/// </summary>
public sealed class BuzonTributarioSat
{
    public DateTime Leido { get; set; }
    public List<RenglonBuzon> Comunicados { get; set; } = [];
    public List<RenglonBuzon> Notificaciones { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string Ruta(long empresaId) => CarpetaStorage.Ruta("BuzonTributario", $"{empresaId}.json");

    public void Guardar(long empresaId)
    {
        string ruta = Ruta(empresaId);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        File.WriteAllText(ruta, JsonSerializer.Serialize(this, Json));
    }

    public static BuzonTributarioSat? Leer(long empresaId)
    {
        string ruta = Ruta(empresaId);

        try
        {
            return File.Exists(ruta) ? JsonSerializer.Deserialize<BuzonTributarioSat>(File.ReadAllText(ruta)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Renglones de las tablas de datos de una página: títulos del encabezado (th) y texto de cada celda (td);
    /// la liga es el primer enlace real del renglón. Las tablas de maquetación (una columna o sin renglones) no cuentan.
    /// </summary>
    public static List<RenglonBuzon> LeerTablas(string html, Uri url)
    {
        var renglones = new List<RenglonBuzon>();

        if (string.IsNullOrEmpty(html))
            return renglones;

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        foreach (HtmlNode tabla in doc.DocumentNode.SelectNodes("//table") ?? Enumerable.Empty<HtmlNode>())
        {
            // Tablas anidadas: se lee la de adentro.
            if (tabla.SelectSingleNode(".//table") is not null)
                continue;

            List<string> titulos = (tabla.SelectNodes(".//thead//th") ?? tabla.SelectNodes(".//tr[th][1]/th"))?
                .Select(Texto)
                .ToList() ?? [];

            foreach (HtmlNode tr in tabla.SelectNodes(".//tr[td]") ?? Enumerable.Empty<HtmlNode>())
            {
                List<HtmlNode> celdas = tr.SelectNodes("./td")!.ToList();

                if (celdas.Count < 2 || celdas.All(c => Texto(c) == ""))
                    continue;

                var renglon = new RenglonBuzon();

                for (int i = 0; i < celdas.Count; i++)
                {
                    string titulo = i < titulos.Count && titulos[i] != "" ? titulos[i] : $"Columna {i + 1}";
                    string valor = Texto(celdas[i]);

                    if (valor != "")
                        renglon.Campos.Add(new CampoBuzon(titulo, valor));
                }

                renglon.Liga = Liga(tr, url);
                renglones.Add(renglon);
            }
        }

        return renglones;
    }

    private static string Texto(HtmlNode nodo) =>
        Regex.Replace(HtmlEntity.DeEntitize(nodo.InnerText), @"\s+", " ").Trim();

    private static string? Liga(HtmlNode tr, Uri url)
    {
        foreach (HtmlNode a in tr.SelectNodes(".//a[@href]") ?? Enumerable.Empty<HtmlNode>())
        {
            string href = HtmlEntity.DeEntitize(a.GetAttributeValue("href", "")).Trim();

            if (href is "" or "#" || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
                continue;

            if (Uri.TryCreate(url, href, out Uri? destino))
                return destino.AbsoluteUri;
        }

        return null;
    }
}
