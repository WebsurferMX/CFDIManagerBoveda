using System.Globalization;
using CFDIManager.Web.Services.Sat;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>
/// Plazos de envío de la contabilidad electrónica (RMF, regla 2.8.1.6, fracciones I y II):
/// <list type="bullet">
/// <item>Balanza mensual: personas morales a más tardar el día 3 y personas físicas el día 5 del segundo mes posterior al periodo.</item>
/// <item>Balanza de cierre (mes 13): morales a más tardar el 20 de abril y físicas el 22 de mayo del año siguiente.</item>
/// <item>Catálogo de cuentas: con la primera balanza, y si se modifica, a más tardar al vencimiento de la balanza del mes de la modificación.</item>
/// </list>
/// Si el plazo cae en sábado o domingo se corre al lunes (CFF art. 12); los días festivos no se consideran.
/// </summary>
public static class CalendarioContabilidad
{
    /// <summary>RFC de 12 caracteres: persona moral; de 13: persona física.</summary>
    public static bool EsPersonaMoral(string rfc) => rfc.Trim().Length == 12;

    public static DateTime Vencimiento(string rfc, int anio, int mes)
    {
        bool moral = EsPersonaMoral(rfc);

        DateTime fecha = mes == 13
            ? moral ? new DateTime(anio + 1, 4, 20) : new DateTime(anio + 1, 5, 22)
            : new DateTime(anio, mes, 1).AddMonths(2).AddDays((moral ? 3 : 5) - 1);

        return fecha.DayOfWeek switch
        {
            DayOfWeek.Saturday => fecha.AddDays(2),
            DayOfWeek.Sunday => fecha.AddDays(1),
            _ => fecha
        };
    }

    /// <summary>El periodo cuya balanza mensual vence en el mes de <paramref name="hoy"/> (dos meses antes).</summary>
    public static (int Anio, int Mes) PeriodoQueSeEnvia(DateTime hoy)
    {
        DateTime periodo = new DateTime(hoy.Year, hoy.Month, 1).AddMonths(-2);
        return (periodo.Year, periodo.Month);
    }

    /// <summary>El último mes (1 a 12) cuyo plazo ya venció a la fecha <paramref name="hoy"/>.</summary>
    public static (int Anio, int Mes) UltimoVencido(string rfc, DateTime hoy)
    {
        var periodo = new DateTime(hoy.Year, hoy.Month, 1);

        while (Vencimiento(rfc, periodo.Year, periodo.Month) >= hoy.Date)
            periodo = periodo.AddMonths(-1);

        return (periodo.Year, periodo.Month);
    }

    /// <summary>Fecha contenida en el RFC (constitución de la persona moral o nacimiento de la física).</summary>
    public static DateTime? FechaDelRfc(string rfc)
    {
        string r = rfc.Trim().ToUpperInvariant();
        int inicio = r.Length == 12 ? 3 : r.Length == 13 ? 4 : -1;

        if (inicio < 0 || !DateTime.TryParseExact(r.Substring(inicio, 6), "yyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime fecha))
            return null;

        return fecha > DateTime.Today ? fecha.AddYears(-100) : fecha;
    }

    /// <summary>
    /// Periodos de envío mensual desde <paramref name="desde"/> hasta el último mes cerrado, con su vencimiento y lo que el SAT
    /// tiene de catálogo y balanza. Incluye la balanza de cierre (mes 13) de cada año completo.
    /// </summary>
    public static List<PeriodoEnvio> Periodos(string rfc, DateTime desde, DateTime hoy, IReadOnlyList<AcuseContabilidadSat> acuses, bool obligada = true)
    {
        var mensuales = acuses.Where(a => a.EnvioMensual).ToList();
        var lista = new List<PeriodoEnvio>();

        for (int anio = desde.Year; anio <= hoy.Year; anio++)
        {
            int primerMes = anio == desde.Year ? desde.Month : 1;
            int ultimoMes = anio == hoy.Year ? hoy.Month - 1 : 13;

            for (int mes = primerMes; mes <= ultimoMes; mes++)
            {
                List<AcuseContabilidadSat> delPeriodo = mensuales.Where(a => a.Anio == anio && a.Mes == mes).ToList();
                AcuseContabilidadSat? balanza = Mejor(delPeriodo.Where(a => a.Tipo is "BN" or "BC"));
                AcuseContabilidadSat? catalogo = Mejor(delPeriodo.Where(a => a.Tipo == "CT"));
                AcuseContabilidadSat? catalogoAnterior = catalogo is { Aceptado: true }
                    ? null
                    : mensuales.Where(a => a.Tipo == "CT" && a.Aceptado && (a.Anio < anio || a.Anio == anio && a.Mes < mes))
                        .OrderByDescending(a => a.Anio).ThenByDescending(a => a.Mes).FirstOrDefault();

                lista.Add(new PeriodoEnvio(anio, mes, Vencimiento(rfc, anio, mes), hoy.Date, balanza, catalogo, catalogoAnterior,
                    delPeriodo.Where(a => a.Tipo is "BN" or "BC").OrderBy(a => a.FechaRecepcion).ToList()) { Obligada = obligada });
            }
        }

        return lista;
    }

    /// <summary>Aceptado antes que recibido, recibido antes que rechazado; entre iguales, el más reciente.</summary>
    private static AcuseContabilidadSat? Mejor(IEnumerable<AcuseContabilidadSat> acuses) =>
        acuses.OrderByDescending(a => a.Aceptado ? 2 : a.Rechazado ? 0 : 1).ThenByDescending(a => a.FechaRecepcion).FirstOrDefault();
}

public enum EstadoEnvio { Aceptado, EnProceso, Rechazado, Falta, PorVencer, NoAplica }

/// <summary>Un mes (o el 13 de cierre) con su vencimiento y lo que el SAT tiene de balanza y catálogo.</summary>
public sealed record PeriodoEnvio(
    int Anio, int Mes, DateTime Vence, DateTime Hoy, AcuseContabilidadSat? Balanza, AcuseContabilidadSat? Catalogo,
    AcuseContabilidadSat? CatalogoAnterior, List<AcuseContabilidadSat> Balanzas)
{
    /// <summary>False si la empresa no está obligada (persona física sin régimen con contabilidad): nada falta.</summary>
    public bool Obligada { get; init; } = true;

    public bool Vencido => Hoy > Vence;

    public string Nombre => Mes == 13 ? $"Cierre {Anio}" : new DateTime(Anio, Mes, 1).ToString("MMMM yyyy", new CultureInfo("es-MX"));

    public EstadoEnvio EstadoBalanza => Estado(Balanza);

    /// <summary>El catálogo hace falta en el periodo si nunca se ha aceptado uno hasta ese mes; no aplica a la balanza de cierre.</summary>
    public EstadoEnvio EstadoCatalogo => Mes == 13 && Catalogo is null ? EstadoEnvio.NoAplica : CatalogoAnterior is not null && Catalogo is not { Aceptado: true } ? EstadoEnvio.Aceptado : Estado(Catalogo);

    /// <summary>Hay que enviar algo de este periodo (balanza o catálogo) y no está en el SAT.</summary>
    public bool Pendiente =>
        EstadoBalanza is EstadoEnvio.Falta or EstadoEnvio.Rechazado
        || EstadoCatalogo is EstadoEnvio.Falta or EstadoEnvio.Rechazado;

    /// <summary>Si la balanza normal ya está aceptada, lo que sigue es una complementaria.</summary>
    public bool SiguienteEsComplementaria => Balanzas.Any(b => b.Tipo == "BN" && !b.Rechazado);

    private EstadoEnvio Estado(AcuseContabilidadSat? acuse) => acuse switch
    {
        { Aceptado: true } => EstadoEnvio.Aceptado,
        { Rechazado: true } => EstadoEnvio.Rechazado,
        not null => EstadoEnvio.EnProceso,
        null => !Obligada ? EstadoEnvio.NoAplica : Vencido ? EstadoEnvio.Falta : EstadoEnvio.PorVencer
    };
}
