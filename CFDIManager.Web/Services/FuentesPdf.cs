using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace CFDIManager.Web.Services;

/// <summary>
/// Fuentes de los PDF e imágenes de QuestPDF. Desde QuestPDF 2026.9 no se usan las fuentes de Windows y pedir una que
/// no está (Courier New, Arial…) detiene el documento. Por eso todo sale en Lato (la que trae QuestPDF), y:
/// <list type="bullet">
/// <item>Para pedir otra fuente se escribe <c>.FontFamily(FuentesPdf.Fuente("Arial"))</c>: si ya se supo que falta,
/// devuelve Lato.</item>
/// <item>Cada generación va dentro de <see cref="Generar{T}"/>: si QuestPDF avisa de fuentes que faltan, se anotan y
/// el documento se vuelve a armar (la lambda se ejecuta otra vez) ya con Lato en esos textos.</item>
/// </list>
/// Mismo arreglo que ACCloud DocumentStudio (<c>QuestPdfRenderer.WithFontFallback</c>).
/// </summary>
public static partial class FuentesPdf
{
    public const string Predeterminada = "Lato";

    private const int Intentos = 5;

    /// <summary>Fuentes que QuestPDF reportó como no disponibles (para todo el proceso).</summary>
    private static readonly ConcurrentDictionary<string, byte> Faltantes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>La fuente pedida, o Lato si ya se sabe que no está.</summary>
    public static string Fuente(string deseada) =>
        string.IsNullOrWhiteSpace(deseada) || Faltantes.ContainsKey(deseada) ? Predeterminada : deseada;

    /// <summary>
    /// Genera el PDF o las imágenes; si falla por fuentes que no están, las anota y vuelve a generar
    /// (hasta 5 veces). Cualquier otro error sale tal cual.
    /// </summary>
    /// <param name="generar">Arma el documento <b>desde cero</b> y lo genera (<c>Document.Create(...).GeneratePdf()</c>).</param>
    public static T Generar<T>(Func<T> generar)
    {
        for (int intento = 1; ; intento++)
        {
            try
            {
                return generar();
            }
            catch (QuestPDF.Drawing.Exceptions.DocumentDrawingException ex) when (intento < Intentos && AnotarFaltantes(ex.Message))
            {
                // Se vuelve a armar: Fuente() ya devuelve Lato para las que faltan.
            }
        }
    }

    /// <summary>Lee "uses font families that are not available: 'X', 'Y'"; true si anotó alguna nueva.</summary>
    private static bool AnotarFaltantes(string mensaje)
    {
        Match lista = ListaFaltantes().Match(mensaje);
        if (!lista.Success)
            return false;

        bool nueva = false;
        foreach (Match nombre in NombreEntreComillas().Matches(lista.Groups[1].Value))
        {
            // Lato no se puede sustituir por sí misma: si faltara, el error es otro y debe salir.
            if (!nombre.Groups[1].Value.Equals(Predeterminada, StringComparison.OrdinalIgnoreCase))
                nueva |= Faltantes.TryAdd(nombre.Groups[1].Value, 0);
        }

        return nueva;
    }

    [GeneratedRegex(@"font families that are not available: ([^\r\n]+)")]
    private static partial Regex ListaFaltantes();

    [GeneratedRegex("'([^']+)'")]
    private static partial Regex NombreEntreComillas();
}
