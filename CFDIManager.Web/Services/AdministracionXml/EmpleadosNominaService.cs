using System.Globalization;
using System.Text;
using System.Xml.Linq;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.AdministracionXml;

/// <summary>Resultado de importar el catálogo de trabajadores.</summary>
public sealed record ImportacionEmpleadosNomina(int Empleados, int ConSalarioDiario, int ConRecibos, string NombreEmpresaArchivo);

/// <summary>De dónde salió un trabajador del catálogo.</summary>
public enum FuenteEmpleados { NominaX, Recibos, Csv, NominaXOCsv }

/// <summary>Resultado de leer el catálogo de los recibos: nuevos, actualizados, omitidos (ya importados de NominaX o CSV) e ilegibles.</summary>
public sealed record LecturaEmpleadosRecibos(int Nuevos, int Actualizados, int Omitidos, int Ilegibles);

/// <summary>Salario Diario de un recibo: del catálogo importado o, si el trabajador no está, calculado con el XML.</summary>
public sealed record SalarioDiarioRecibo(decimal Valor, bool Calculado);

/// <summary>
/// Catálogo de trabajadores con su Salario Diario, importado del reporte "Datos Generales del Empleado" de NominaX
/// (CSV) o, sin NominaX, leído de los recibos de la bóveda. El CFDI de nómina 1.2 solo trae el SBC y el SDI; el
/// Salario Diario sale de NominaX o del CSV.
/// </summary>
public class EmpleadosNominaService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly PostgreSqlRepository _repo;

    public EmpleadosNominaService(PostgreSqlRepository repo)
    {
        _repo = repo;
    }

    /// <summary>
    /// Importa el CSV para la empresa (patrón) indicada. Los trabajadores que ya estaban se actualizan.
    /// Con <paramref name="empresaEsperada"/> no guarda nada si la columna Empresa del archivo es de otra empresa.
    /// <paramref name="origen"/> queda en <see cref="Origen"/>: NominaX (descarga) o CSV (archivo subido).
    /// </summary>
    public ImportacionEmpleadosNomina Importar(long empresaId, string rfcPatron, byte[] archivo, string? empresaEsperada = null, string origen = OrigenCsv)
    {
        List<string[]> filas = LeerCsv(Decodificar(archivo));
        if (filas.Count == 0)
            throw new InvalidOperationException("El archivo está vacío.");

        var encabezado = filas[0].Select(Normalizar).ToList();
        int Columna(string nombre) => encabezado.IndexOf(Normalizar(nombre));

        int cRfc = Columna("RFC");
        int cDiario = Columna("Salario Diario");
        if (cRfc < 0 || cDiario < 0)
            throw new InvalidOperationException("El archivo no es el reporte \"Datos Generales del Empleado\" de NominaX: faltan las columnas RFC o Salario Diario.");

        int cNumero = Columna("Número"), cNombre = Columna("Nombre completo"), cCurp = Columna("CURP"), cNss = Columna("NSS");
        int cRegistro = Columna("Registro Patronal"), cEmpresa = Columna("Empresa"), cDepto = Columna("Nombre Departamento");
        int cPuesto = Columna("Nombre Puesto"), cActivo = Columna("Empleado Activo (SI/NO)"), cIngreso = Columna("Fecha de Ingreso");
        int cMensual = Columna("Salario Mensual"), cIntegrado = Columna("Salario Integrado");
        int cApPat = Columna("Apellido Paterno"), cApMat = Columna("Apellido Materno"), cNombres = Columna("Nombre (s)");

        string Celda(string[] f, int i) => i >= 0 && i < f.Length ? f[i].Trim() : "";

        var empleados = new Dictionary<string, EmpleadoNominaDto>(StringComparer.OrdinalIgnoreCase);
        string empresaArchivo = "";

        foreach (string[] f in filas.Skip(1))
        {
            string rfc = Celda(f, cRfc).ToUpperInvariant();
            if (rfc.Length is < 12 or > 13)
                continue;

            if (empresaArchivo == "")
                empresaArchivo = Celda(f, cEmpresa);

            // "Galvan Montero, Rosa" → "ROSA GALVAN MONTERO", como viene el nombre en el CFDI.
            string nombre = string.Join(" ", new[] { Celda(f, cNombres), Celda(f, cApPat), Celda(f, cApMat) }.Where(x => x != ""));
            if (nombre == "")
                nombre = Celda(f, cNombre);

            empleados[rfc] = new EmpleadoNominaDto
            {
                RfcPatron = rfcPatron,
                Rfc = rfc,
                Curp = Celda(f, cCurp).ToUpperInvariant(),
                NumEmpleado = Celda(f, cNumero),
                Nombre = nombre.ToUpperInvariant(),
                Nss = Celda(f, cNss),
                RegistroPatronal = Celda(f, cRegistro),
                Departamento = Celda(f, cDepto),
                Puesto = Celda(f, cPuesto),
                FechaIngreso = Fecha(Celda(f, cIngreso)),
                Activo = !Celda(f, cActivo).Equals("NO", StringComparison.OrdinalIgnoreCase),
                SalarioDiario = Numero(Celda(f, cDiario)),
                SalarioMensual = Numero(Celda(f, cMensual)),
                SalarioIntegrado = Numero(Celda(f, cIntegrado)),
                Datos = encabezado.Select((c, i) => (c, v: Celda(f, i))).Where(x => x.c != "" && x.v != "")
                    .GroupBy(x => x.c).ToDictionary(g => g.Key, g => g.First().v)
            };
            empleados[rfc].Datos[Origen] = origen;
        }

        if (empleados.Count == 0)
            throw new InvalidOperationException("El archivo no trae trabajadores con RFC.");

        if (!string.IsNullOrWhiteSpace(empresaEsperada) && empresaArchivo != "" && !MismaEmpresa(empresaArchivo, empresaEsperada))
            throw new InvalidOperationException(
                $"El reporte descargado es de «{empresaArchivo}», no de «{empresaEsperada}». No se importó nada.");

        _repo.GuardarEmpleadosNomina(rfcPatron, empleados.Values.ToList());

        var conRecibos = _repo.ObtenerRfcsTrabajadoresNomina(empresaId);
        return new ImportacionEmpleadosNomina(
            empleados.Count,
            empleados.Values.Count(e => e.SalarioDiario > 0),
            empleados.Keys.Count(conRecibos.Contains),
            empresaArchivo);
    }

    /// <summary>Llave de <see cref="EmpleadoNominaDto.Datos"/> que marca a un trabajador leído de los recibos (no de NominaX ni CSV).</summary>
    public const string Origen = "ORIGEN";
    public const string OrigenRecibos = "RECIBOS CFDI";
    public const string OrigenNominaX = "NOMINAX";
    public const string OrigenCsv = "CSV";

    /// <summary>Llave de <see cref="EmpleadoNominaDto.Datos"/> con el Salario Diario estimado del último recibo.</summary>
    public const string SalarioDiarioEstimado = "SALARIO DIARIO ESTIMADO";

    public static bool DeRecibos(EmpleadoNominaDto e) => e.Datos.GetValueOrDefault(Origen) == OrigenRecibos;

    /// <summary>Fuente del trabajador para mostrar. Los importados antes del 19/12/2026 no guardaban si fue NominaX o CSV.</summary>
    public static FuenteEmpleados Fuente(EmpleadoNominaDto e) => e.Datos.GetValueOrDefault(Origen) switch
    {
        OrigenRecibos => FuenteEmpleados.Recibos,
        OrigenNominaX => FuenteEmpleados.NominaX,
        OrigenCsv => FuenteEmpleados.Csv,
        _ => FuenteEmpleados.NominaXOCsv
    };

    /// <summary>
    /// Para empresas sin NominaX: llena el catálogo con los recibos de nómina vigentes de cada trabajador en la bóveda
    /// (nombre, CURP, número, NSS, registro patronal, puesto, departamento, fecha de ingreso y SDI). Los datos salen del
    /// último recibo regular (7 días o más; si no hay, de al menos un día) entre los <see cref="RecibosPorTrabajador"/>
    /// más recientes; un finiquito o un recibo de solo vacaciones o aguinaldo (0.001 días) trae SDI y salario que no
    /// sirven. No toca a
    /// los trabajadores importados de NominaX o CSV; los leídos antes de los recibos se actualizan. El Salario Diario no
    /// viene en el XML: se guarda vacío (los cálculos lo siguen estimando por recibo) y la estimación queda en
    /// <see cref="SalarioDiarioEstimado"/> solo para mostrarla. Activo: con recibo (de cualquier tipo) en los 60 días
    /// anteriores al último recibo de la empresa.
    /// </summary>
    public LecturaEmpleadosRecibos LeerDeRecibos(long empresaId, string rfcPatron)
    {
        List<EmpleadoNominaDto> catalogo = _repo.ObtenerEmpleadosNomina([rfcPatron]);
        var existentes = catalogo.Select(e => e.Rfc).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var importados = catalogo.Where(e => !DeRecibos(e)).Select(e => e.Rfc).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var recibos = _repo.ObtenerUltimosRecibosNomina(empresaId, RecibosPorTrabajador);
        if (recibos.Count == 0)
            throw new InvalidOperationException("La empresa no tiene recibos de nómina vigentes en la bóveda.");

        DateTime ultimo = recibos.Max(r => r.Fecha);
        var empleados = new List<EmpleadoNominaDto>();
        int ilegibles = 0, omitidos = 0;

        // La consulta viene ordenada por trabajador y, dentro, del recibo más reciente al más antiguo.
        foreach (var grupo in recibos.GroupBy(r => r.Rfc))
        {
            if (importados.Contains(grupo.Key))
            {
                omitidos++;
                continue;
            }

            // Preferencia: el más reciente de al menos 7 días (semana o quincena normal); si no hay, el más reciente de
            // al menos un día; si tampoco, el más reciente. Un recibo de 2 o 5 días con vacaciones pagadas en la
            // percepción 001 daría un salario diario de miles.
            (XElement Raiz, XElement Nomina, XElement Receptor, DateTime Fecha)? elegido = null, conDia = null, completo = null;
            foreach (var (_, fecha, ruta) in grupo)
            {
                if (LeerNomina(ruta) is not { } leido)
                    continue;
                var actual = (leido.Raiz, leido.Nomina, leido.Receptor, fecha);
                decimal dias = Numero(Atributo(leido.Nomina, "NumDiasPagados")) ?? 0;
                elegido ??= actual;
                if (dias >= 1)
                    conDia ??= actual;
                if (dias >= 7)
                {
                    completo = actual;
                    break;
                }
            }

            if ((completo ?? conDia ?? elegido) is not { } r)
            {
                ilegibles++;
                continue;
            }

            DateTime fechaUltimo = grupo.First().Fecha;
            var datos = new Dictionary<string, string>
            {
                [Origen] = OrigenRecibos,
                ["ULTIMO RECIBO"] = fechaUltimo.ToString("yyyy-MM-dd", Inv),
                ["RECIBO LEIDO"] = r.Fecha.ToString("yyyy-MM-dd", Inv)
            };
            if (Calcular(r.Nomina) is decimal estimado)
                datos[SalarioDiarioEstimado] = estimado.ToString(Inv);

            empleados.Add(new EmpleadoNominaDto
            {
                RfcPatron = rfcPatron,
                Rfc = grupo.Key,
                Curp = Atributo(r.Receptor, "Curp").ToUpperInvariant(),
                NumEmpleado = Atributo(r.Receptor, "NumEmpleado"),
                Nombre = Atributo(Hijo(r.Raiz, "Receptor"), "Nombre").ToUpperInvariant(),
                Nss = Atributo(r.Receptor, "NumSeguridadSocial"),
                RegistroPatronal = Atributo(Hijo(r.Nomina, "Emisor"), "RegistroPatronal"),
                Departamento = Atributo(r.Receptor, "Departamento"),
                Puesto = Atributo(r.Receptor, "Puesto"),
                FechaIngreso = Fecha(Atributo(r.Receptor, "FechaInicioRelLaboral")),
                Activo = fechaUltimo >= ultimo.AddDays(-60),
                SalarioIntegrado = Numero(Atributo(r.Receptor, "SalarioDiarioIntegrado")),
                Datos = datos
            });
        }

        if (empleados.Count > 0)
            _repo.GuardarEmpleadosNomina(rfcPatron, empleados);

        int nuevos = empleados.Count(e => !existentes.Contains(e.Rfc));
        return new LecturaEmpleadosRecibos(nuevos, empleados.Count - nuevos, omitidos, ilegibles);
    }

    /// <summary>Recibos recientes que se revisan por trabajador para encontrar uno regular.</summary>
    private const int RecibosPorTrabajador = 6;

    private static (XElement Raiz, XElement Nomina, XElement Receptor)? LeerNomina(string ruta)
    {
        XElement raiz;
        try
        {
            raiz = XDocument.Load(ruta).Root!;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
        {
            return null;
        }

        XElement? nomina = raiz.Descendants().FirstOrDefault(x => x.Name.LocalName == "Nomina");
        return nomina is not null && Hijo(nomina, "Receptor") is { } receptor ? (raiz, nomina, receptor) : null;
    }

    /// <summary>Trabajadores importados de la empresa y RFC de los que tienen recibos en la bóveda pero no están en el catálogo.</summary>
    public (List<EmpleadoNominaDto> Empleados, List<string> SinCatalogo) Listar(long empresaId, string rfcPatron)
    {
        List<EmpleadoNominaDto> empleados = _repo.ObtenerEmpleadosNomina([rfcPatron]);
        var importados = new HashSet<string>(empleados.Select(e => e.Rfc), StringComparer.OrdinalIgnoreCase);
        List<string> sinCatalogo = _repo.ObtenerRfcsTrabajadoresNomina(empresaId).Where(r => !importados.Contains(r)).Order().ToList();
        return (empleados, sinCatalogo);
    }

    /// <summary>Catálogo de los patrones indicados, para buscar el Salario Diario de muchos recibos sin ir a la base por cada uno.</summary>
    public CatalogoEmpleadosNomina Catalogo(params string[] rfcsPatron) => new(_repo.ObtenerEmpleadosNomina(rfcsPatron));

    /// <summary>Salario Diario del recibo: el del catálogo; si no está, Sueldos (percepción 001) entre días pagados.</summary>
    public static SalarioDiarioRecibo? Resolver(CatalogoEmpleadosNomina? catalogo, string rfcPatron, string rfcTrabajador, XElement? nomina)
    {
        string curp = Atributo(Hijo(nomina, "Receptor"), "Curp");
        if (catalogo?.Buscar(rfcPatron, rfcTrabajador, curp) is { SalarioDiario: > 0 } empleado)
            return new SalarioDiarioRecibo(Math.Round(empleado.SalarioDiario.Value, 2), false);

        return Calcular(nomina) is decimal calculado ? new SalarioDiarioRecibo(calculado, true) : null;
    }

    /// <summary>
    /// Suma de las percepciones tipo 001 (sueldos y séptimo día) entre los días pagados. Con menos de un día no se
    /// estima: los finiquitos y recibos de solo vacaciones o aguinaldo traen NumDiasPagados = 0.001 (el mínimo que
    /// acepta el SAT) y darían millones.
    /// </summary>
    public static decimal? Calcular(XElement? nomina)
    {
        if (nomina is null)
            return null;

        decimal dias = Numero(Atributo(nomina, "NumDiasPagados")) ?? 0;
        if (dias < 1)
            return null;

        decimal sueldos = Hijo(nomina, "Percepciones")?.Elements()
            .Where(p => p.Name.LocalName == "Percepcion" && Atributo(p, "TipoPercepcion") == "001")
            .Sum(p => (Numero(Atributo(p, "ImporteGravado")) ?? 0) + (Numero(Atributo(p, "ImporteExento")) ?? 0)) ?? 0;

        return sueldos > 0 ? Math.Round(sueldos / dias, 2) : null;
    }

    // ---------- Lectura del CSV ----------

    /// <summary>NominaX exporta en Windows-1252; si el archivo es UTF-8 válido (resguardado desde Excel) se respeta.</summary>
    private static string Decodificar(byte[] bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(1252).GetString(bytes);
        }
    }

    private static List<string[]> LeerCsv(string texto)
    {
        var filas = new List<string[]>();
        var campos = new List<string>();
        var campo = new StringBuilder();
        bool comillas = false;

        for (int i = 0; i < texto.Length; i++)
        {
            char c = texto[i];
            if (comillas)
            {
                if (c == '"' && i + 1 < texto.Length && texto[i + 1] == '"') { campo.Append('"'); i++; }
                else if (c == '"') comillas = false;
                else campo.Append(c);
            }
            else if (c == '"') comillas = true;
            else if (c == ',') { campos.Add(campo.ToString()); campo.Clear(); }
            else if (c is '\r' or '\n')
            {
                if (c == '\r' && i + 1 < texto.Length && texto[i + 1] == '\n') i++;
                campos.Add(campo.ToString());
                campo.Clear();
                if (campos.Any(x => x.Length > 0)) filas.Add(campos.ToArray());
                campos.Clear();
            }
            else campo.Append(c);
        }

        campos.Add(campo.ToString());
        if (campos.Any(x => x.Length > 0)) filas.Add(campos.ToArray());
        return filas;
    }

    /// <summary>Llave de <see cref="EmpleadoNominaDto.Datos"/>: el nombre de la columna en mayúsculas y sin acentos.</summary>
    public static string Normalizar(string s)
    {
        string d = s.Trim().Trim('﻿').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (char c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(char.ToUpperInvariant(c));
        return sb.ToString();
    }

    /// <summary>Compara nombres de empresa sin acentos, signos ni espacios; uno puede contener al otro (S.A. de C.V., etc.).</summary>
    internal static bool MismaEmpresa(string a, string b)
    {
        string x = SinRegimen(a), y = SinRegimen(b);
        return x.Length > 0 && y.Length > 0 && (x.Contains(y) || y.Contains(x));
    }

    internal static string SoloLetras(string s) => new(Normalizar(s).Where(char.IsLetterOrDigit).ToArray());

    /// <summary>
    /// Nombre sin el régimen capital, en letras: "SPACE BAR S DE RL D ECV", "Space Bar, S. de R.L. de C.V." y
    /// "SPACE BAR" dan "SPACEBAR". Corta desde la primera palabra S, SA, SAPI, SAB, SC, AC, SAS, SPR o SOFOM.
    /// </summary>
    internal static string SinRegimen(string s)
    {
        string espaciado = System.Text.RegularExpressions.Regex.Replace(Normalizar(s), @"[^A-Z0-9\[\]]+", " ").Trim();
        string sinSufijo = System.Text.RegularExpressions.Regex.Replace(espaciado, @"\s*\[[^\]]*\]\s*$", "");
        string sufijo = espaciado[sinSufijo.Length..];
        string recortado = System.Text.RegularExpressions.Regex.Replace(sinSufijo, @"\s(S|SA|SAPI|SAB|SC|AC|SAS|SPR|SOFOM)(\s.*)?$", "");
        return SoloLetras(recortado.Length > 0 ? recortado + sufijo : espaciado);
    }

    private static decimal? Numero(string s) =>
        decimal.TryParse(s.Replace("$", "").Replace(",", "").Trim(), NumberStyles.Number, Inv, out decimal v) ? v : null;

    /// <summary>"2008-02-25T00:00:00-08:00": solo la fecha, sin convertir de zona horaria.</summary>
    private static DateTime? Fecha(string s) =>
        s.Length >= 10 && DateTime.TryParseExact(s[..10], "yyyy-MM-dd", Inv, DateTimeStyles.None, out DateTime f) ? f : null;

    private static XElement? Hijo(XElement? e, string nombre) => e?.Elements().FirstOrDefault(x => x.Name.LocalName == nombre);

    private static string Atributo(XElement? e, string nombre) =>
        e?.Attributes().FirstOrDefault(a => a.Name.LocalName == nombre)?.Value.Trim() ?? "";
}

/// <summary>Trabajadores importados, indexados por patrón + RFC y patrón + CURP.</summary>
public sealed class CatalogoEmpleadosNomina
{
    private readonly Dictionary<string, EmpleadoNominaDto> _porRfc = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, EmpleadoNominaDto> _porCurp = new(StringComparer.OrdinalIgnoreCase);

    public CatalogoEmpleadosNomina(IEnumerable<EmpleadoNominaDto> empleados)
    {
        foreach (EmpleadoNominaDto e in empleados)
        {
            _porRfc[$"{e.RfcPatron}|{e.Rfc}"] = e;
            if (e.Curp != "")
                _porCurp[$"{e.RfcPatron}|{e.Curp}"] = e;
        }
    }

    public int Cantidad => _porRfc.Count;

    public EmpleadoNominaDto? Buscar(string rfcPatron, string rfcTrabajador, string curp) =>
        _porRfc.GetValueOrDefault($"{rfcPatron.Trim()}|{rfcTrabajador.Trim()}")
        ?? (curp != "" ? _porCurp.GetValueOrDefault($"{rfcPatron.Trim()}|{curp.Trim()}") : null);
}
