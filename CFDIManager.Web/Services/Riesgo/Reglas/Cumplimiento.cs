using System.Globalization;
using CFDIParser.Models;
using CFDIManager.Web.Services.Cif;
using CFDIManager.Web.Services.Sat;
using Npgsql;

namespace CFDIManager.Web.Services.Riesgo.Reglas;

/// <summary>
/// Módulo 5 (cumplimiento formal y nómina). Las opiniones, la constancia y los acuses son los últimos que se cargaron o
/// descargaron (Storage\ArchivosSat y Storage\Cif): no hay historial, así que un documento emitido más de 30 días después
/// del corte no dice nada del periodo evaluado y la regla no aplica.
/// </summary>
internal static class Cumplimiento
{
    public static readonly CultureInfo Mx = new("es-MX");

    public static string M(decimal? v) => v?.ToString("C2", Mx) ?? "";

    public static string Pct(decimal? v) => v?.ToString("P2", Mx) ?? "";

    /// <summary>Días que una opinión se considera actual (la del SAT dice que vale 30 días naturales).</summary>
    public const int DiasVigencia = 30;

    public static string NombreMes(int anio, int mes) =>
        new DateTime(anio, mes, 1).ToString("MMM yyyy", Mx).Replace(".", "");

    /// <summary>Meses [desde, hasta) cuyo plazo (día del mes siguiente, o el último si dia = 0) ya venció antes del corte.</summary>
    public static IEnumerable<DateTime> MesesVencidos(ContextoRiesgo c, string reglaId, int dia)
    {
        (DateTime desde, DateTime hasta) = c.RangoDe(reglaId);
        for (DateTime m = desde; m < hasta; m = m.AddMonths(1))
        {
            DateTime siguiente = m.AddMonths(1);
            DateTime vence = dia == 0 ? siguiente.AddMonths(1).AddDays(-1) : siguiente.AddDays(dia - 1);
            if (vence < c.FechaCorte)
                yield return m;
        }
    }

    /// <summary>Opinión de cumplimiento (C01 SAT, C02 IMSS): NEGATIVA → 1 con penalización; sin opinión, sin sentido reconocido o vencida → aviso sin puntos.</summary>
    public static ResultadoRegla? Opinion(ContextoRiesgo c, OpinionCumplimientoDto? opinion, string quien)
    {
        if (opinion is null)
            return ResultadoRegla.ConAviso($"No hay opinión de cumplimiento {quien} cargada.");

        DateTime fecha = (opinion.FechaEmision ?? opinion.Cargada).Date;
        if (fecha >= c.FechaCorte.AddDays(DiasVigencia))
            return null;

        string sentido = opinion.Sentido.ToUpperInvariant();
        string detalle = $"Opinión {quien} {sentido} del {fecha:dd/MM/yyyy}" + (opinion.Folio is { Length: > 0 } f ? $" (folio {f})" : "");

        if (sentido.StartsWith("NEGATIV", StringComparison.Ordinal))
            return new ResultadoRegla { Valor = 1, Mensaje = detalle + ".", Clave = sentido };

        if (sentido == "PENDIENTE")
            return ResultadoRegla.ConAviso(detalle + ": no se reconoció el sentido en el PDF.", sentido);

        int dias = (c.FechaCorte.AddDays(-1) - fecha).Days;
        if (dias > DiasVigencia)
            return ResultadoRegla.ConAviso($"{detalle}: tiene {dias} días; hay que sacar una nueva.", sentido);

        return ResultadoRegla.Cero(detalle + ".");
    }

    public static async Task<bool> TimbroNominaAsync(ContextoRiesgo c, CancellationToken ct)
    {
        (DateTime desde, DateTime hasta) = c.Rango("DOCE_MESES");
        await using NpgsqlCommand cmd = c.Comando(@"
            SELECT EXISTS (SELECT 1 FROM cfdi
                           WHERE empresa_id = @empresa_id AND tipo_cfdi = 'N' AND clasificacion IN ('EMITIDO', 'PROPIO')
                             AND fecha_emision >= @desde AND fecha_emision < @hasta);");
        cmd.Parameters.AddWithValue("@desde", desde);
        cmd.Parameters.AddWithValue("@hasta", hasta);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Prefijo de la clave de C04 cuando se cumple el supuesto de restricción del CSD (CFF art. 17-H Bis, fr. I).</summary>
    public const string ClaveRestriccionCsd = "17-H Bis";

    /// <summary>
    /// Declaraciones omitidas en un mismo año calendario que permiten restringir el CSD (CFF art. 17-H Bis, fr. I): dos o
    /// más provisionales o definitivas, consecutivas o no; tres o más pagos mensuales en RESICO de personas físicas
    /// (LISR Título IV, Capítulo II, Sección IV; segundo párrafo, reformado DOF 07/11/2025).
    /// </summary>
    public static int UmbralRestriccionCsd(PerfilFiscalRiesgoDto perfil) =>
        perfil.TipoPersona == 'F' && perfil.Regimen == "626" ? 3 : 2;

    /// <summary>
    /// C04/C05: meses vencidos de la ventana sin acuse del tipo. Solo cuenta desde el primer acuse de ese tipo que se cargó:
    /// antes no se sabe si se presentó (no se ha cargado). Sin ningún acuse del tipo la regla no aplica.
    /// umbralCsd: si en un año calendario faltan al menos esos meses, la clave es "17-H Bis AAAA" (restricción del CSD).
    /// </summary>
    public static ResultadoRegla? SinAcuse(ContextoRiesgo c, string reglaId, List<DeclaracionSatDto> acuses, string tipo, int dia,
        Func<DateTime, bool>? aplica, string que, int? umbralCsd = null)
    {
        var delTipo = acuses.Where(a => a.Tipo == tipo && a.Periodo is >= 1 and <= 12).ToList();
        if (delTipo.Count == 0)
            return null;

        DateTime primero = delTipo.Min(a => new DateTime(a.Ejercicio, a.Periodo, 1));
        var presentados = delTipo.Select(a => (a.Ejercicio, a.Periodo)).ToHashSet();

        var faltan = MesesVencidos(c, reglaId, dia)
            .Where(m => m >= primero && !presentados.Contains((m.Year, m.Month)) && (aplica is null || aplica(m)))
            .ToList();

        if (faltan.Count == 0)
            return ResultadoRegla.Cero();

        // Años calendario con omisiones suficientes para restringir el CSD; el más reciente da la clave.
        var anios = umbralCsd is int umbral
            ? faltan.GroupBy(m => m.Year).Where(g => g.Count() >= umbral).OrderBy(g => g.Key).ToList()
            : [];

        string csd = anios.Count == 0 ? "" :
            $" Supuesto de restricción del CSD (CFF art. 17-H Bis, fr. I: {umbralCsd} o más omitidas en un año): " +
            string.Join(", ", anios.Select(g => $"{g.Count()} en {g.Key}")) + ".";

        return new ResultadoRegla
        {
            Valor = faltan.Count,
            Mensaje = $"{faltan.Count} {(faltan.Count == 1 ? "mes vencido" : "meses vencidos")} sin acuse de {que}: " +
                      string.Join(", ", faltan.Select(m => NombreMes(m.Year, m.Month))) +
                      $". Se revisa desde {NombreMes(primero.Year, primero.Month)}, el primer acuse cargado." + csd,
            Clave = anios.Count > 0 ? $"{ClaveRestriccionCsd} {anios[^1].Key}" : NombreMes(faltan[^1].Year, faltan[^1].Month)
        };
    }
}

/// <summary>C01: opinión de cumplimiento del SAT (Art. 32-D CFF).</summary>
public sealed class C01OpinionSat(ArchivosSatService archivos) : IReglaRiesgo
{
    public string Id => "C01";

    public Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        Task.FromResult(Cumplimiento.Opinion(c, archivos.ObtenerOpinion(c.EmpresaId, "SAT"), "SAT"));
}

/// <summary>C02: opinión de cumplimiento del IMSS; solo si la empresa timbró nómina en los últimos 12 meses.</summary>
public sealed class C02OpinionImss(ArchivosSatService archivos) : IReglaRiesgo
{
    public string Id => "C02";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Cumplimiento.TimbroNominaAsync(c, ct)
            ? Cumplimiento.Opinion(c, archivos.ObtenerOpinion(c.EmpresaId, "IMSS"), "IMSS")
            : null;
}

/// <summary>C03: estatus en el padrón de la constancia de situación fiscal (ACTIVO o REACTIVADO están bien).</summary>
public sealed class C03EstatusPadron(ConstanciaFiscalService constancias) : IReglaRiesgo
{
    public string Id => "C03";

    public Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        ConstanciaFiscalDto? cif = constancias.Obtener(c.EmpresaId);
        if (cif is null || cif.Cargada.Date >= c.FechaCorte.AddDays(Cumplimiento.DiasVigencia) || cif.EstatusPadron.Length == 0)
            return Task.FromResult<ResultadoRegla?>(null);

        string estatus = cif.EstatusPadron.Trim().ToUpperInvariant();
        string detalle = $"Estatus en el padrón: {estatus} (constancia cargada el {cif.Cargada:dd/MM/yyyy}).";

        return Task.FromResult<ResultadoRegla?>(estatus is "ACTIVO" or "REACTIVADO"
            ? ResultadoRegla.Cero(detalle)
            : new ResultadoRegla { Valor = 1, Mensaje = detalle, Clave = estatus });
    }
}

/// <summary>
/// C04: declaraciones mensuales vencidas (día 17 del mes siguiente) sin acuse cargado. Marca el supuesto de restricción
/// del CSD del art. 17-H Bis, fr. I, cuando faltan 2 o más en un mismo año (3 o más en RESICO de personas físicas).
/// </summary>
public sealed class C04DeclaracionesSinAcuse(ArchivosSatService archivos) : IReglaRiesgo
{
    public string Id => "C04";

    public Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        Task.FromResult(Cumplimiento.SinAcuse(c, Id, archivos.ObtenerDeclaraciones(c.EmpresaId), "MENSUAL", 17, null,
            "la declaración mensual", Cumplimiento.UmbralRestriccionCsd(c.Perfil)));
}

/// <summary>
/// C09: declaraciones anuales vencidas sin acuse cargado. Vencen el 31 de marzo (personas morales) o el 30 de abril
/// (personas físicas) del año siguiente al ejercicio. Se revisan los ejercicios que vencieron dentro de la ventana y antes
/// del corte, desde el primer acuse anual cargado (antes no se sabe si se presentó); sin ningún acuse anual no aplica.
/// Pasado un mes del vencimiento es supuesto de restricción del CSD (CFF art. 17-H Bis, fr. I): clave "17-H Bis AAAA".
/// </summary>
public sealed class C09AnualSinAcuse(ArchivosSatService archivos) : IReglaRiesgo
{
    public string Id => "C09";

    /// <summary>Último día para presentar la declaración anual del ejercicio.</summary>
    public static DateTime Vence(int ejercicio, char tipoPersona) =>
        tipoPersona == 'M' ? new DateTime(ejercicio + 1, 3, 31) : new DateTime(ejercicio + 1, 4, 30);

    public Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        Task.FromResult(Evaluar(c, archivos.ObtenerDeclaraciones(c.EmpresaId)));

    public static ResultadoRegla? Evaluar(ContextoRiesgo c, IEnumerable<DeclaracionSatDto> acuses)
    {
        var anuales = acuses.Where(a => a.Tipo == "ANUAL" && a.Ejercicio > 2000).ToList();
        if (anuales.Count == 0)
            return null;

        int primero = anuales.Min(a => a.Ejercicio);
        var presentados = anuales.Select(a => a.Ejercicio).ToHashSet();
        (DateTime desde, _) = c.RangoDe("C09");

        // Ejercicios cuyo plazo venció dentro de la ventana y antes del corte (el día del vencimiento todavía se puede presentar).
        var vencidos = Enumerable.Range(primero, Math.Max(0, c.FechaCorte.Year - primero))
            .Where(e => Vence(e, c.Perfil.TipoPersona) is var v && v >= desde && v < c.FechaCorte.AddDays(-1))
            .ToList();
        if (vencidos.Count == 0)
            return null;

        var faltan = vencidos.Where(e => !presentados.Contains(e)).ToList();
        if (faltan.Count == 0)
            return ResultadoRegla.Cero($"Anuales presentadas: {string.Join(", ", vencidos)}.");

        // Más de un mes después del vencimiento: restricción del CSD.
        var csd = faltan.Where(e => c.FechaCorte.AddDays(-1) > Vence(e, c.Perfil.TipoPersona).AddMonths(1)).ToList();

        return new ResultadoRegla
        {
            Valor = faltan.Count,
            Mensaje = $"{faltan.Count} {(faltan.Count == 1 ? "declaración anual vencida" : "declaraciones anuales vencidas")} sin acuse: " +
                      string.Join(", ", faltan.Select(e => $"{e} (vencía {Vence(e, c.Perfil.TipoPersona):dd/MM/yyyy})")) +
                      $". Se revisa desde el ejercicio {primero}, el primer acuse anual cargado." +
                      (csd.Count > 0
                          ? $" Supuesto de restricción del CSD (CFF art. 17-H Bis, fr. I: anual omitida un mes después del vencimiento): {string.Join(", ", csd)}."
                          : ""),
            Clave = csd.Count > 0 ? $"{Cumplimiento.ClaveRestriccionCsd} {csd[^1]}" : faltan[^1].ToString()
        };
    }
}

/// <summary>C05: DIOT vencida (último día del mes siguiente) sin acuse, en meses con CFDI recibidos con IVA trasladado.</summary>
public sealed class C05DiotSinAcuse(ArchivosSatService archivos) : IReglaRiesgo
{
    public string Id => "C05";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        (DateTime desde, DateTime hasta) = c.RangoDe(Id);
        var conIva = new HashSet<DateTime>();

        await using (NpgsqlCommand cmd = c.Comando(@"
            SELECT DISTINCT date_trunc('month', fecha_emision)::date
            FROM cfdi
            WHERE empresa_id = @empresa_id AND clasificacion = 'RECIBIDO' AND tipo_cfdi IN ('I', 'E')
              AND COALESCE(estado_sat, '') <> 'Cancelado'
              AND COALESCE(total_impuestos_trasladados, 0) > 0
              AND fecha_emision >= @desde AND fecha_emision < @hasta;"))
        {
            cmd.Parameters.AddWithValue("@desde", desde);
            cmd.Parameters.AddWithValue("@hasta", hasta);
            await using NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                conIva.Add(r.GetDateTime(0));
        }

        return Cumplimiento.SinAcuse(c, Id, archivos.ObtenerDeclaraciones(c.EmpresaId), "DIOT", 0, conIva.Contains, "la DIOT");
    }
}

/// <summary>
/// C06: ISR retenido en nómina y no enterado, peor mes vencido (día 17 del mes siguiente). Del visor de nómina del SAT
/// (sueldos + asimilados; un mes sin entero viene en blanco = nada enterado). Sin visor de ese año: ISR retenido de los
/// recibos de la bóveda contra el ISR enterado capturado; meses sin captura → aviso sin puntos.
/// </summary>
public sealed class C06IsrNominaNoEnterado : IReglaRiesgo
{
    public string Id => "C06";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        var visores = new Dictionary<int, VisorNominaSat?>();
        var capturas = new Dictionary<int, decimal?[]>();
        var bovedas = new Dictionary<int, decimal[]>();

        var meses = new List<(DateTime Mes, decimal Retenido, decimal? Enterado, decimal X, string Fuente)>();

        foreach (DateTime m in Cumplimiento.MesesVencidos(c, Id, 17))
        {
            if (!visores.TryGetValue(m.Year, out VisorNominaSat? visor))
                visores[m.Year] = visor = VisorNominaSat.Cargar(c.EmpresaId, m.Year);

            decimal retenido;
            decimal? enterado;
            string fuente;

            if (visor is not null)
            {
                // El visor solo sabe de lo enterado hasta que se consultó.
                if (visor.Consultado.Date <= m.AddMonths(1).AddDays(16))
                    continue;

                var delMes = visor.Sueldos.Concat(visor.Asimilados).Where(x => x.Mes == m.Month).ToList();
                retenido = delMes.Sum(x => x.IsrRetenido);
                enterado = delMes.Any(x => x.IsrEnterado is not null) ? delMes.Sum(x => x.IsrEnterado ?? 0) : 0;
                fuente = "visor del SAT";
            }
            else
            {
                if (!bovedas.TryGetValue(m.Year, out decimal[]? porMes))
                    bovedas[m.Year] = porMes = await RetenidoBovedaAsync(c, m.Year, ct);
                if (!capturas.TryGetValue(m.Year, out decimal?[]? capturado))
                    capturas[m.Year] = capturado = await EnteradoCapturadoAsync(c, m.Year, ct);

                retenido = porMes[m.Month - 1];
                enterado = capturado[m.Month - 1];
                fuente = "recibos de la bóveda";
            }

            if (retenido <= 0)
                continue;

            decimal x = enterado is decimal e ? Math.Max(0, retenido - e) / retenido : 0;
            meses.Add((m, retenido, enterado, x, fuente));
        }

        if (meses.Count == 0)
            return null;

        var sinCaptura = meses.Where(m => m.Enterado is null).ToList();
        string textoSinCaptura = sinCaptura.Count == 0 ? "" :
            $" Sin captura del ISR enterado: {string.Join(", ", sinCaptura.Select(m => Cumplimiento.NombreMes(m.Mes.Year, m.Mes.Month)))}.";

        var peor = meses.OrderByDescending(m => m.X).ThenByDescending(m => m.Mes).First();
        if (peor.X <= 0)
            return sinCaptura.Count > 0
                ? ResultadoRegla.ConAviso($"ISR retenido en nómina de {sinCaptura.Count} {(sinCaptura.Count == 1 ? "mes" : "meses")} sin el ISR enterado capturado; " +
                                          $"captúralo en el Visor de nóminas o consulta el visor del SAT.{textoSinCaptura}")
                : ResultadoRegla.Cero();

        decimal diferencia = meses.Where(m => m.Enterado is not null).Sum(m => Math.Max(0, m.Retenido - m.Enterado!.Value));
        var conDiferencia = meses.Where(m => m.X > 0).ToList();

        return new ResultadoRegla
        {
            Valor = peor.X,
            Monto = diferencia,
            Clave = Cumplimiento.NombreMes(peor.Mes.Year, peor.Mes.Month),
            Mensaje = $"Peor mes {Cumplimiento.NombreMes(peor.Mes.Year, peor.Mes.Month)} ({peor.Fuente}): retenido {Cumplimiento.M(peor.Retenido)}, " +
                      $"enterado {Cumplimiento.M(peor.Enterado ?? 0)}. " +
                      $"{conDiferencia.Count} {(conDiferencia.Count == 1 ? "mes" : "meses")} con diferencia: " +
                      string.Join(", ", conDiferencia.Select(m => Cumplimiento.NombreMes(m.Mes.Year, m.Mes.Month))) + "." + textoSinCaptura
        };
    }

    private static async Task<decimal[]> RetenidoBovedaAsync(ContextoRiesgo c, int anio, CancellationToken ct)
    {
        var meses = new decimal[12];
        await using NpgsqlCommand cmd = c.Comando(@"
            SELECT EXTRACT(MONTH FROM r.fecha_pago)::int, SUM(r.isr_retenido)
            FROM nomina_recibos r
            JOIN cfdi x ON x.cfdi_id = r.cfdi_id
            WHERE x.empresa_id = @empresa_id AND x.clasificacion IN ('EMITIDO', 'PROPIO')
              AND COALESCE(x.estado_sat, '') <> 'Cancelado'
              AND r.fecha_pago >= make_date(@anio, 1, 1) AND r.fecha_pago < make_date(@anio + 1, 1, 1)
            GROUP BY 1;");
        cmd.Parameters.AddWithValue("@anio", anio);
        await using NpgsqlDataReader r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            meses[r.GetInt32(0) - 1] = r.GetDecimal(1);
        return meses;
    }

    // Mismo formato que VisorNominaService.IsrEnterado: "1=123.45;2=…" en configuracion_app.
    private static async Task<decimal?[]> EnteradoCapturadoAsync(ContextoRiesgo c, int anio, CancellationToken ct)
    {
        var meses = new decimal?[12];
        await using NpgsqlCommand cmd = c.Comando("SELECT valor FROM configuracion_app WHERE clave = @clave;");
        cmd.Parameters.AddWithValue("@clave", $"isr_enterado:{c.EmpresaId}:{anio}");
        string valor = await cmd.ExecuteScalarAsync(ct) as string ?? "";

        foreach (string parte in valor.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] mv = parte.Split('=');
            if (mv.Length == 2 && int.TryParse(mv[0], out int m) && m is >= 1 and <= 12 &&
                decimal.TryParse(mv[1], NumberStyles.Number, CultureInfo.InvariantCulture, out decimal v))
                meses[m - 1] = v;
        }

        return meses;
    }
}

/// <summary>Periodos de ISN de la ventana, calculados una vez para C07 y C08.</summary>
internal static class IsnRiesgo
{
    public static List<IsnPeriodoDto> Periodos(ContextoRiesgo c, string reglaId)
    {
        string clave = "isn:" + reglaId;
        if (c.Cache.TryGetValue(clave, out object? guardado))
            return (List<IsnPeriodoDto>)guardado;

        (DateTime desde, DateTime hasta) = c.RangoDe(reglaId);
        List<IsnPeriodoDto> periodos = IsnService.Calcular(c.Conexion, c.EmpresaId, desde, hasta);
        c.Cache[clave] = periodos;
        return periodos;
    }
}

/// <summary>C07: ISN pagado menor al calculado, peor estado y periodo vencido. Periodos sin captura → aviso sin puntos.</summary>
public sealed class C07IsnPagadoMenor : IReglaRiesgo
{
    public string Id => "C07";

    public Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        var vencidos = IsnRiesgo.Periodos(c, Id)
            .Where(p => p.Calculado is > 0 && p.Vence < c.FechaCorte)
            .Select(p => (P: p, X: p.Pagado is decimal pagado ? Math.Max(0, p.Calculado!.Value - pagado) / p.Calculado!.Value : 0m))
            .ToList();

        if (vencidos.Count == 0)
            return Task.FromResult<ResultadoRegla?>(null);

        int sinCaptura = vencidos.Count(v => v.P.Pagado is null);
        var peor = vencidos.OrderByDescending(v => v.X).ThenByDescending(v => v.P.Anio * 12 + v.P.Mes).First();
        if (peor.X <= 0)
            return Task.FromResult<ResultadoRegla?>(sinCaptura > 0
                ? ResultadoRegla.ConAviso($"{sinCaptura} de {vencidos.Count} periodos vencidos sin captura del ISN pagado " +
                                          $"(ISN calculado {Cumplimiento.M(vencidos.Where(v => v.P.Pagado is null).Sum(v => v.P.Calculado!.Value))}); " +
                                          "captúralo en Visor de nóminas → ISN por estado.")
                : ResultadoRegla.Cero());

        IsnPeriodoDto p = peor.P;
        var avisos = new List<string>();
        if (!p.TasaVerificada) avisos.Add("tasa sin verificar");
        if (p.NotaTasa is { } nota) avisos.Add(nota);
        if (p.RecibosSinClave > 0) avisos.Add($"{p.RecibosSinClave} recibos sin ClaveEntFed se asignaron por el código postal");

        return Task.FromResult<ResultadoRegla?>(new ResultadoRegla
        {
            Valor = peor.X,
            Clave = p.ClaveEstado,
            Monto = vencidos.Sum(v => v.P.Pagado is decimal pg ? Math.Max(0, v.P.Calculado!.Value - pg) : 0),
            Mensaje = $"Peor periodo {p.ClaveEstado} {p.Periodo}: base {Cumplimiento.M(p.Base)}, ISN calculado {Cumplimiento.M(p.Calculado)} " +
                      $"(tasa {Cumplimiento.Pct(p.Tasa)}), pagado {Cumplimiento.M(p.Pagado ?? 0)}. " +
                      (sinCaptura > 0 ? $"{sinCaptura} de {vencidos.Count} periodos vencidos sin captura. " : "") +
                      (avisos.Count > 0 ? "(" + string.Join("; ", avisos) + ")" : "")
        });
    }
}

/// <summary>C08: ISN pagado después del vencimiento: pagos con fecha posterior al día de vencimiento / pagos capturados con fecha.</summary>
public sealed class C08IsnExtemporaneo : IReglaRiesgo
{
    public string Id => "C08";

    public Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        var conFecha = IsnRiesgo.Periodos(c, Id).Where(p => p.FechaPago is not null && p.Vence is not null).ToList();
        if (conFecha.Count == 0)
            return Task.FromResult<ResultadoRegla?>(null);

        var tarde = conFecha.Where(p => p.FechaPago!.Value.Date > p.Vence!.Value.Date).ToList();

        return Task.FromResult<ResultadoRegla?>(tarde.Count == 0
            ? ResultadoRegla.Cero()
            : new ResultadoRegla
            {
                Valor = (decimal)tarde.Count / conFecha.Count,
                Monto = tarde.Sum(p => p.Pagado ?? 0),
                Clave = tarde[^1].ClaveEstado,
                Mensaje = $"{tarde.Count} de {conFecha.Count} pagos de ISN después del vencimiento: " +
                          string.Join(", ", tarde.Select(p => $"{p.ClaveEstado} {p.Periodo} (vencía {p.Vence:dd/MM/yyyy}, pagado {p.FechaPago:dd/MM/yyyy})")) + "."
            });
    }
}
