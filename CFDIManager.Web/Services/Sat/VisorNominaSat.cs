using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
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

/// <summary>Importe anual exento y gravado de la "Información adicional" del SAT (viáticos o PTU).</summary>
public sealed record AdicionalVisorNominaSat(decimal Exento, decimal Gravado);

/// <summary>Un renglón del "Acumulado Anual" (Detalle anual) del SAT: un padre con su total e hijos, o una hoja con signo y monto.</summary>
public sealed record NodoVisorNominaSat(string Concepto, string Signo, string Monto, List<NodoVisorNominaSat> Hijos);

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

    // Encabezado del "Acumulado Anual Total" (Home/Constancia).
    public string MesInicial { get; init; } = "";
    public string MesFinal { get; init; } = "";
    public string Rfc { get; init; } = "";
    public string Nombre { get; init; } = "";

    /// <summary>
    /// Renglones "Sueldos y salarios" y "Asimilados a salarios" de la consulta del SAT (importe, ISR retenido y enterado,
    /// diferencia y trabajadores del ejercicio; Mes = 0), o null si la consulta no los trae.
    /// </summary>
    public MesVisorNominaSat? TotalSueldos { get; init; }

    /// <summary>"Total de nómina" del ejercicio (importe y trabajadores; Mes = 0), o null.</summary>
    public MesVisorNominaSat? TotalNomina { get; init; }

    /// <summary>Información adicional: viáticos y PTU, importe anual exento y gravado.</summary>
    public AdicionalVisorNominaSat? Viaticos { get; init; }
    public AdicionalVisorNominaSat? Ptu { get; init; }
    public MesVisorNominaSat? TotalAsimilados { get; init; }

    /// <summary>Tabla Concepto / Salarios / Total sueldos / Total pagado por nómina, con los textos tal como los da el SAT.</summary>
    public List<string[]> Resumen { get; init; } = [];

    /// <summary>Respuestas del SAT: la consulta global y la pantalla de "Detalle anual" (vacía si no se pudo abrir).</summary>
    public string HtmlConsulta { get; init; } = "";
    public string HtmlDetalle { get; init; } = "";

    /// <summary>Cuándo se consultó al SAT.</summary>
    public DateTime Consultado { get; init; }

    /// <summary>"Última Actualización" que muestra el visor del SAT (fecha de corte de su información), dd/MM/yyyy.</summary>
    public string Actualizado { get; init; } = "";

    // Encabezado del "Acumulado Anual" (Detalle anual): número de trabajadores, comprobantes vigentes y cancelados, periodo.
    public string DetalleTrabajadores { get; init; } = "";
    public string DetalleVigentes { get; init; } = "";
    public string DetalleCancelados { get; init; } = "";
    public string DetalleInformacion { get; init; } = "";

    /// <summary>Pantalla "Detalle mensual" del SAT (también se carga de disco) y su tabla leída.</summary>
    public string HtmlMensual
    {
        get => _htmlMensual;
        set { _htmlMensual = value; _mensual = null; }
    }

    private string _htmlMensual = "";
    private DetalleMensualSat? _mensual;

    public DetalleMensualSat? DetalleMensual => _mensual ??= DetalleMensualSat.Leer(_htmlMensual);

    /// <summary>Los PDF de las pantallas (solo al traer del SAT; en disco se sirven con <see cref="RutaPdf"/>).</summary>
    public byte[]? PdfDetalleMensual { get; set; }
    public byte[]? PdfDetalleAnual { get; set; }
    public byte[]? PdfAcumuladoAnual { get; set; }

    /// <summary>"Consultar información de un trabajador": Acumulado Anual por Patrón y Detalle mensual de cada trabajador.</summary>
    public List<TrabajadorVisorNominaSat> Trabajadores { get; set; } = [];

    /// <summary>Árbol del "Acumulado Anual" tal como lo presenta el SAT (vacío si no se trajo el detalle anual).</summary>
    public List<NodoVisorNominaSat> Arbol { get; init; } = [];

    public static VisorNominaSat Leer(string html, int ejercicio, string htmlDetalle = "", DateTime? consultado = null)
    {
        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        if (doc.DocumentNode.SelectSingleNode("//*[@id='modalSueldosYSalarios']") is null)
            throw new InvalidOperationException($"El visor de nómina del SAT no regresó el detalle del ejercicio {ejercicio}. Intenta de nuevo más tarde.");

        // Periodo (año, mes inicial, mes final), RFC y nombre, en ese orden, en las celdas con borde del encabezado.
        var encabezado = (doc.DocumentNode.SelectNodes("//div[contains(@class,'divcontexto')]//div[contains(@class,'celdaconborde')]")
                          ?? Enumerable.Empty<HtmlNode>()).Select(Texto).ToList();
        string Dato(int i) => i < encabezado.Count ? encabezado[i] : "";

        var detalle = new HtmlDocument();
        detalle.LoadHtml(htmlDetalle);

        // Segundo renglón de datos del encabezado: trabajadores, vigentes, cancelados e información considerada.
        var datosDetalle = (detalle.DocumentNode.SelectNodes("//div[contains(@class,'table_detail-tbody')]") ?? Enumerable.Empty<HtmlNode>())
            .Skip(1).FirstOrDefault()?.SelectNodes("div")?.Select(Texto).ToList() ?? [];
        string DatoDetalle(int i) => i < datosDetalle.Count ? datosDetalle[i] : "";

        return new VisorNominaSat
        {
            Ejercicio = ejercicio,
            Sueldos = Tabla(doc, "modalSueldosYSalarios"),
            Asimilados = Tabla(doc, "modalAsimiladosSalarios"),
            MesInicial = Dato(1),
            MesFinal = Dato(2),
            Rfc = Dato(3),
            Nombre = Dato(4),
            Resumen = TablaResumen(doc),
            TotalNomina = TotalGrupo(doc, "Total de nómina"),
            TotalSueldos = TotalGrupo(doc, "Sueldos y salarios"),
            TotalAsimilados = TotalGrupo(doc, "Asimilados a salarios"),
            Viaticos = Adicional(doc, "Viáticos"),
            Ptu = Adicional(doc, "PTU"),
            HtmlConsulta = html,
            HtmlDetalle = htmlDetalle,
            Consultado = consultado ?? DateTime.Now,
            Actualizado = Regex.Match(HtmlEntity.DeEntitize(html), @"Última\s+Actualización:\s*(\d{1,2}/\d{1,2}/\d{4})", RegexOptions.IgnoreCase).Groups[1].Value,
            DetalleTrabajadores = DatoDetalle(0),
            DetalleVigentes = DatoDetalle(1),
            DetalleCancelados = DatoDetalle(2),
            DetalleInformacion = DatoDetalle(3),
            Arbol = LeerArbol(detalle)
        };
    }

    // ---------- árbol del Detalle anual ----------
    // Cada padre es un div.table_header-title-row (id X) con su total en #monto-X y sus hijos dentro de #panel-X: hojas
    // div.table_collapsRows-tcell (concepto, signo, monto) y otros padres anidados. Un elemento es hijo directo del panel
    // más cercano que lo contiene.

    internal static List<NodoVisorNominaSat> LeerArbol(HtmlDocument doc)
    {
        HtmlNode raiz = doc.DocumentNode.SelectSingleNode("//*[@id='grupoAnual-Retenedor']") ?? doc.DocumentNode;
        return Hijos(doc, raiz, null);
    }

    private static List<NodoVisorNominaSat> Hijos(HtmlDocument doc, HtmlNode contenedor, HtmlNode? panel)
    {
        var nodos = new List<NodoVisorNominaSat>();

        foreach (HtmlNode e in contenedor.Descendants("div"))
        {
            bool padre = Clase(e, "table_header-title-row"), hoja = Clase(e, "table_collapsRows-tcell");
            if (!padre && !hoja || PanelDe(e) != panel)
                continue;

            if (hoja)
            {
                // Concepto, signo ((+), (–) o (=)) y monto, en ese orden.
                var celdas = e.Elements("div").Select(Texto).ToList();
                string Celda(int i) => i < celdas.Count ? celdas[i] : "";
                nodos.Add(new(Celda(0), Celda(1), Celda(2), []));
            }
            else
            {
                HtmlNode? titulo = e.Elements("div").FirstOrDefault(c => Clase(c, "col-xs-10"));
                HtmlNode? monto = doc.GetElementbyId($"monto-{e.Id}");
                HtmlNode? subpanel = doc.GetElementbyId($"panel-{e.Id}");
                nodos.Add(new(titulo is null ? "" : Texto(titulo), "", monto is null ? "" : Texto(monto),
                    subpanel is null ? [] : Hijos(doc, subpanel, subpanel)));
            }
        }

        return nodos;
    }

    private static HtmlNode? PanelDe(HtmlNode e) =>
        e.Ancestors("div").FirstOrDefault(a => a.Id?.StartsWith("panel-", StringComparison.Ordinal) == true);

    private static bool Clase(HtmlNode e, string clase) =>
        e.GetAttributeValue("class", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(clase, StringComparer.Ordinal);

    // ---------- guardado por empresa y ejercicio (Storage\ArchivosSat\<empresa>\VisorNomina) ----------

    private static string Carpeta(long empresaId) => CarpetaStorage.Ruta("ArchivosSat", empresaId.ToString(), "VisorNomina");

    public void Guardar(long empresaId)
    {
        string carpeta = Carpeta(empresaId);
        Directory.CreateDirectory(carpeta);
        File.WriteAllText(Path.Combine(carpeta, $"{Ejercicio}-consulta.html"), HtmlConsulta);
        Escribir($"{Ejercicio}-detalle.html", HtmlDetalle == "" ? null : Encoding.UTF8.GetBytes(HtmlDetalle));
        Escribir($"{Ejercicio}-mensual.html", HtmlMensual == "" ? null : Encoding.UTF8.GetBytes(HtmlMensual));
        Escribir(NombrePdf(Ejercicio, ReporteDetalleMensual), PdfDetalleMensual);
        Escribir(NombrePdf(Ejercicio, ReporteDetalleAnual), PdfDetalleAnual);
        Escribir(NombrePdf(Ejercicio, ReporteAcumuladoAnual), PdfAcumuladoAnual);

        // Trabajadores: la carpeta se reemplaza completa si la consulta los trajo.
        if (Trabajadores.Count > 0)
        {
            string carpetaTrabajadores = CarpetaTrabajadores(empresaId, Ejercicio);
            if (Directory.Exists(carpetaTrabajadores))
                Directory.Delete(carpetaTrabajadores, recursive: true);
            Directory.CreateDirectory(carpetaTrabajadores);

            foreach (TrabajadorVisorNominaSat t in Trabajadores)
            {
                File.WriteAllText(Path.Combine(carpetaTrabajadores, $"{t.Rfc}-acumulado.html"), t.HtmlAcumulado);
                if (t.HtmlMensual != "")
                    File.WriteAllText(Path.Combine(carpetaTrabajadores, $"{t.Rfc}-mensual.html"), t.HtmlMensual);
            }
        }

        // Lo que esta consulta no trajo se borra, para no mezclar con una consulta anterior.
        void Escribir(string nombre, byte[]? contenido)
        {
            string ruta = Path.Combine(carpeta, nombre);
            if (contenido is not null)
                File.WriteAllBytes(ruta, contenido);
            else if (File.Exists(ruta))
                File.Delete(ruta);
        }
    }

    // ---------- reportes PDF del SAT ----------

    public const string ReporteDetalleMensual = "detalle-mensual";
    public const string ReporteDetalleAnual = "detalle-anual";
    public const string ReporteAcumuladoAnual = "acumulado-anual";

    private static string NombrePdf(int ejercicio, string reporte) => $"{ejercicio}-{reporte}.pdf";

    /// <summary>Ruta del PDF que dio el SAT ("detalle-mensual" o "acumulado-anual"), o null si no se ha traído.</summary>
    public static string? RutaPdf(long empresaId, int ejercicio, string reporte)
    {
        if (reporte is not (ReporteDetalleMensual or ReporteDetalleAnual or ReporteAcumuladoAnual))
            return null;
        string ruta = Path.Combine(Carpeta(empresaId), NombrePdf(ejercicio, reporte));
        return File.Exists(ruta) ? ruta : null;
    }

    /// <summary>Lo último que se trajo del SAT para la empresa y el ejercicio, o null.</summary>
    public static VisorNominaSat? Cargar(long empresaId, int ejercicio)
    {
        string consulta = Path.Combine(Carpeta(empresaId), $"{ejercicio}-consulta.html");
        if (!File.Exists(consulta))
            return null;

        string detalle = Path.Combine(Carpeta(empresaId), $"{ejercicio}-detalle.html");
        try
        {
            string mensual = Path.Combine(Carpeta(empresaId), $"{ejercicio}-mensual.html");
            VisorNominaSat sat = Leer(File.ReadAllText(consulta), ejercicio, File.Exists(detalle) ? File.ReadAllText(detalle) : "", File.GetLastWriteTime(consulta));
            sat.HtmlMensual = File.Exists(mensual) ? File.ReadAllText(mensual) : "";
            sat.Trabajadores = CargarTrabajadores(empresaId, ejercicio);
            return sat;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string CarpetaTrabajadores(long empresaId, int ejercicio) => Path.Combine(Carpeta(empresaId), $"{ejercicio}-trabajadores");

    private static List<TrabajadorVisorNominaSat> CargarTrabajadores(long empresaId, int ejercicio)
    {
        string carpeta = CarpetaTrabajadores(empresaId, ejercicio);
        if (!Directory.Exists(carpeta))
            return [];

        var lista = new List<TrabajadorVisorNominaSat>();
        foreach (string acumulado in Directory.GetFiles(carpeta, "*-acumulado.html"))
        {
            string rfc = Path.GetFileName(acumulado)[..^"-acumulado.html".Length];
            string mensual = Path.Combine(carpeta, $"{rfc}-mensual.html");
            try
            {
                lista.Add(TrabajadorVisorNominaSat.Leer(rfc, File.ReadAllText(acumulado), File.Exists(mensual) ? File.ReadAllText(mensual) : ""));
            }
            catch (IOException)
            {
                // Un archivo dañado solo deja fuera a ese trabajador.
            }
        }

        return lista.OrderBy(t => t.Nombre).ToList();
    }

    private static string Texto(HtmlNode n) => HtmlEntity.DeEntitize(n.InnerText).Trim();

    private static List<string[]> TablaResumen(HtmlDocument doc)
    {
        HtmlNode? tabla = doc.DocumentNode.SelectNodes("//table")?.FirstOrDefault(t =>
            (t.SelectNodes(".//thead//th") ?? Enumerable.Empty<HtmlNode>()).Any(th => Texto(th).Contains("pagado por nómina", StringComparison.OrdinalIgnoreCase)));

        return tabla?.SelectNodes(".//tbody/tr")?
            .Select(tr => (tr.SelectNodes("td") ?? Enumerable.Empty<HtmlNode>()).Select(Texto).ToArray())
            .Where(c => c.Length >= 4)
            .ToList() ?? [];
    }

    /// <summary>
    /// Renglón de la consulta cuyo primer dato es <paramref name="concepto"/> ("Total de nómina", "Sueldos y salarios",
    /// "Viáticos"…): los textos del encabezado de su tabla, en minúsculas, y los de sus celdas, alineados por columna.
    /// </summary>
    private static (List<string> Encabezados, List<string> Celdas)? Renglon(HtmlDocument doc, string concepto)
    {
        foreach (HtmlNode tabla in doc.DocumentNode.SelectNodes("//table") ?? Enumerable.Empty<HtmlNode>())
            foreach (HtmlNode fila in tabla.SelectNodes(".//tbody/tr") ?? Enumerable.Empty<HtmlNode>())
            {
                var celdas = (fila.SelectNodes("td") ?? Enumerable.Empty<HtmlNode>()).Select(Texto).ToList();
                if (celdas.Count > 1 && string.Equals(celdas[0], concepto, StringComparison.OrdinalIgnoreCase))
                    return ((tabla.SelectNodes(".//thead//th") ?? Enumerable.Empty<HtmlNode>()).Select(th => Texto(th).ToLower(Mx)).ToList(), celdas);
            }

        return null;
    }

    /// <summary>Importe, ISR retenido y enterado, diferencia y trabajadores de un renglón (Mes = 0), o null si no está.</summary>
    private static MesVisorNominaSat? TotalGrupo(HtmlDocument doc, string concepto)
    {
        if (Renglon(doc, concepto) is not var (encabezados, celdas))
            return null;

        string Celda(string clave) => encabezados.FindIndex(e => e.Contains(clave)) is int i and >= 0 && i < celdas.Count ? celdas[i] : "";

        return new MesVisorNominaSat(
            0,
            Importe(Celda("importe")) ?? 0,
            0,
            Importe(Celda("isr retenido")) ?? 0,
            Importe(Celda("isr enterado")),
            Importe(Celda("diferencia")),
            int.TryParse(Celda("trabajadores").Replace(",", ""), out int t) ? t : 0);
    }

    /// <summary>Importe anual exento y gravado de "Viáticos" o "PTU" (Información adicional), o null si no está.</summary>
    private static AdicionalVisorNominaSat? Adicional(HtmlDocument doc, string concepto)
    {
        if (Renglon(doc, concepto) is not var (encabezados, celdas))
            return null;

        string Celda(string clave) => encabezados.FindIndex(e => e.Contains(clave)) is int i and >= 0 && i < celdas.Count ? celdas[i] : "";

        return new AdicionalVisorNominaSat(Importe(Celda("exento")) ?? 0, Importe(Celda("gravado")) ?? 0);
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
