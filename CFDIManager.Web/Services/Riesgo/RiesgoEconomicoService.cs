using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>Renglón de la matriz de riesgo: de dónde sale el factor.</summary>
public enum FlujoRiesgo { Emitidos, Recibidos, PagosClientes, PagosProveedores, Nomina, Obligaciones }

/// <summary>Columna de la matriz: Urgente = crítico o con penalización; Relevante = con puntos; Informativo = sin puntos.</summary>
public enum NivelRiesgo { Urgente, Relevante, Informativo }

/// <summary>Un factor (regla disparada) con su riesgo en pesos.</summary>
public sealed class FactorRiesgo
{
    public required HallazgoRiesgoDto Hallazgo { get; init; }
    public FlujoRiesgo Flujo { get; init; }
    public NivelRiesgo Nivel { get; init; }

    public decimal Isr { get; init; }
    public decimal Ptu { get; init; }

    /// <summary>IVA (trasladado o acreditable) en riesgo.</summary>
    public decimal Iva { get; init; }

    /// <summary>Impuesto sobre nóminas (estatal).</summary>
    public decimal Isn { get; init; }

    /// <summary>Multa mínima estimada (CFF y Anexo 5 RMF 2026).</summary>
    public decimal Multa { get; init; }

    public string Fundamento { get; init; } = "";

    /// <summary>Motivo de revisión profunda del SAT.</summary>
    public bool Auditoria { get; init; }

    /// <summary>Supuesto para dejar sin efectos el CSD (Art. 17-H Bis CFF).</summary>
    public bool CancelacionCsd { get; init; }

    public decimal Impuestos => Isr + Ptu + Iva + Isn;
    public decimal Riesgo => Impuestos + Multa;
}

/// <summary>Riesgo en pesos de una evaluación.</summary>
public sealed class RiesgoEconomico
{
    public required EvaluacionRiesgoDto Evaluacion { get; init; }
    public List<FactorRiesgo> Factores { get; init; } = [];

    public decimal Isr => Factores.Sum(f => f.Isr);
    public decimal Ptu => Factores.Sum(f => f.Ptu);
    public decimal Iva => Factores.Sum(f => f.Iva);
    public decimal Isn => Factores.Sum(f => f.Isn);
    public decimal Impuestos => Factores.Sum(f => f.Impuestos);
    public decimal Multas => Factores.Sum(f => f.Multa);
    public decimal Total => Impuestos + Multas;
    public int Cfdi => Factores.Sum(f => f.Hallazgo.NumCfdi);
}

/// <summary>
/// Convierte los hallazgos de una evaluación en riesgo en pesos, como estimación mínima:
/// <list type="bullet">
/// <item>Deducción en riesgo (proveedores 69-B, 49 Bis o con CSD sin efectos): ISR 30 % y PTU 10 % de la base, y el IVA
/// acreditable del CFDI.</item>
/// <item>Gastos PPD sin complemento de pago o con saldo insoluto: el IVA de lo que falta pagar no es acreditable (LIVA
/// art. 5, fr. III); lo ya pagado sí lo es.</item>
/// <item>ISR de nómina no enterado y diferencia de ISN: el monto del hallazgo.</item>
/// <item>Multa por contribuciones omitidas: 55 % del ISR y el IVA (CFF art. 76).</item>
/// <item>Multas formales con el mínimo del Anexo 5 RMF 2026: CFDI sin requisitos (art. 83-VII, multa 84-IV a: $22,300 por
/// regla), declaraciones mensuales o anuales sin presentar (art. 82-I a: $2,050 por declaración), DIOT sin presentar (art.
/// 81-XXVI, multa 82-XXVI: $14,880 por mes) y cancelación extemporánea (art. 82-XLII: 5 % del
/// monto de cada CFDI).</item>
/// </list>
/// </summary>
public sealed class RiesgoEconomicoService(PostgreSqlRepository repo)
{
    public const decimal TasaIsr = 0.30m;
    public const decimal TasaPtu = 0.10m;
    public const decimal MultaOmision = 0.55m;
    public const decimal MultaCfdi = 22_300m;
    public const decimal MultaDeclaracion = 2_050m;
    public const decimal MultaDiot = 14_880m;
    public const decimal MultaCancelacion = 0.05m;

    private static readonly HashSet<string> DeduccionEnRiesgo = ["T01", "T02", "T10", "T12"];
    private static readonly HashSet<string> RequisitosCfdi = ["F01", "F02", "F03", "F05", "F09", "F10"];
    private static readonly HashSet<string> Auditoria = ["T01", "T02", "T05", "T06", "T10", "T11", "T14", "C01", "C03"];
    private static readonly HashSet<string> Csd = ["T05", "T06", "T11", "T13", "T14"];

    public static FlujoRiesgo FlujoDe(string reglaId) => reglaId switch
    {
        "F01" or "F02" or "F06" or "F07" or "F08" or "F09" or "T07" => FlujoRiesgo.Emitidos,
        "F03" or "F04" or "F05" or "F10" => FlujoRiesgo.PagosClientes,
        "T01" or "T02" or "T03" or "T04" or "T08" or "T10" or "T12" or "F12" => FlujoRiesgo.Recibidos,
        "F11" => FlujoRiesgo.PagosProveedores,
        "C06" or "C07" or "C08" => FlujoRiesgo.Nomina,
        _ => FlujoRiesgo.Obligaciones
    };

    public static NivelRiesgo NivelDe(HallazgoRiesgoDto h) =>
        h.Critico || h.Penalizacion > 0 ? NivelRiesgo.Urgente : h.Puntos > 0 ? NivelRiesgo.Relevante : NivelRiesgo.Informativo;

    /// <summary>Solo cuentan los hallazgos que encontraron algo (las reglas en cero o con aviso no son factores).</summary>
    public static bool EsFactor(HallazgoRiesgoDto h) => h.Valor > 0 || h.Puntos > 0 || h.Penalizacion > 0 || h.NumCfdi > 0;

    public RiesgoEconomico Calcular(EvaluacionRiesgoDto evaluacion)
    {
        List<HallazgoRiesgoDto> hallazgos = evaluacion.Hallazgos.Where(EsFactor).ToList();

        Dictionary<long, (decimal Monto, decimal Base, decimal Iva)> bases = repo.ObtenerBasesHallazgosRiesgo(
            hallazgos.Where(h => (DeduccionEnRiesgo.Contains(h.ReglaId) || h.ReglaId == "F11") && h.NumCfdi > 0).Select(h => h.HallazgoId).ToList(),
            parciales: hallazgos.Where(h => h.ReglaId == "F11").Select(h => h.HallazgoId).ToList());

        return new RiesgoEconomico
        {
            Evaluacion = evaluacion,
            Factores = hallazgos.Select(h => Factor(h, bases.TryGetValue(h.HallazgoId, out var b) ? b : null)).ToList()
        };
    }

    /// <param name="cfdi">Total, base e IVA trasladado de los CFDI del hallazgo; sin ellos se estima con el monto del hallazgo,
    /// que en las reglas de terceros es la base y en F11 el total.</param>
    private static FactorRiesgo Factor(HallazgoRiesgoDto h, (decimal Monto, decimal Base, decimal Iva)? cfdi)
    {
        decimal isr = 0, ptu = 0, iva = 0, isn = 0, multa = 0;
        List<string> fundamento = [];
        decimal monto = h.Monto ?? 0;

        if (DeduccionEnRiesgo.Contains(h.ReglaId))
        {
            decimal baseCfdi = cfdi?.Base ?? monto;
            isr = Math.Round(baseCfdi * TasaIsr, 2);
            ptu = Math.Round(baseCfdi * TasaPtu, 2);
            iva = Math.Round(Math.Max(0, cfdi?.Iva ?? monto * 0.16m), 2);
            fundamento.Add("Deducción e IVA acreditable sin efectos (CFF arts. 69-B, 49 Bis y 17-H)");
        }
        else if (h.ReglaId == "F11")
        {
            iva = Math.Round(Math.Max(0, cfdi?.Iva ?? monto - monto / 1.16m), 2);
            fundamento.Add("IVA no acreditable sin pago (LIVA art. 5, fr. III)");
        }
        else if (h.ReglaId == "C06")
        {
            isr = monto;
            fundamento.Add("ISR retenido no enterado");
        }
        else if (h.ReglaId == "C07")
        {
            isn = monto;
            fundamento.Add("ISN pagado de menos (estatal)");
        }

        if (isr + iva > 0)
        {
            multa += Math.Round((isr + iva) * MultaOmision, 2);
            fundamento.Add("Multa 55 % de lo omitido (CFF art. 76)");
        }

        if (RequisitosCfdi.Contains(h.ReglaId))
        {
            multa += MultaCfdi;
            fundamento.Add("CFDI sin requisitos (CFF art. 83-VII, multa 84-IV a)");
        }
        else if (h.ReglaId is "C04" or "C09")
        {
            multa += MultaDeclaracion * Math.Max(1, h.Valor);
            fundamento.Add("Declaración no presentada (CFF arts. 81-I y 82-I a), por declaración");
        }
        else if (h.ReglaId == "C05")
        {
            multa += MultaDiot * Math.Max(1, h.Valor);
            fundamento.Add("DIOT no presentada (CFF arts. 81-XXVI y 82-XXVI), por mes");
        }
        else if (h.ReglaId == "F06")
        {
            multa += Math.Round(monto * MultaCancelacion, 2);
            fundamento.Add("Cancelación fuera de plazo (CFF art. 82-XLII, 5 %)");
        }

        return new FactorRiesgo
        {
            Hallazgo = h,
            Flujo = FlujoDe(h.ReglaId),
            Nivel = NivelDe(h),
            Isr = isr,
            Ptu = ptu,
            Iva = iva,
            Isn = isn,
            Multa = multa,
            Fundamento = string.Join(" · ", fundamento),
            Auditoria = Auditoria.Contains(h.ReglaId) && (h.Puntos > 0 || h.Penalizacion > 0),
            CancelacionCsd = Csd.Contains(h.ReglaId) ||
                             (h.ReglaId is "C04" or "C09" && h.Clave?.StartsWith(Reglas.Cumplimiento.ClaveRestriccionCsd, StringComparison.Ordinal) == true)
        };
    }
}
