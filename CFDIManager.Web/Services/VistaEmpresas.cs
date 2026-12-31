using System.Globalization;
using CFDIParser.Models;

namespace CFDIManager.Web.Services;

/// <summary>Filtro con nombre que se suma a la búsqueda (los KPI de Empresas).</summary>
public sealed record FiltroEmpresas(string Nombre, Func<EmpresaDto, bool> Incluye);

/// <summary>
/// Búsqueda y orden de una lista de empresas, igual en todas las pantallas (Empresas, Periodo de trabajo,
/// Descarga SAT, Herramientas, Analizar SINUBE, Resumen de XML, Usuarios y el selector del encabezado).
/// Cada lista crea la suya: <c>private readonly VistaEmpresas Vista = new();</c>, enlaza <see cref="Busqueda"/>
/// al cuadro de búsqueda y pinta <c>Vista.Aplicar(empresas)</c>. El # de la lista es <c>EmpresaId</c>
/// (número de registro), no la posición, para que se conserve al ordenar o buscar.
/// </summary>
public sealed class VistaEmpresas
{
    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");

    /// <summary>Alfabético en español sin distinguir mayúsculas.</summary>
    public static readonly StringComparer Alfabetico = StringComparer.Create(Mx, ignoreCase: true);

    public const string PorNumero = "numero";
    public const string PorRfc = "rfc";
    public const string PorEmpresa = "empresa";

    /// <param name="orden">Columna inicial: <see cref="PorNumero"/>, <see cref="PorRfc"/>, <see cref="PorEmpresa"/> u otra propia de la pantalla.</param>
    public VistaEmpresas(string orden = PorEmpresa) => Orden = orden;

    /// <summary>El nombre que la lista enseña y por el que ordena la columna Empresa: razón social (por omisión) o <c>e => e.NombreParaMostrar</c>.</summary>
    public Func<EmpresaDto, string> Nombre { get; init; } = RazonSocial;

    /// <summary>Texto del cuadro de búsqueda.</summary>
    public string Busqueda { get; set; } = "";

    /// <summary>Se aplica junto con la búsqueda; null: todas.</summary>
    public FiltroEmpresas? Filtro { get; set; }

    /// <summary>Columna por la que se ordena.</summary>
    public string Orden { get; private set; }

    public bool Descendente { get; private set; }

    /// <summary>Clic en un encabezado: ordena por esa columna; otro clic en la misma la invierte.</summary>
    public void Ordenar(string columna)
    {
        Descendente = Orden == columna && !Descendente;
        Orden = columna;
    }

    /// <summary>Clase del botón del encabezado (estilo <c>th .orden</c> de tarjetas.css).</summary>
    public string ClaseBoton(string columna) => Orden == columna ? "orden activo" : "orden";

    /// <summary>Ícono Tabler (<c>ti</c>) del encabezado: flechas si no ordena por ella, números o letras si sí.</summary>
    public string Icono(string columna) =>
        Orden != columna ? "ti-arrows-sort"
        : columna == PorNumero ? (Descendente ? "ti-sort-descending-numbers" : "ti-sort-ascending-numbers")
        : Descendente ? "ti-sort-descending-letters" : "ti-sort-ascending-letters";

    /// <summary>Filtra con la búsqueda y ordena. <paramref name="tambien"/> agrega campos propios de la pantalla (por ejemplo, usuarios asignados).</summary>
    public List<EmpresaDto> Aplicar(IEnumerable<EmpresaDto> empresas, Func<EmpresaDto, string, bool>? tambien = null) =>
        Ordenadas(Filtrar(empresas, tambien));

    /// <summary>Solo la búsqueda y el filtro, en el orden en que llegan.</summary>
    public IEnumerable<EmpresaDto> Filtrar(IEnumerable<EmpresaDto> empresas, Func<EmpresaDto, string, bool>? tambien = null) =>
        Buscar(Filtro is null ? empresas : empresas.Where(Filtro.Incluye), Busqueda, tambien);

    /// <summary>Para listas sin orden por encabezado (selectores): número(s), RFC, nombre corto o razón social.</summary>
    public static IEnumerable<EmpresaDto> Buscar(IEnumerable<EmpresaDto> empresas, string? busqueda, Func<EmpresaDto, string, bool>? tambien = null)
    {
        string b = (busqueda ?? "").Trim();
        if (b == "")
            return empresas;

        HashSet<long>? numeros = NumerosBuscados(b);
        return empresas.Where(e => numeros?.Contains(e.EmpresaId) == true || Coincide(e, b) || tambien?.Invoke(e, b) == true);
    }

    /// <summary>Ordena por número, RFC o <see cref="Nombre"/>. Una columna propia de la pantalla cae en el orden por nombre.</summary>
    public List<EmpresaDto> Ordenadas(IEnumerable<EmpresaDto> empresas)
    {
        IOrderedEnumerable<EmpresaDto> ordenadas = Orden switch
        {
            PorNumero => Descendente ? empresas.OrderByDescending(e => e.EmpresaId) : empresas.OrderBy(e => e.EmpresaId),
            PorRfc => Descendente ? empresas.OrderByDescending(e => e.Rfc, Alfabetico) : empresas.OrderBy(e => e.Rfc, Alfabetico),
            _ => Descendente ? empresas.OrderByDescending(Nombre, Alfabetico) : empresas.OrderBy(Nombre, Alfabetico)
        };

        return ordenadas.ToList();
    }

    /// <summary>RFC, nombre corto o razón social que contienen el texto.</summary>
    public static bool Coincide(EmpresaDto e, string busqueda) =>
        e.Rfc.Contains(busqueda, StringComparison.OrdinalIgnoreCase) ||
        e.NombreParaMostrar.Contains(busqueda, StringComparison.OrdinalIgnoreCase) ||
        e.RazonSocial.Contains(busqueda, StringComparison.OrdinalIgnoreCase);

    /// <summary>"42" o "42, 78 94": números de empresa exactos. Null si la búsqueda trae algo que no sea número.</summary>
    public static HashSet<long>? NumerosBuscados(string busqueda)
    {
        HashSet<long> numeros = [];
        foreach (string parte in busqueda.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!long.TryParse(parte, NumberStyles.None, CultureInfo.InvariantCulture, out long n))
                return null;

            numeros.Add(n);
        }

        return numeros.Count == 0 ? null : numeros;
    }

    /// <summary>Razón social; si falta, el nombre corto.</summary>
    public static string RazonSocial(EmpresaDto e) => string.IsNullOrWhiteSpace(e.RazonSocial) ? e.NombreParaMostrar : e.RazonSocial;

    /// <summary>Subtítulo de los PDF/Excel de una lista: "e.firma por vencer · Búsqueda: …" o null.</summary>
    public string? Subtitulo =>
        string.Join(" · ", new[] { Filtro?.Nombre, Busqueda.Trim() is { Length: > 0 } b ? $"Búsqueda: {b}" : null }.OfType<string>())
            is { Length: > 0 } texto ? texto : null;
}
