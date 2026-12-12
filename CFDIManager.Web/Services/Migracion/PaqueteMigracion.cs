using System.Text;

namespace CFDIManager.Web.Services.Migracion;

/// <summary>Una empresa del paquete, con su id y su carpeta de XML en el equipo de origen.</summary>
public sealed record EmpresaPaquete(long Id, string Rfc, string RazonSocial, string NombreCorto, string CarpetaXml, int Cfdi);

/// <summary>Un usuario del paquete: roles por nombre normalizado y empresas con el id del origen.</summary>
public sealed record UsuarioPaquete(long Id, string Nombre, string NombreCompleto, string Email, bool Activo, List<string> Roles,
    List<long> Empresas);

/// <summary>
/// migracion.json dentro del ZIP. El paquete lleva las empresas elegidas de una instalación (normalmente la app de
/// escritorio) para agregarlas a otro CFDI Manager (el servidor) sin reemplazar lo que ya tiene.
/// </summary>
public sealed record ManifiestoMigracion(
    int Formato,
    Guid Id,
    string Version,
    string Equipo,
    DateTime Fecha,
    string Storage,
    List<EmpresaPaquete> Empresas,
    List<UsuarioPaquete> Usuarios,
    Dictionary<string, int> Tablas,
    int Archivos,
    long Bytes,
    bool Secretos,
    List<string> Avisos)
{
    public const string Archivo = "migracion.json";
    public const string CarpetaTablas = "tablas/";
    public const string CarpetaArchivos = "archivos/";
    public const string ArchivoSecretos = "secretos.cifrados";
    public const string PrefijoNombre = "CFDIManager_Migracion_";
    public const int FormatoActual = 1;
}

/// <summary>
/// Contraseñas guardadas cifradas con las llaves de cada instalación. En el paquete viajan descifradas y cifradas con
/// la contraseña del paquete; al importar se cifran con las llaves del destino. Mismo propósito y prefijo "dp:" que
/// CiecProtector, FielPasswordProtector y SinubeService.
/// </summary>
public static class SecretosMigracion
{
    public const string Prefijo = "dp:";

    public static readonly (string Tabla, string Columna, string Proposito)[] Columnas =
    [
        ("empresas_sat", "sat_password", "CFDIManager.Ciec"),
        ("empresas_sat", "password_key", "CFDIManager.FielPassword"),
        ("empresas_sat", "csd_password_key", "CFDIManager.FielPassword"),
        ("empresas_sinube", "password", "CFDIManager.Sinube")
    ];

    /// <summary>Columnas antiguas cifradas que ya no usa el código: viajan vacías.</summary>
    public static readonly (string Tabla, string Columna)[] Obsoletas =
    [
        ("empresas", "sat_password_cifrada"),
        ("empresas", "password_key_cifrada")
    ];

    public static string Clave(string tabla, string columna, long empresaId) => $"{tabla}:{columna}:{empresaId}";

    public static bool EsSecreta(string tabla, string columna) =>
        Columnas.Any(c => c.Tabla == tabla && c.Columna == columna) || Obsoletas.Any(c => c.Tabla == tabla && c.Columna == columna);
}

/// <summary>Claves de configuracion_app que llevan el id de la empresa: "prefijo:{empresaId}[:…]".</summary>
public static class ConfiguracionPorEmpresa
{
    public static readonly string[] Prefijos =
        ["periodo_trabajo", "correo_cfdi", "correo_cfdi_cc", "formato_pdf_cfdi", "isr_enterado", "adendas_sinube"];

    /// <summary>Expresión regular de PostgreSQL para las claves por empresa.</summary>
    public static string Patron => $"^({string.Join('|', Prefijos)}):[0-9]+(:|$)";

    /// <summary>La misma clave con otro id de empresa; null si no es una clave por empresa.</summary>
    public static string? CambiarEmpresa(string clave, Func<long, long?> mapa)
    {
        string[] partes = clave.Split(':', 3);
        if (partes.Length < 2 || !Prefijos.Contains(partes[0]) || !long.TryParse(partes[1], out long id) || mapa(id) is not long nuevo)
            return null;

        return partes.Length == 2 ? $"{partes[0]}:{nuevo}" : $"{partes[0]}:{nuevo}:{partes[2]}";
    }
}

/// <summary>
/// Formato de texto de COPY de PostgreSQL: columnas separadas por tabulador, \N para nulo y diagonal invertida para
/// escapar. Así los valores viajan con la representación de PostgreSQL y se cargan igual en el destino (fechas,
/// numéricos, bytea…) sin convertirlos en C#.
/// </summary>
public static class CopiaTexto
{
    public const string Nulo = @"\N";

    public static string? Decodificar(string campo)
    {
        if (campo == Nulo)
            return null;
        if (!campo.Contains('\\'))
            return campo;

        var sb = new StringBuilder(campo.Length);
        for (int i = 0; i < campo.Length; i++)
        {
            char c = campo[i];
            if (c != '\\' || i + 1 == campo.Length)
            {
                sb.Append(c);
                continue;
            }

            char s = campo[++i];
            switch (s)
            {
                case 'b': sb.Append('\b'); break;
                case 'f': sb.Append('\f'); break;
                case 'n': sb.Append('\n'); break;
                case 'r': sb.Append('\r'); break;
                case 't': sb.Append('\t'); break;
                case 'v': sb.Append('\v'); break;
                case 'x' when i + 1 < campo.Length && Uri.IsHexDigit(campo[i + 1]):
                {
                    int n = 0, leidos = 0;
                    while (leidos < 2 && i + 1 < campo.Length && Uri.IsHexDigit(campo[i + 1]))
                    {
                        n = n * 16 + Convert.ToInt32(campo[++i].ToString(), 16);
                        leidos++;
                    }
                    sb.Append((char)n);
                    break;
                }
                case >= '0' and <= '7':
                {
                    int n = s - '0', leidos = 1;
                    while (leidos < 3 && i + 1 < campo.Length && campo[i + 1] is >= '0' and <= '7')
                    {
                        n = n * 8 + (campo[++i] - '0');
                        leidos++;
                    }
                    sb.Append((char)n);
                    break;
                }
                default: sb.Append(s); break;
            }
        }

        return sb.ToString();
    }

    public static string Codificar(string? valor)
    {
        if (valor is null)
            return Nulo;

        var sb = new StringBuilder(valor.Length + 8);
        foreach (char c in valor)
        {
            sb.Append(c switch
            {
                '\\' => @"\\",
                '\n' => @"\n",
                '\r' => @"\r",
                '\t' => @"\t",
                _ => c.ToString()
            });
        }

        return sb.ToString();
    }
}

/// <summary>Un renglón de una tabla del paquete. Los campos que no se tocan se escriben tal como llegaron.</summary>
public sealed class Fila(Dictionary<string, int> indices, string[] campos)
{
    public string[] Campos { get; } = campos;

    /// <summary>Nombres de columna del renglón, en orden.</summary>
    public string[] Columnas { get; init; } = [.. indices.OrderBy(x => x.Value).Select(x => x.Key)];

    public bool Tiene(string columna) => indices.ContainsKey(columna);

    public string? this[string columna]
    {
        get => indices.TryGetValue(columna, out int i) ? CopiaTexto.Decodificar(Campos[i]) : null;
        set
        {
            if (indices.TryGetValue(columna, out int i))
                Campos[i] = CopiaTexto.Codificar(value);
        }
    }

    public long? Id(string columna) => long.TryParse(this[columna], out long v) ? v : null;
}

/// <summary>
/// Rutas de archivos del paquete: en el origen una ruta absoluta se vuelve lógica (independiente del equipo) y en el
/// destino la lógica se vuelve la ruta absoluta de ese equipo.
/// <list type="bullet">
/// <item><c>E{id}/XML/…</c>: carpeta de XML de la empresa (la de Empresas o Storage\XML\RFC).</item>
/// <item><c>E{id}/{Carpeta}/…</c>: Storage\{Carpeta}\{id} (Certificados, Cif, ArchivosSat…).</item>
/// <item><c>S/…</c>: cualquier otro archivo de Storage (Logos, Azulejeras…).</item>
/// </list>
/// </summary>
public sealed class RutasMigracion(string storage, IReadOnlyDictionary<long, string> carpetasXml)
{
    /// <summary>Carpetas de Storage que llevan el id de la empresa en la ruta.</summary>
    public static readonly string[] CarpetasPorId = ["Certificados", "Cif", "ArchivosSat", "BuzonTributario", "SatDescargas"];

    private readonly string _storage = Normalizar(storage);

    private static string Normalizar(string ruta) => Path.GetFullPath(ruta).TrimEnd('\\', '/');

    private static string? Relativa(string ruta, string carpeta) =>
        ruta.Length > carpeta.Length + 1 && ruta.StartsWith(carpeta + "\\", StringComparison.OrdinalIgnoreCase)
            ? ruta[(carpeta.Length + 1)..].Replace('\\', '/')
            : null;

    /// <summary>Ruta lógica de una ruta del origen; null si queda fuera de Storage y de las carpetas de XML.</summary>
    public string? Logica(string? ruta, Func<string, string> resolver)
    {
        if (string.IsNullOrWhiteSpace(ruta))
            return null;

        string absoluta;
        try
        {
            absoluta = Normalizar(resolver(ruta));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }

        foreach ((long id, string carpeta) in carpetasXml)
        {
            if (Relativa(absoluta, Normalizar(carpeta)) is string rel)
                return $"E{id}/XML/{rel}";
        }

        if (Relativa(absoluta, _storage) is not string enStorage)
            return null;

        string[] partes = enStorage.Split('/', 3);
        if (partes.Length == 3 && CarpetasPorId.Contains(partes[0], StringComparer.OrdinalIgnoreCase) &&
            long.TryParse(partes[1], out long empresa) && carpetasXml.ContainsKey(empresa))
            return $"E{empresa}/{partes[0]}/{partes[2]}";

        return $"S/{enStorage}";
    }

    /// <summary>
    /// Ruta absoluta en el destino de una ruta lógica. <paramref name="empresas"/> da el id nuevo de cada id del
    /// origen; <paramref name="xmlDestino"/>, la carpeta de XML de cada empresa del destino.
    /// </summary>
    public static string? Fisica(string logica, string storageDestino, Func<long, long?> empresas, Func<long, string> xmlDestino)
    {
        string[] partes = logica.Split('/', 3);
        if (partes.Length < 2 || partes.Any(p => p is "" or "." or ".."))
            return null;

        string carpeta, resto;
        if (partes[0] == "S")
        {
            carpeta = storageDestino;
            resto = logica[2..];
        }
        else if (partes.Length == 3 && partes[0].StartsWith('E') && long.TryParse(partes[0][1..], out long origen) &&
                 empresas(origen) is long nuevo)
        {
            if (partes[1] == "XML")
                carpeta = xmlDestino(nuevo);
            else if (CarpetasPorId.FirstOrDefault(c => c.Equals(partes[1], StringComparison.OrdinalIgnoreCase)) is string porId)
                carpeta = Path.Combine(storageDestino, porId, nuevo.ToString());
            else
                return null;

            resto = partes[2];
        }
        else
        {
            return null;
        }

        // Ninguna ruta del paquete puede salir de su carpeta ("..", otra unidad).
        if (resto.Contains(':'))
            return null;

        string baseCompleta = Path.GetFullPath(carpeta).TrimEnd('\\') + "\\";
        string completa = Path.GetFullPath(Path.Combine(carpeta, resto.Replace('/', '\\')));
        return completa.StartsWith(baseCompleta, StringComparison.OrdinalIgnoreCase) ? completa : null;
    }
}
