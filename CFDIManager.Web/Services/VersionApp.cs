using System.Reflection;

namespace CFDIManager.Web.Services;

/// <summary>
/// Versión de CFDI Manager (Directory.Build.props: VersionPrefix y VersionSuffix), la misma de la app de escritorio.
/// La etiqueta de estabilidad sale del sufijo: sin sufijo, Estable; rc, Candidata; beta, Beta; alpha, Alfa.
/// </summary>
public static class VersionApp
{
    private static readonly string Informativa =
        typeof(VersionApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    /// <summary>Versión con su etiqueta, sin el commit (p. ej. 0.2.0-beta.1).</summary>
    public static string Numero { get; } = Informativa.Split('+')[0];

    /// <summary>Commit de la compilación (7 caracteres) o null.</summary>
    public static string? Commit { get; } =
        Informativa.Split('+', 2) is [_, var c] ? c[..Math.Min(7, c.Length)] : null;

    /// <summary>Fecha de la compilación instalada (la del ensamblado).</summary>
    public static DateTime Fecha { get; } = File.GetLastWriteTime(typeof(VersionApp).Assembly.Location);

    /// <summary>
    /// Forma corta para la pantalla: 0.1.19-alpha.1 → 0.1.19a1, -beta.2 → b2, -rc.1 → rc1; la estable queda igual.
    /// Por dentro (compilación, GitHub, actualizaciones) se usa la completa, que es la que entienden .NET y Velopack.
    /// </summary>
    public static string Corta(string? version)
    {
        string limpia = (version ?? "").Split('+')[0];

        if (limpia.Split('-', 2) is not [var numero, var sufijo])
            return limpia;

        string[] partes = sufijo.Split('.', 2);
        string letra = partes[0].ToLowerInvariant() switch
        {
            "alpha" => "a",
            "beta" => "b",
            "rc" => "rc",
            var otra => "-" + otra + (partes.Length > 1 ? "." : "")
        };

        return numero + letra + (partes.Length > 1 ? partes[1] : "");
    }

    /// <summary>Nombre de la etiqueta de estabilidad de una versión (Estable, Candidata, Beta o Alfa).</summary>
    public static string Etiqueta(string? version) => Clave(version) switch
    {
        "rc" => "Candidata",
        "beta" => "Beta",
        "alpha" => "Alfa",
        "" => "Estable",
        var otra => otra
    };

    /// <summary>Clave de la etiqueta (alpha, beta, rc; vacía si es estable), para el color.</summary>
    public static string Clave(string? version) =>
        (version ?? "").Split('+')[0].Split('-', 2) is [_, var sufijo]
            ? sufijo.Split('.')[0].ToLowerInvariant()
            : "";
}
