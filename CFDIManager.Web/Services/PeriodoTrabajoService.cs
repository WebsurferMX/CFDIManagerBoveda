using CFDIParser.Services;
using Microsoft.Extensions.Caching.Memory;

namespace CFDIManager.Web.Services;

/// <summary>
/// Mes con el que abren las pantallas para una empresa: automático (mes en curso) o un mes fijo, útil para terminar
/// un mes cuando ya empezó el siguiente. Se define en Empresas → General (una) o en Herramientas (varias de golpe).
/// </summary>
public sealed class PeriodoTrabajoService(IServiceScopeFactory scopes, IMemoryCache cache)
{
    // Antes era uno solo para toda la app (Herramientas); al primer uso se copia a cada empresa y se borra.
    private const string ClaveGeneral = "periodo_trabajo";

    // El servicio y la app de desarrollo comparten la base: se relee cada minuto.
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(1);

    private static readonly Lock Candado = new();
    private bool _migrado;

    private static string Clave(long empresaId) => $"periodo_trabajo:{empresaId}";

    private static string LlaveCache(long empresaId) => $"periodo-trabajo:{empresaId}";

    /// <summary>Periodo de trabajo de la empresa (automático si no tiene uno o si es 0).</summary>
    public PeriodoEmpresa De(long empresaId)
    {
        if (empresaId <= 0)
            return new PeriodoEmpresa(null);

        MigrarGeneral();

        return cache.GetOrCreate(LlaveCache(empresaId), entrada =>
        {
            entrada.AbsoluteExpirationRelativeToNow = Vigencia;
            using IServiceScope scope = scopes.CreateScope();
            return new PeriodoEmpresa(Leer(scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().ObtenerConfiguracionApp(Clave(empresaId))));
        })!;
    }

    /// <summary>Guarda el mes fijo (primer día) de la empresa, o null para volver al automático.</summary>
    public void Guardar(long empresaId, DateTime? mes)
    {
        using IServiceScope scope = scopes.CreateScope();
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>()
            .GuardarConfiguracionApp(Clave(empresaId), mes is DateTime m ? $"{m:yyyy-MM}" : "");

        cache.Remove(LlaveCache(empresaId));
    }

    /// <summary>El mes fijo general que hubiera en Herramientas pasa a todas las empresas que no tengan uno propio.</summary>
    private void MigrarGeneral()
    {
        if (_migrado)
            return;

        lock (Candado)
        {
            if (_migrado)
                return;

            using IServiceScope scope = scopes.CreateScope();
            PostgreSqlRepository repo = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
            string? general = repo.ObtenerConfiguracionApp(ClaveGeneral);

            if (Leer(general) is not null)
            {
                foreach (long empresaId in repo.ObtenerEmpresas().Select(e => e.EmpresaId))
                {
                    if (repo.ObtenerConfiguracionApp(Clave(empresaId)) is null)
                        repo.GuardarConfiguracionApp(Clave(empresaId), general!);
                }

                repo.GuardarConfiguracionApp(ClaveGeneral, "");
            }

            _migrado = true;
        }
    }

    private static DateTime? Leer(string? valor) =>
        DateTime.TryParseExact(valor, "yyyy-MM", null, System.Globalization.DateTimeStyles.None, out DateTime mes)
            ? mes
            : null;
}

/// <summary>Periodo de trabajo de una empresa: mes fijo o automático (mes en curso).</summary>
public sealed record PeriodoEmpresa(DateTime? MesFijo)
{
    public bool EsAutomatico => MesFijo is null;

    /// <summary>Primer día del mes de trabajo.</summary>
    public DateTime Inicio => MesFijo ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

    /// <summary>Hoy en automático; con mes fijo, su último día (o hoy si es el mes en curso).</summary>
    public DateTime Fin =>
        MesFijo is DateTime mes && mes.AddMonths(1) <= DateTime.Today
            ? mes.AddMonths(1).AddDays(-1)
            : DateTime.Today;

    public int Anio => Inicio.Year;

    public int Mes => Inicio.Month;
}
