using CFDIParser.Models;
using CFDIParser.Services;
using Npgsql;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>ISN de un estado y periodo: base de los recibos, impuesto calculado con la tasa vigente y lo capturado como pagado.</summary>
public sealed class IsnPeriodoDto
{
    public string ClaveEstado { get; set; } = "";
    public int Anio { get; set; }

    /// <summary>Mes del periodo; en bimestrales, el mes par que cierra el bimestre.</summary>
    public int Mes { get; set; }
    public bool Bimestral { get; set; }
    public decimal Base { get; set; }
    public int Recibos { get; set; }

    /// <summary>Recibos sin ClaveEntFed que se asignaron al estado por el código postal del lugar de expedición.</summary>
    public int RecibosSinClave { get; set; }

    /// <summary>Tasa efectiva aplicada (con el adicional y el tramo); null si el estado no tiene tasa.</summary>
    public decimal? Tasa { get; set; }
    public decimal? Calculado { get; set; }
    public bool TasaVerificada { get; set; }
    public string? NotaTasa { get; set; }
    public DateTime? Vence { get; set; }
    public decimal? Pagado { get; set; }
    public DateTime? FechaPago { get; set; }

    public string Periodo => Bimestral ? $"{Mes - 1:00}-{Mes:00}/{Anio}" : $"{Mes:00}/{Anio}";
}

/// <summary>
/// Cálculo del impuesto sobre nóminas (sección 5 del plan de riesgo). La base es Σ (gravado + exento) de las percepciones de
/// los recibos vigentes del estado (nomina12:Receptor/@ClaveEntFed; DIF = CMX) con fecha de pago en el periodo, sin las
/// percepciones excluidas para ese estado o para todos ('*'). Un recibo sin ClaveEntFed va al estado del código postal del
/// lugar de expedición. FIJA: base · tasa · (1 + adicional); TRAMOS: base · tasa del tramo que contiene la base.
/// </summary>
public static class IsnService
{
    /// <summary>Periodos con base o con pago capturado cuyo mes cae en [desde, hasta).</summary>
    public static List<IsnPeriodoDto> Calcular(NpgsqlConnection conn, long empresaId, DateTime desde, DateTime hasta)
    {
        List<IsnTasaDto> tasas = PostgreSqlRepository.ObtenerTasasIsn(conn);
        HashSet<(string Estado, string Tipo)> excluidas = PostgreSqlRepository.ObtenerExclusionesIsn(conn);
        List<IsnBaseDto> filas = PostgreSqlRepository.ObtenerBaseIsn(conn, empresaId, desde, hasta);
        List<IsnPagoDto> pagos = PostgreSqlRepository.ObtenerIsnPagos(conn, empresaId, desde, hasta);

        var periodos = new Dictionary<(string, int, int), IsnPeriodoDto>();

        IsnPeriodoDto Periodo(string estado, int anio, int mes)
        {
            IsnTasaDto? tasa = TasaVigente(tasas, estado, new DateTime(anio, mes, 1));
            bool bimestral = tasa?.Periodicidad == "BIMESTRAL";
            int cierre = bimestral ? (mes + 1) / 2 * 2 : mes;

            if (!periodos.TryGetValue((estado, anio, cierre), out IsnPeriodoDto? p))
            {
                p = new IsnPeriodoDto { ClaveEstado = estado, Anio = anio, Mes = cierre, Bimestral = bimestral };
                periodos[(estado, anio, cierre)] = p;
            }

            return p;
        }

        // Un recibo aparece en una fila por tipo de percepción: el número de recibos del estado y mes se aproxima con el máximo
        // por tipo (solo se muestra).
        foreach (var grupo in filas.GroupBy(f => (Estado: Estado(f.ClaveEntFed, f.LugarExpedicion), f.ClaveEntFed is null, f.Anio, f.Mes)))
        {
            IsnPeriodoDto p = Periodo(grupo.Key.Estado, grupo.Key.Anio, grupo.Key.Mes);
            decimal baseMes = grupo
                .Where(f => !excluidas.Contains(("*", f.TipoPercepcion)) && !excluidas.Contains((grupo.Key.Estado, f.TipoPercepcion)))
                .Sum(f => f.Importe);
            int recibos = grupo.Max(f => f.Recibos);

            p.Base += baseMes;
            p.Recibos += recibos;
            if (grupo.Key.Item2)
                p.RecibosSinClave += recibos;
        }

        foreach (IsnPagoDto pago in pagos)
        {
            IsnPeriodoDto p = Periodo(pago.ClaveEstado, pago.Anio, pago.Mes);
            p.Pagado = (p.Pagado ?? 0) + pago.Importe;
            p.FechaPago = pago.FechaPago is DateTime f && (p.FechaPago is null || f > p.FechaPago) ? f : p.FechaPago;
        }

        foreach (IsnPeriodoDto p in periodos.Values)
        {
            DateTime inicio = new(p.Anio, p.Bimestral ? p.Mes - 1 : p.Mes, 1);
            IsnTasaDto? tasa = TasaVigente(tasas, p.ClaveEstado, inicio);
            if (tasa is null)
            {
                p.NotaTasa = "sin tasa en el catálogo";
                continue;
            }

            p.TasaVerificada = tasa.Verificada;
            p.NotaTasa = tasa.VigenteDesde > inicio ? $"se usó la tasa vigente desde {tasa.VigenteDesde:dd/MM/yyyy}" : null;

            decimal? t = tasa.Tipo == "TRAMOS"
                ? tasa.Tramos.LastOrDefault(r => p.Base >= r.LimiteInferior)?.Tasa ?? tasa.Tramos.FirstOrDefault()?.Tasa
                : tasa.Tasa * (1 + tasa.AdicionalPct);

            p.Tasa = t;
            p.Calculado = t is decimal tt ? Math.Round(p.Base * tt, 2) : null;

            DateTime mesVence = new DateTime(p.Anio, p.Mes, 1).AddMonths(1);
            p.Vence = mesVence.AddDays(Math.Min(tasa.DiaVencimiento, DateTime.DaysInMonth(mesVence.Year, mesVence.Month)) - 1);
        }

        return periodos.Values.OrderBy(p => p.Anio).ThenBy(p => p.Mes).ThenBy(p => p.ClaveEstado).ToList();
    }

    /// <summary>La tasa vigente en la fecha; antes de la primera vigencia del catálogo, la primera (con nota).</summary>
    public static IsnTasaDto? TasaVigente(List<IsnTasaDto> tasas, string estado, DateTime fecha)
    {
        var delEstado = tasas.Where(t => t.ClaveEstado == estado).OrderBy(t => t.VigenteDesde).ToList();
        return delEstado.LastOrDefault(t => t.VigenteDesde <= fecha && (t.VigenteHasta is null || t.VigenteHasta >= fecha))
               ?? delEstado.FirstOrDefault(t => t.VigenteDesde > fecha);
    }

    /// <summary>Clave c_Estado del recibo: ClaveEntFed (DIF = CMX) o, sin ella, la del código postal de expedición ("?" si no se sabe).</summary>
    public static string Estado(string? claveEntFed, string? lugarExpedicion)
    {
        if (claveEntFed is { Length: > 0 } clave)
            return clave == "DIF" ? "CMX" : clave;

        return lugarExpedicion is { Length: >= 2 } cp && int.TryParse(cp[..2], out int prefijo) ? EstadoPorCp(prefijo) : "?";
    }

    // Primeros dos dígitos del código postal (SEPOMEX) → c_Estado.
    private static string EstadoPorCp(int p) => p switch
    {
        <= 16 => "CMX",
        20 => "AGU",
        21 or 22 => "BCN",
        23 => "BCS",
        24 => "CAM",
        >= 25 and <= 27 => "COA",
        28 => "COL",
        29 or 30 => "CHP",
        >= 31 and <= 33 => "CHH",
        34 or 35 => "DUR",
        >= 36 and <= 38 => "GUA",
        >= 39 and <= 41 => "GRO",
        42 or 43 => "HID",
        >= 44 and <= 49 => "JAL",
        >= 50 and <= 57 => "MEX",
        >= 58 and <= 61 => "MIC",
        62 => "MOR",
        63 => "NAY",
        >= 64 and <= 67 => "NLE",
        >= 68 and <= 71 => "OAX",
        >= 72 and <= 75 => "PUE",
        76 => "QUE",
        77 => "ROO",
        78 or 79 => "SLP",
        >= 80 and <= 82 => "SIN",
        >= 83 and <= 85 => "SON",
        86 => "TAB",
        >= 87 and <= 89 => "TAM",
        90 => "TLA",
        >= 91 and <= 96 => "VER",
        97 => "YUC",
        98 or 99 => "ZAC",
        _ => "?"
    };
}
