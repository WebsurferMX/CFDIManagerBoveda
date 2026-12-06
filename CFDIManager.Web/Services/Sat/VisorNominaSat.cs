using System.Globalization;
using HtmlAgilityPack;

namespace CFDIManager.Web.Services.Sat;

/// <summary>Un mes de las tablas "Total de nómina por sueldos y salarios / asimilados" del visor de nómina del SAT.</summary>
public sealed record MesVisorNominaSat(
    int Mes,
    decimal TotalNomina,
    decimal NominaExenta,
    decimal IsrRetenido,
    decimal? IsrEnterado,
    decimal? Diferencia,
    int Trabajadores);

/// <summary>
/// Lo que el visor de nómina del patrón del SAT trae de un ejercicio (pantalla Home/Constancia): el detalle mes por mes de
/// sueldos y salarios (#modalSueldosYSalarios) y de asimilados (#modalAsimiladosSalarios). El ISR enterado sale de los
/// pagos provisionales que tiene el SAT; un mes sin entero viene en blanco.
/// </summary>
public sealed class VisorNominaSat
{
    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");

    public int Ejercicio { get; init; }
    public List<MesVisorNominaSat> Sueldos { get; init; } = [];
    public List<MesVisorNominaSat> Asimilados { get; init; } = [];

    public static VisorNominaSat Leer(string html, int ejercicio)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        if (doc.DocumentNode.SelectSingleNode("//*[@id='modalSueldosYSalarios']") is null)
            throw new InvalidOperationException($"El visor de nómina del SAT no regresó el detalle del ejercicio {ejercicio}. Intenta de nuevo más tarde.");

        return new VisorNominaSat
        {
            Ejercicio = ejercicio,
            Sueldos = Tabla(doc, "modalSueldosYSalarios"),
            Asimilados = Tabla(doc, "modalAsimiladosSalarios")
        };
    }

    private static List<MesVisorNominaSat> Tabla(HtmlDocument doc, string id)
    {
        var meses = new List<MesVisorNominaSat>();
        HtmlNode? tabla = doc.DocumentNode.SelectSingleNode($"//*[@id='{id}']//table");
        var filas = tabla?.SelectNodes(".//tbody/tr");
        if (tabla is null || filas is null)
            return meses;

        // Columnas por su encabezado: la de asimilados no trae "Nómina exenta" y dice "Total de asimilados".
        var encabezados = (tabla.SelectNodes(".//thead//th") ?? Enumerable.Empty<HtmlNode>())
            .Select(th => HtmlEntity.DeEntitize(th.InnerText).Trim().ToLower(Mx)).ToList();
        int Columna(params string[] claves) => encabezados.FindIndex(e => claves.Any(e.Contains));

        int total = Columna("total de"), exenta = Columna("exenta"), retenido = Columna("retenido"),
            enterado = Columna("enterado"), diferencia = Columna("diferencia"), trabajadores = Columna("trabajadores");

        foreach (HtmlNode fila in filas)
        {
            var celdas = fila.SelectNodes("td")?.Select(c => HtmlEntity.DeEntitize(c.InnerText).Trim()).ToList();
            if (celdas is not { Count: > 0 } || NumeroMes(celdas[0]) is not int mes)
                continue;

            string Celda(int i) => i >= 0 && i < celdas.Count ? celdas[i] : "";

            meses.Add(new MesVisorNominaSat(
                mes,
                Importe(Celda(total)) ?? 0,
                Importe(Celda(exenta)) ?? 0,
                Importe(Celda(retenido)) ?? 0,
                Importe(Celda(enterado)),
                Importe(Celda(diferencia)),
                int.TryParse(Celda(trabajadores).Replace(",", ""), out int t) ? t : 0));
        }

        return meses;
    }

    private static int? NumeroMes(string nombre)
    {
        for (int m = 1; m <= 12; m++)
            if (string.Equals(Mx.DateTimeFormat.GetMonthName(m), nombre, StringComparison.OrdinalIgnoreCase))
                return m;
        return null;
    }

    // "$1,234.00" o "-$1,234.00"; vacío = sin dato.
    private static decimal? Importe(string texto)
    {
        string limpio = texto.Replace("$", "").Replace(",", "").Replace(" ", "");
        return decimal.TryParse(limpio, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal v) ? v : null;
    }
}
