using ClosedXML.Excel;
using CFDIManager.Web.Services.Sinube;
using CFDIParser.Models;

namespace CFDIManager.Web.Services.Diot;

/// <summary>
/// Movimiento DIOT de una póliza de SINUBE (DbPolizaDiot): lo que la pantalla Contabilidad → Declaraciones → DIOT →
/// Generación de DIOT muestra por renglón. mesPoliza y mesAplicacion son AAAAMM.
/// </summary>
public sealed class DiotMovimientoSinube
{
    public string TipoPoliza { get; init; } = "";
    public int MesPoliza { get; init; }
    public long NumPoliza { get; init; }
    public string Rfc { get; init; } = "";
    public bool Aplicado { get; init; }
    public int? MesAplicacion { get; init; }
    public string Descripcion { get; set; } = "";

    public decimal Actos16 { get; init; }
    public decimal Actos11 { get; init; }
    public decimal Actos8 { get; init; }
    public decimal Tasa0 { get; init; }
    public decimal Exentos { get; init; }
    public decimal IvaRetenido { get; init; }
    public decimal IvaNoAcreditable16 { get; init; }

    /// <summary>CFDI que la póliza liga a este proveedor (DbPolizaDetComprobantes), con la explicación de la bóveda.</summary>
    public List<DiotComprobantePoliza> Comprobantes { get; } = [];

    public string Poliza => $"{TipoPoliza} {MesPoliza} #{NumPoliza}";

    /// <summary>No aplicado: SINUBE lo propone para el periodo pero falta darle Aplicar.</summary>
    public bool Pendiente => !Aplicado;
}

/// <summary>Pago que una póliza de SINUBE del mes registra para un CFDI (Poliza es "tipo mes #número").</summary>
public sealed record PagoPoliza(string Poliza, string Rfc, string Uuid, decimal Monto);

/// <summary>Pagos de las pólizas de SINUBE del mes; Aviso si no se pudieron leer.</summary>
public sealed record PagosPolizas(List<PagoPoliza> Pagos, string Aviso);

/// <summary>UUID ligado a una póliza de SINUBE y qué pasa con él en la bóveda.</summary>
public sealed record DiotComprobantePoliza(string Uuid, decimal Monto, string Causa, string Detalle, bool EntraAlMes);

/// <summary>Un proveedor en la conciliación: lo que suma SINUBE (pólizas) contra lo que suman los CFDI.</summary>
public sealed class DiotConciliacionRenglon
{
    public const decimal Tolerancia = 1m;

    public string Rfc { get; init; } = "";
    public string Nombre { get; set; } = "";
    public List<DiotMovimientoSinube> Movimientos { get; } = [];
    public List<DiotLinea> Lineas { get; } = [];

    public decimal Sinube16 => Movimientos.Sum(m => m.Actos16);
    public decimal SinubeOtrasTasas => Movimientos.Sum(m => m.Actos11 + m.Actos8);
    public decimal SinubeTasa0 => Movimientos.Sum(m => m.Tasa0);
    public decimal SinubeExentos => Movimientos.Sum(m => m.Exentos);
    public decimal SinubeRetenido => Movimientos.Sum(m => m.IvaRetenido);

    /// <summary>Valor de actos al 16 % neto de devoluciones (notas de crédito), como lo registra la póliza.</summary>
    public decimal Cfdi16 => Lineas.Sum(l => l.Valor16 - l.Devoluciones16);
    public decimal CfdiTasa0 => Lineas.Sum(l => l.Tasa0);
    public decimal CfdiExentos => Lineas.Sum(l => l.Exentos + l.NoObjeto);
    public decimal CfdiRetenido => Lineas.Sum(l => l.IvaRetenido);
    public int Comprobantes => Lineas.Sum(l => l.Comprobantes);

    public decimal Diferencia16 => Sinube16 - Cfdi16;
    public decimal DiferenciaTasa0 => SinubeTasa0 - CfdiTasa0;
    public decimal DiferenciaExentos => SinubeExentos - CfdiExentos;
    public decimal DiferenciaRetenido => SinubeRetenido - CfdiRetenido;

    public int Pendientes => Movimientos.Count(m => m.Pendiente);

    /// <summary>Causas de los comprobantes de sus pólizas que no entran al mes, de la más a la menos frecuente.</summary>
    public IEnumerable<string> Causas => Movimientos.SelectMany(m => m.Comprobantes).Where(c => !c.EntraAlMes)
        .GroupBy(c => c.Causa).OrderByDescending(g => g.Count()).Select(g => g.Key);

    public string Estado =>
        Movimientos.Count == 0 ? "Solo CFDI"
        : Lineas.Count == 0 ? "Solo SINUBE"
        : Math.Abs(Diferencia16) <= Tolerancia && Math.Abs(DiferenciaTasa0) <= Tolerancia &&
          Math.Abs(DiferenciaExentos) <= Tolerancia && Math.Abs(DiferenciaRetenido) <= Tolerancia ? "Cuadra"
        : "Diferencia";

    public bool Cuadra => Estado == "Cuadra";
}

public sealed class DiotConciliacion
{
    public string Rfc { get; init; } = "";
    public int Anio { get; init; }
    public int Mes { get; init; }
    public bool IncluyeAnteriores { get; init; }
    public DiotCalculo Calculo { get; init; } = new();
    public List<DiotConciliacionRenglon> Renglones { get; init; } = [];

    /// <summary>Movimientos de pólizas del periodo que SINUBE ya aplicó a otro mes (no entran a este).</summary>
    public int AplicadosEnOtroMes { get; init; }

    public int PolizasCanceladas { get; init; }
    public string Aviso { get; init; } = "";

    public string NombreExcel => $"Conciliacion_DIOT_{Rfc}_{Anio}{Mes:00}.xlsx";
}

public partial class DiotService
{
    private const string CamposPolizaDiot =
        "tipoPoliza, mesPoliza, numPoliza, rfcProveedor, aplicado, mesAplicacion, actos16, actos11, actos8EstimuloFrontera, " +
        "actosTasaCero, actosTasaExcento, ivaRetenido, ivaNoAcreditable16";

    /// <summary>
    /// Concilia la DIOT del periodo: movimientos de las pólizas de SINUBE (lo que carga su pantalla Generación de DIOT)
    /// contra el cálculo desde los CFDI, por RFC. Entran los movimientos aplicados al mes y los no aplicados con póliza
    /// del mes (y de los 11 meses anteriores si se pide, como la casilla "Incluir movimientos anteriores no aplicados").
    /// </summary>
    public async Task<DiotConciliacion> ConciliarAsync(EmpresaDto empresa, int anio, int mes, bool incluirAnteriores,
        CancellationToken cancelacion = default)
    {
        SinubeConfiguracionDto configuracion = sinube.ObtenerConfiguracion(empresa);
        string emp = configuracion.Empresa.Replace("'", "");
        int periodo = anio * 100 + mes;

        (List<DiotMovimientoSinube> movimientos, int otroMes) =
            await MovimientosSinubeAsync(configuracion, emp, anio, mes, incluirAnteriores, cancelacion);

        (int canceladas, string aviso) = await DescripcionesPolizasAsync(configuracion, emp, movimientos, cancelacion);
        movimientos.RemoveAll(m => m.Descripcion == Cancelada);

        List<ComprobanteLigado> ligados;
        string avisoComprobantes = "";
        try
        {
            ligados = await LigarComprobantesAsync(configuracion, emp, movimientos, cancelacion);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "DIOT: no se pudieron leer los comprobantes de las pólizas (DbPolizaDetComprobantes).");
            ligados = [];
            avisoComprobantes = $"No se pudieron leer los CFDI de las pólizas ({ex.Message}).";
            aviso = $"{aviso} {avisoComprobantes}".Trim();
        }

        PagosPolizas pagos = avisoComprobantes.Length > 0
            ? new([], $"{avisoComprobantes} Las facturas PPD sin complemento no entraron.")
            : new(PagosDelMes(ligados, periodo), "");
        DiotCalculo calculo = await CalcularAsync(empresa, anio, mes, pagos, cancelacion);
        ExplicarComprobantes(empresa.EmpresaId, ligados, calculo);

        Dictionary<string, string> nombres = repo.ObtenerProveedoresDiot(empresa.EmpresaId)
            .ToDictionary(p => p.Rfc, p => p.RazonSocial, StringComparer.OrdinalIgnoreCase);

        var renglones = new Dictionary<string, DiotConciliacionRenglon>(StringComparer.OrdinalIgnoreCase);
        DiotConciliacionRenglon Renglon(string rfc)
        {
            if (!renglones.TryGetValue(rfc, out DiotConciliacionRenglon? r))
                renglones[rfc] = r = new DiotConciliacionRenglon { Rfc = rfc, Nombre = nombres.GetValueOrDefault(rfc, "") };
            return r;
        }

        foreach (DiotMovimientoSinube m in movimientos)
            Renglon(m.Rfc).Movimientos.Add(m);

        foreach (DiotLinea l in calculo.LineasTxt)
        {
            DiotConciliacionRenglon r = Renglon(l.Rfc);
            r.Lineas.Add(l);
            if (r.Nombre.Length == 0)
                r.Nombre = l.Nombre;
        }

        log.LogInformation("DIOT: conciliación {Rfc} {Periodo}: {Movimientos} movimientos de SINUBE, {Lineas} renglones de CFDI.",
            empresa.Rfc, periodo, movimientos.Count, calculo.LineasTxt.Count());

        return new DiotConciliacion
        {
            Rfc = empresa.Rfc,
            Anio = anio,
            Mes = mes,
            IncluyeAnteriores = incluirAnteriores,
            Calculo = calculo,
            Renglones = renglones.Values
                .OrderBy(r => r.Cuadra)
                .ThenByDescending(r => Math.Abs(r.Diferencia16))
                .ThenBy(r => r.Nombre, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            AplicadosEnOtroMes = otroMes,
            PolizasCanceladas = canceladas,
            Aviso = aviso
        };
    }

    private const string Cancelada = "\u0001cancelada";

    /// <summary>
    /// Lee DbPolizaDiot: por mes de póliza (el periodo y, si se pide, los 11 anteriores) y por mes de aplicación (lo que
    /// pólizas de otros meses aplicaron a este). Se consulta mes por mes con "=", que es lo que usa SINUBE.
    /// </summary>
    private async Task<(List<DiotMovimientoSinube>, int)> MovimientosSinubeAsync(SinubeConfiguracionDto configuracion, string emp,
        int anio, int mes, bool incluirAnteriores, CancellationToken cancelacion)
    {
        int periodo = anio * 100 + mes;
        var inicio = new DateTime(anio, mes, 1);
        int[] meses = Enumerable.Range(0, incluirAnteriores ? 12 : 1)
            .Select(i => inicio.AddMonths(-i))
            .Select(f => f.Year * 100 + f.Month)
            .ToArray();

        Task<List<FilaSinube>>[] porPoliza = meses
            .Select(m => datos.ConsultarAsync(configuracion,
                $"SELECT {CamposPolizaDiot} FROM DbPolizaDiot WHERE empresa = '{emp}' AND mesPoliza = {m}", cancelacion))
            .ToArray();
        Task<List<FilaSinube>> porAplicacion = datos.ConsultarAsync(configuracion,
            $"SELECT {CamposPolizaDiot} FROM DbPolizaDiot WHERE empresa = '{emp}' AND mesAplicacion = {periodo}", cancelacion);

        await Task.WhenAll([.. porPoliza, porAplicacion]);

        var movimientos = new List<DiotMovimientoSinube>();
        int otroMes = 0;
        var consultados = meses.ToHashSet();

        foreach (FilaSinube f in porPoliza.SelectMany(t => t.Result))
        {
            DiotMovimientoSinube m = Movimiento(f);
            if (m.Aplicado ? m.MesAplicacion == periodo : true)
                movimientos.Add(m);
            else if (m.MesPoliza == periodo)
                otroMes++;
        }

        // Pólizas de meses no consultados (o posteriores) que se aplicaron a este periodo.
        foreach (FilaSinube f in porAplicacion.Result)
        {
            DiotMovimientoSinube m = Movimiento(f);
            if (!consultados.Contains(m.MesPoliza) && m.Aplicado)
                movimientos.Add(m);
        }

        movimientos.RemoveAll(m => m.Rfc.Length == 0 && m.Actos16 == 0 && m.Tasa0 == 0 && m.Exentos == 0 && m.IvaRetenido == 0);
        return (movimientos, otroMes);
    }

    private static DiotMovimientoSinube Movimiento(FilaSinube f) => new()
    {
        TipoPoliza = (f.Texto("tipoPoliza") ?? "").Trim(),
        MesPoliza = (int)(f.Entero("mesPoliza") ?? 0),
        NumPoliza = f.Entero("numPoliza") ?? 0,
        Rfc = (f.Texto("rfcProveedor") ?? "").Trim().ToUpperInvariant(),
        Aplicado = f.Booleano("aplicado"),
        MesAplicacion = f.Entero("mesAplicacion") is long ma and > 0 ? (int)ma : null,
        Actos16 = f.Decimal("actos16") ?? 0,
        Actos11 = f.Decimal("actos11") ?? 0,
        Actos8 = f.Decimal("actos8EstimuloFrontera") ?? 0,
        Tasa0 = f.Decimal("actosTasaCero") ?? 0,
        Exentos = f.Decimal("actosTasaExcento") ?? 0,
        IvaRetenido = f.Decimal("ivaRetenido") ?? 0,
        IvaNoAcreditable16 = f.Decimal("ivaNoAcreditable16") ?? 0
    };

    /// <summary>
    /// Pone la descripción de cada póliza (DbPoliza) y marca las canceladas. Si DbPoliza no se puede leer, la
    /// conciliación sigue sin descripciones y lo avisa.
    /// </summary>
    private async Task<(int Canceladas, string Aviso)> DescripcionesPolizasAsync(SinubeConfiguracionDto configuracion, string emp,
        List<DiotMovimientoSinube> movimientos, CancellationToken cancelacion)
    {
        if (movimientos.Count == 0)
            return (0, "");

        try
        {
            var polizas = new Dictionary<(string, int, long), (string Descripcion, bool Cancelada)>();
            List<FilaSinube>[] resultados = await Task.WhenAll(movimientos.Select(m => m.MesPoliza).Distinct()
                .Select(mes => datos.ConsultarAsync(configuracion,
                    $"SELECT tipoPoliza, mesPoliza, numPoliza, descripcionPoliza, cancelada FROM DbPoliza WHERE empresa = '{emp}' AND mesPoliza = {mes}",
                    cancelacion)));

            foreach (FilaSinube f in resultados.SelectMany(r => r))
            {
                polizas[((f.Texto("tipoPoliza") ?? "").Trim(), (int)(f.Entero("mesPoliza") ?? 0), f.Entero("numPoliza") ?? 0)] =
                    ((f.Texto("descripcionPoliza") ?? "").Trim(), f.Booleano("cancelada"));
            }

            int canceladas = 0;
            foreach (DiotMovimientoSinube m in movimientos)
            {
                if (polizas.TryGetValue((m.TipoPoliza, m.MesPoliza, m.NumPoliza), out var p))
                {
                    m.Descripcion = p.Cancelada ? Cancelada : p.Descripcion;
                    if (p.Cancelada) canceladas++;
                }
            }

            return (canceladas, "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "DIOT: no se pudieron leer las pólizas (DbPoliza) para la conciliación.");
            return (0, $"No se pudieron leer las descripciones de las pólizas ({ex.Message}).");
        }
    }

    private static readonly System.Globalization.CultureInfo Mx = new("es-MX");

    /// <summary>UUID que una póliza de SINUBE liga a uno de sus movimientos DIOT, con su monto.</summary>
    private sealed record ComprobanteLigado(DiotMovimientoSinube Movimiento, string Uuid, decimal Monto);

    /// <summary>
    /// Pagos de las pólizas de SINUBE que cuentan para la DIOT del mes (movimientos aplicados al mes y no aplicados con
    /// póliza del mes, sin canceladas), con los CFDI que ligan. Si SINUBE no responde, regresa vacío con el aviso.
    /// </summary>
    private async Task<PagosPolizas> PagosPolizasAsync(EmpresaDto empresa, int anio, int mes, CancellationToken cancelacion)
    {
        try
        {
            SinubeConfiguracionDto configuracion = sinube.ObtenerConfiguracion(empresa);
            string emp = configuracion.Empresa.Replace("'", "");
            (List<DiotMovimientoSinube> movimientos, _) = await MovimientosSinubeAsync(configuracion, emp, anio, mes, false, cancelacion);
            await DescripcionesPolizasAsync(configuracion, emp, movimientos, cancelacion);
            movimientos.RemoveAll(m => m.Descripcion == Cancelada);
            List<ComprobanteLigado> ligados = await LigarComprobantesAsync(configuracion, emp, movimientos, cancelacion);
            return new(PagosDelMes(ligados, anio * 100 + mes), "");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "DIOT: no se pudieron leer las pólizas de pago de SINUBE para {Rfc}.", empresa.Rfc);
            return new([], $"No se pudieron leer las pólizas de pago de SINUBE ({ex.Message}): las facturas PPD sin complemento no entraron.");
        }
    }

    private static List<PagoPoliza> PagosDelMes(List<ComprobanteLigado> ligados, int periodo) => ligados
        .Where(l => l.Movimiento.Aplicado ? l.Movimiento.MesAplicacion == periodo : l.Movimiento.MesPoliza == periodo)
        .Select(l => new PagoPoliza(l.Movimiento.Poliza, l.Movimiento.Rfc, l.Uuid, l.Monto))
        .ToList();

    /// <summary>
    /// Liga a cada movimiento los CFDI de su póliza (DbPolizaDetComprobantes, por tipo, mes y número de póliza y RFC del
    /// proveedor). Lanza si SINUBE no deja leer los comprobantes.
    /// </summary>
    private async Task<List<ComprobanteLigado>> LigarComprobantesAsync(SinubeConfiguracionDto configuracion, string emp,
        List<DiotMovimientoSinube> movimientos, CancellationToken cancelacion)
    {
        if (movimientos.Count == 0)
            return [];

        List<FilaSinube>[] resultados = await Task.WhenAll(movimientos.Select(m => m.MesPoliza).Distinct()
            .Select(mes => datos.ConsultarAsync(configuracion,
                $"SELECT tipoPoliza, mesPoliza, numPoliza, uuid, rfc, monto FROM DbPolizaDetComprobantes WHERE empresa = '{emp}' AND mesPoliza = {mes}",
                cancelacion)));
        List<FilaSinube> filas = resultados.SelectMany(r => r).ToList();

        // Por póliza: UUID → (RFC, monto). Una póliza liga el mismo UUID en varios renglones (cargo y abono) con el mismo
        // monto: se toma el mayor, no la suma (sumados salían al doble del total de la factura).
        var porPoliza = new Dictionary<(string, int, long), Dictionary<string, (string Rfc, decimal Monto)>>();
        foreach (FilaSinube f in filas)
        {
            string uuid = (f.Texto("uuid") ?? "").Trim().ToUpperInvariant();
            if (uuid.Length < 32)
                continue;

            var llave = ((f.Texto("tipoPoliza") ?? "").Trim(), (int)(f.Entero("mesPoliza") ?? 0), f.Entero("numPoliza") ?? 0);
            if (!porPoliza.TryGetValue(llave, out var uuids))
                porPoliza[llave] = uuids = new(StringComparer.OrdinalIgnoreCase);

            string rfc = (f.Texto("rfc") ?? "").Trim().ToUpperInvariant();
            decimal monto = f.Decimal("monto") ?? 0;
            uuids[uuid] = uuids.TryGetValue(uuid, out var previo) ? (previo.Rfc.Length > 0 ? previo.Rfc : rfc, Math.Max(previo.Monto, monto)) : (rfc, monto);
        }

        var ligados = new List<ComprobanteLigado>();
        foreach (DiotMovimientoSinube m in movimientos)
        {
            if (!porPoliza.TryGetValue((m.TipoPoliza, m.MesPoliza, m.NumPoliza), out var uuids))
                continue;

            // Del proveedor del movimiento; si la póliza no trae RFC en sus comprobantes, todos los de la póliza.
            var delProveedor = uuids.Where(u => u.Value.Rfc == m.Rfc).ToList();
            if (delProveedor.Count == 0 && uuids.Values.All(v => v.Rfc.Length == 0))
                delProveedor = uuids.ToList();

            ligados.AddRange(delProveedor.Select(u => new ComprobanteLigado(m, u.Key, u.Value.Monto)));
        }

        return ligados;
    }

    /// <summary>Explica cada UUID ligado con la bóveda y el cálculo: si entró al mes y, si no, por qué.</summary>
    private void ExplicarComprobantes(long empresaId, List<ComprobanteLigado> ligados, DiotCalculo calculo)
    {
        Dictionary<string, DiotCfdiUuidDto> boveda = repo.ObtenerRecibidosPorUuid(empresaId, ligados.Select(l => l.Uuid));
        Dictionary<string, DiotMetadatoUuidDto> metadatos = repo.ObtenerMetadatosRecibidosPorUuid(empresaId,
            ligados.Select(l => l.Uuid).Where(u => !boveda.ContainsKey(u)));
        var periodo = new DateTime(calculo.Anio, calculo.Mes, 1);

        foreach ((DiotMovimientoSinube m, string uuid, decimal monto) in ligados)
        {
            (string causa, string detalle, bool entra) = Explicar(uuid, boveda.GetValueOrDefault(uuid), metadatos.GetValueOrDefault(uuid), calculo, periodo);
            m.Comprobantes.Add(new DiotComprobantePoliza(uuid, monto, causa, detalle, entra));
        }

        log.LogInformation("DIOT: {Comprobantes} CFDI ligados a {Movimientos} movimientos de pólizas; {EnBoveda} en la bóveda.",
            ligados.Count, ligados.Select(l => l.Movimiento).Distinct().Count(), boveda.Count);
    }

    /// <summary>Por qué un CFDI de una póliza de SINUBE entra o no a la DIOT del mes según los CFDI.</summary>
    private static (string Causa, string Detalle, bool Entra) Explicar(string uuid, DiotCfdiUuidDto? c, DiotMetadatoUuidDto? meta,
        DiotCalculo calculo, DateTime periodo)
    {
        if (calculo.UsoUuid.TryGetValue(uuid, out string? uso))
            return ("Entra al mes", uso, true);

        if (c is null)
        {
            // Sin XML: los metadatos del SAT dicen si está cancelado (el SAT ya no entrega el XML de un cancelado).
            if (meta is { Cancelado: true })
                return ("Cancelado (sin XML)",
                    $"{meta.NombreEmisor}, emitido el {meta.FechaEmision:dd/MM/yyyy} por {meta.Monto:N2}; cancelado en el SAT" +
                    (meta.FechaCancelacion is DateTime fc ? $" el {fc:dd/MM/yyyy}" : "") +
                    ". No se puede descargar y no debe ir en la DIOT: quítalo de la póliza en SINUBE.", false);
            if (meta is not null)
                return ("XML no está en la bóveda",
                    $"{meta.NombreEmisor}, emitido el {meta.FechaEmision:dd/MM/yyyy} por {meta.Monto:N2}; vigente según los metadatos del SAT: descárgalo o impórtalo.", false);
            return ("XML no está en la bóveda",
                "Tampoco está en los metadatos del SAT descargados: descarga los metadatos del mes en que se emitió para saber si está cancelado, o impórtalo.", false);
        }

        string mes = c.FechaEmision.ToString("MMM yyyy", Mx);
        if (c.Cancelado)
            return ("CFDI cancelado", $"Emitido el {c.FechaEmision:dd/MM/yyyy}; cancelado en el SAT.", false);

        switch (c.Tipo)
        {
            case "I" when c.MetodoPago == "PPD":
            {
                List<DateTime> pagos = calculo.FechasPago.GetValueOrDefault(uuid) ?? [];
                if (pagos.Count == 0)
                    return ("PPD sin complemento de pago", $"Factura PPD del {c.FechaEmision:dd/MM/yyyy}; no hay complemento de pago en la bóveda con fecha de pago en el mes.", false);
                return ("PPD pagada en otro mes",
                    $"Factura PPD del {c.FechaEmision:dd/MM/yyyy}; su complemento trae fecha de pago {string.Join(", ", pagos.Distinct().Select(p => p.ToString("dd/MM/yyyy")))}.", false);
            }
            case "I":
                return c.FechaEmision.Year == periodo.Year && c.FechaEmision.Month == periodo.Month
                    ? ("Factura del mes que no entró", $"Factura {c.MetodoPago} del {c.FechaEmision:dd/MM/yyyy}; revisa las Revisiones del cálculo.", false)
                    : ("PUE de otro mes", $"Factura {(c.MetodoPago.Length > 0 ? c.MetodoPago : "sin método de pago")} de {mes}: cuenta en su mes de emisión.", false);
            case "E":
                return ("Nota de crédito de otro mes", $"Emitida el {c.FechaEmision:dd/MM/yyyy}.", false);
            default:
                return ($"CFDI tipo {c.Tipo}", $"Emitido el {c.FechaEmision:dd/MM/yyyy}.", false);
        }
    }

    /// <summary>Excel de la conciliación: resumen por proveedor y los movimientos de las pólizas de SINUBE.</summary>
    public static byte[] ExcelConciliacion(DiotConciliacion c)
    {
        using var wb = new XLWorkbook();
        wb.Style.Font.FontName = "Segoe UI";

        var ws = wb.Worksheets.Add("Conciliación");
        string[] enc = ["Estado", "RFC", "Proveedor", "SINUBE actos 16%", "CFDI actos 16%", "Dif. 16%", "SINUBE tasa 0%", "CFDI tasa 0%",
            "SINUBE exentos", "CFDI exentos y no objeto", "SINUBE IVA retenido", "CFDI IVA retenido", "SINUBE otras tasas",
            "Movimientos SINUBE", "No aplicados", "CFDI"];
        for (int i = 0; i < enc.Length; i++)
            ws.Cell(1, i + 1).Value = enc[i];

        int fila = 2;
        foreach (DiotConciliacionRenglon r in c.Renglones)
        {
            ws.Cell(fila, 1).Value = r.Estado;
            ws.Cell(fila, 2).Value = r.Rfc;
            ws.Cell(fila, 3).Value = r.Nombre;
            ws.Cell(fila, 4).Value = r.Sinube16;
            ws.Cell(fila, 5).Value = r.Cfdi16;
            ws.Cell(fila, 6).Value = r.Diferencia16;
            ws.Cell(fila, 7).Value = r.SinubeTasa0;
            ws.Cell(fila, 8).Value = r.CfdiTasa0;
            ws.Cell(fila, 9).Value = r.SinubeExentos;
            ws.Cell(fila, 10).Value = r.CfdiExentos;
            ws.Cell(fila, 11).Value = r.SinubeRetenido;
            ws.Cell(fila, 12).Value = r.CfdiRetenido;
            ws.Cell(fila, 13).Value = r.SinubeOtrasTasas;
            ws.Cell(fila, 14).Value = r.Movimientos.Count;
            ws.Cell(fila, 15).Value = r.Pendientes;
            ws.Cell(fila, 16).Value = r.Comprobantes;
            fila++;
        }

        Formato(ws, enc.Length, fila - 1, 4, 13);

        var wm = wb.Worksheets.Add("Pólizas SINUBE");
        string[] encM = ["Aplicado", "Mes de aplicación", "Mes póliza", "RFC", "Proveedor", "Póliza", "Descripción póliza", "Actos 16%",
            "Actos 11%", "Actos 8%", "Tasa 0%", "Exentos", "IVA retenido", "IVA no acreditable 16%"];
        for (int i = 0; i < encM.Length; i++)
            wm.Cell(1, i + 1).Value = encM[i];

        fila = 2;
        foreach (DiotConciliacionRenglon r in c.Renglones)
        {
            foreach (DiotMovimientoSinube m in r.Movimientos.OrderBy(m => m.MesPoliza).ThenBy(m => m.TipoPoliza).ThenBy(m => m.NumPoliza))
            {
                wm.Cell(fila, 1).Value = m.Aplicado ? "Sí" : "No";
                wm.Cell(fila, 2).Value = m.MesAplicacion?.ToString() ?? "";
                wm.Cell(fila, 3).Value = m.MesPoliza;
                wm.Cell(fila, 4).Value = m.Rfc;
                wm.Cell(fila, 5).Value = r.Nombre;
                wm.Cell(fila, 6).Value = m.Poliza;
                wm.Cell(fila, 7).Value = m.Descripcion;
                wm.Cell(fila, 8).Value = m.Actos16;
                wm.Cell(fila, 9).Value = m.Actos11;
                wm.Cell(fila, 10).Value = m.Actos8;
                wm.Cell(fila, 11).Value = m.Tasa0;
                wm.Cell(fila, 12).Value = m.Exentos;
                wm.Cell(fila, 13).Value = m.IvaRetenido;
                wm.Cell(fila, 14).Value = m.IvaNoAcreditable16;
                fila++;
            }
        }

        Formato(wm, encM.Length, fila - 1, 8, 14);

        var wu = wb.Worksheets.Add("CFDI de pólizas");
        string[] encU = ["RFC", "Proveedor", "Póliza", "UUID", "Monto en póliza", "Entra al mes", "Causa", "Detalle"];
        for (int i = 0; i < encU.Length; i++)
            wu.Cell(1, i + 1).Value = encU[i];

        fila = 2;
        foreach (DiotConciliacionRenglon r in c.Renglones)
        {
            foreach (DiotMovimientoSinube m in r.Movimientos)
            {
                foreach (DiotComprobantePoliza u in m.Comprobantes)
                {
                    wu.Cell(fila, 1).Value = r.Rfc;
                    wu.Cell(fila, 2).Value = r.Nombre;
                    wu.Cell(fila, 3).Value = m.Poliza;
                    wu.Cell(fila, 4).Value = u.Uuid;
                    wu.Cell(fila, 5).Value = u.Monto;
                    wu.Cell(fila, 6).Value = u.EntraAlMes ? "Sí" : "No";
                    wu.Cell(fila, 7).Value = u.Causa;
                    wu.Cell(fila, 8).Value = u.Detalle;
                    fila++;
                }
            }
        }

        Formato(wu, encU.Length, fila - 1, 5, 5);

        ws.SetTabActive().Select();
        using var stream = new MemoryStream();
        wb.SaveAs(stream);
        return stream.ToArray();
    }

    private static void Formato(IXLWorksheet ws, int columnas, int ultima, int primeraImporte, int ultimaImporte)
    {
        var encabezado = ws.Range(1, 1, 1, columnas);
        encabezado.Style.Font.SetBold().Font.SetFontColor(XLColor.White).Fill.SetBackgroundColor(XLColor.FromHtml("#005A80"));
        if (ultima >= 2)
        {
            ws.Range(2, primeraImporte, ultima, ultimaImporte).Style.NumberFormat.Format = "#,##0.00;-#,##0.00";
            ws.Range(1, 1, ultima, columnas).SetAutoFilter();
        }

        ws.SheetView.FreezeRows(1);
        ws.Columns(1, columnas).AdjustToContents(1, Math.Min(ultima, 500));
    }
}
