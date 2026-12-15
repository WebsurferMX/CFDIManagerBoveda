using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>
/// Carga la lista del artículo 69 CFF que publica el SAT en el mismo sitio que la 69-B: un CSV por supuesto
/// (no localizados, firmes, exigibles, cancelados, condonados, retorno de inversiones y sentencias).
/// Los encabezados cambian de un archivo a otro, así que las columnas se buscan por nombre.
/// </summary>
public sealed partial class Lista69Service
{
    private const string UrlBase = "http://omawww.sat.gob.mx/cifras_sat/Documents/";
    private const string UrlDatosAbiertos = "https://wu1agsprosta001.blob.core.windows.net/agsc-publicaciones/Datos_abiertos/";

    /// <summary>
    /// Archivos del SAT y el supuesto de cada uno (dos de condonados). El de la 69-B Bis trae definitivos y sentencias
    /// favorables; su supuesto null = tomarlo de la columna de situación.
    /// </summary>
    public static readonly (string Url, string? Supuesto)[] ArchivosSat =
    [
        (UrlBase + "No%20localizados.csv", Lista69Supuestos.NoLocalizado),
        (UrlBase + "Firmes.csv", Lista69Supuestos.Firme),
        (UrlBase + "Exigibles.csv", Lista69Supuestos.Exigible),
        (UrlBase + "Cancelados.csv", Lista69Supuestos.Cancelado),
        (UrlBase + "Condonadosart74CFF.csv", Lista69Supuestos.Condonado),
        (UrlBase + "Condonados_07_15.csv", Lista69Supuestos.Condonado),
        (UrlBase + "Retornoinversiones.csv", Lista69Supuestos.RetornoInversiones),
        (UrlBase + "Sentencias.csv", Lista69Supuestos.Sentencia),
        (UrlDatosAbiertos + "Documents_AGR/CSDsinefectos.csv", Lista69Supuestos.CsdSinEfectos),
        (UrlDatosAbiertos + "Documents_AGGC/Listado_69_B_Bis_Completo.csv", null)
    ];

    private readonly PostgreSqlRepository _repository;
    private readonly IHttpClientFactory _http;

    public Lista69Service(PostgreSqlRepository repository, IHttpClientFactory http)
    {
        _repository = repository;
        _http = http;
    }

    /// <summary>Descarga los 8 archivos y sustituye la lista completa; si uno falla no se guarda nada.</summary>
    public Task<ResultadoLista69Dto> DescargarDelSatAsync(IProgress<string>? progreso = null, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "EFOS / EDOS", "Actualizar listas del artículo 69 del SAT", 0,
            () => DescargarDelSatAsyncSinBitacora(progreso, ct));

    private async Task<ResultadoLista69Dto> DescargarDelSatAsyncSinBitacora(IProgress<string>? progreso, CancellationToken ct)
    {
        HttpClient cliente = _http.CreateClient("SatListados");
        var resultado = new ResultadoLista69Dto();
        var registros = new List<Lista69RegistroDto>();

        for (int i = 0; i < ArchivosSat.Length; i++)
        {
            (string url, string? supuesto) = ArchivosSat[i];
            progreso?.Report($"Descargando {Uri.UnescapeDataString(url[(url.LastIndexOf('/') + 1)..])} ({i + 1} de {ArchivosSat.Length})…");
            byte[] contenido = await cliente.GetByteArrayAsync(url, ct);
            registros.AddRange(Leer(contenido, supuesto, resultado));
        }

        progreso?.Report("Guardando las listas…");
        return Guardar(registros, Lista69Supuestos.Todos, "Descarga del portal del SAT", resultado);
    }

    /// <summary>
    /// Carga uno o varios CSV bajados a mano. El supuesto sale de la columna SUPUESTO; solo se sustituyen los
    /// supuestos que vienen en los archivos.
    /// </summary>
    public Task<ResultadoLista69Dto> ImportarAsync(IReadOnlyList<(Stream Archivo, string Nombre)> archivos, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "EFOS / EDOS", "Importar listas del artículo 69", 0,
            () => ImportarAsyncSinBitacora(archivos, ct),
            datos: string.Join(", ", archivos.Select(a => a.Nombre)));

    private async Task<ResultadoLista69Dto> ImportarAsyncSinBitacora(IReadOnlyList<(Stream Archivo, string Nombre)> archivos, CancellationToken ct)
    {
        var resultado = new ResultadoLista69Dto();
        var registros = new List<Lista69RegistroDto>();

        foreach ((Stream archivo, string _) in archivos)
        {
            using var memoria = new MemoryStream();
            await archivo.CopyToAsync(memoria, ct);
            registros.AddRange(Leer(memoria.ToArray(), null, resultado));
        }

        string[] supuestos = registros.Select(r => r.Supuesto).Distinct().ToArray();
        string nombres = string.Join(", ", archivos.Select(a => a.Nombre));
        return Guardar(registros, supuestos, $"Archivo {nombres}", resultado);
    }

    private ResultadoLista69Dto Guardar(List<Lista69RegistroDto> registros, IReadOnlyCollection<string> supuestos, string origen, ResultadoLista69Dto resultado)
    {
        List<Lista69RegistroDto> unicos = Agrupar(registros);

        if (unicos.Count == 0)
        {
            throw new InvalidOperationException("Los archivos no traen contribuyentes de la lista del Art. 69.");
        }

        _repository.ReemplazarLista69(unicos, supuestos, origen);
        resultado.PorSupuesto = unicos.GroupBy(r => r.Supuesto).ToDictionary(g => g.Key, g => g.Count());
        return resultado;
    }

    /// <summary>Un renglón por RFC y supuesto: la primera publicación y la suma de los montos (un RFC puede tener varios créditos).</summary>
    public static List<Lista69RegistroDto> Agrupar(IEnumerable<Lista69RegistroDto> registros) =>
        registros
            .GroupBy(r => (r.Rfc, r.Supuesto))
            .Select(g => new Lista69RegistroDto
            {
                Rfc = g.Key.Rfc,
                Supuesto = g.Key.Supuesto,
                RazonSocial = g.Select(r => r.RazonSocial).FirstOrDefault(n => n != "") ?? "",
                FechaPublicacion = g.Min(r => r.FechaPublicacion),
                Monto = g.Any(r => r.Monto is not null) ? g.Sum(r => r.Monto ?? 0m) : null
            })
            .ToList();

    /// <summary>
    /// Lee un CSV del Art. 69 sin tocar la base. supuestoArchivo: el del archivo del SAT; null = tomarlo de la columna
    /// SUPUESTO (o de los encabezados, en condonados 2007-2015 que no la trae).
    /// </summary>
    public static List<Lista69RegistroDto> Leer(byte[] contenido, string? supuestoArchivo, ResultadoLista69Dto resultado)
    {
        List<string[]> renglones = EfosSatService.LeerCsv(EfosSatService.Decodificar(contenido));

        int encabezado = renglones.Take(10).ToList().FindIndex(r => r.Any(c => Normalizar(c) == "RFC"));
        if (encabezado < 0)
        {
            throw new InvalidOperationException("El archivo no tiene el formato de las listas del Art. 69 del SAT (no se encontró la columna RFC).");
        }

        string[] columnas = renglones[encabezado].Select(Normalizar).ToArray();
        int Columna(params string[] textos)
        {
            foreach (string t in textos)
            {
                int i = Array.FindIndex(columnas, c => c.Contains(t));
                if (i >= 0) return i;
            }
            return -1;
        }

        int iRfc = Array.IndexOf(columnas, "RFC");
        int iNombre = Columna("RAZON", "NOMBRE", "CONTRIBUYENTE");
        int iSupuesto = Array.IndexOf(columnas, "SUPUESTO");
        int iAnio = Array.IndexOf(columnas, "ANO");
        int iMonto = Columna("MONTO", "IMPORTE");

        // 69-B Bis: la situación (definitivo o sentencia favorable) va por renglón y la fecha es la publicación en el DOF
        // (las columnas de oficio también dicen "fecha"). CSD sin efectos: interesa la fecha de cancelación del certificado.
        bool es69BBis = columnas.Any(c => c.Contains("OFICIO GLOBAL"));
        bool esCsd = columnas.Any(c => c.Contains("CSD"));
        int iSituacion = es69BBis ? Columna("SITUACION") : -1;
        int iFecha = es69BBis ? Columna("PUBLICACION DOF DEFINITIVO")
            : esCsd ? Columna("FECHA DE CANCELACION")
            : Columna("FECHA DE PUBLICACION", "PRIMERA PUBLICACION", "FECHA");

        // Condonados 2007-2015 no trae columna SUPUESTO; sus encabezados hablan de condonación.
        string? supuestoEncabezado =
            esCsd ? Lista69Supuestos.CsdSinEfectos
            : columnas.Any(c => c.Contains("CONDON")) ? Lista69Supuestos.Condonado
            : null;

        var registros = new List<Lista69RegistroDto>();

        foreach (string[] r in renglones.Skip(encabezado + 1))
        {
            string Col(int i) => i >= 0 && i < r.Length ? r[i].Trim() : "";

            string rfc = Col(iRfc).ToUpperInvariant();
            if (rfc == "" && r.All(c => c.Trim() == ""))
            {
                continue;
            }

            resultado.Renglones++;

            if (!RfcValido().IsMatch(rfc))
            {
                resultado.SinRfc++;
                continue;
            }

            string? supuesto = es69BBis
                ? Situacion69BBis(Col(iSituacion))
                : supuestoArchivo ?? Supuesto(Col(iSupuesto)) ?? supuestoEncabezado;
            if (supuesto is null)
            {
                resultado.SinSupuesto++;
                continue;
            }

            DateTime? fecha = Fecha(Col(iFecha));
            if (fecha is null && int.TryParse(Col(iAnio), out int anio) && anio is > 1990 and < 2100)
            {
                fecha = new DateTime(anio, 1, 1);
            }

            registros.Add(new Lista69RegistroDto
            {
                Rfc = rfc,
                // Condonados trae la Ñ como ¥ (otra página de códigos); ¥ no aparece en nombres.
                RazonSocial = Espacios().Replace(Col(iNombre).Replace('¥', 'Ñ'), " "),
                Supuesto = supuesto,
                FechaPublicacion = fecha,
                Monto = Monto(Col(iMonto))
            });
        }

        return registros;
    }

    /// <summary>Texto de la columna SUPUESTO → clave guardada (p. ej. "CANCELADOS POR INSOLVENCIA" → CANCELADO).</summary>
    public static string? Supuesto(string texto)
    {
        string t = Normalizar(texto);
        return t switch
        {
            _ when t.Contains("NO LOCALIZ") => Lista69Supuestos.NoLocalizado,
            _ when t.Contains("FIRME") => Lista69Supuestos.Firme,
            _ when t.Contains("EXIGIBLE") => Lista69Supuestos.Exigible,
            _ when t.Contains("CANCELAD") => Lista69Supuestos.Cancelado,
            _ when t.Contains("CONDON") || t.Contains("ARTICULO 74") => Lista69Supuestos.Condonado,
            _ when t.Contains("RETORNO") => Lista69Supuestos.RetornoInversiones,
            _ when t.Contains("SENTENCIA") => Lista69Supuestos.Sentencia,
            _ => null
        };
    }

    private static string? Situacion69BBis(string texto)
    {
        string t = Normalizar(texto);
        return t.Contains("FAVORABLE") ? Lista69Supuestos.B69BisFavorable
            : t.Contains("DEFINITIV") ? Lista69Supuestos.B69Bis
            : null;
    }

    /// <summary>Mayúsculas, sin acentos y con un solo espacio ("RAZÓN SOCIAL " → "RAZON SOCIAL"; "Año" → "ANO").</summary>
    private static string Normalizar(string texto)
    {
        string sinAcentos = new string(texto.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .ToArray());
        return Espacios().Replace(sinAcentos, " ").Trim().ToUpperInvariant();
    }

    private static DateTime? Fecha(string texto) =>
        DateTime.TryParseExact(texto, ["dd/MM/yyyy", "d/M/yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime f)
            ? f
            : null;

    // "1,390,273" o "226773"; vacío = sin monto.
    private static decimal? Monto(string texto)
    {
        string limpio = texto.Replace(",", "").Replace("$", "").Trim();
        return decimal.TryParse(limpio, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal m) ? m : null;
    }

    [GeneratedRegex("^[A-ZÑ&]{3,4}[0-9]{6}[A-Z0-9]{3}$")]
    private static partial Regex RfcValido();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espacios();
}
