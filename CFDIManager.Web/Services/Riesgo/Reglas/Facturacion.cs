using System.Globalization;
using CFDIParser.Models;
using Npgsql;

namespace CFDIManager.Web.Services.Riesgo.Reglas;

// Módulo 3, comportamiento de facturación (Plan_Riesgo_Fiscal_Fase1.md, sección 4, F01 a F12).
// Cada regla tiene una consulta de numerador, que devuelve los CFDI que la disparan (uuid, cfdi_id, monto, detalle),
// y una de denominador (un número). x = conteo / denominador o Σ monto / denominador.
// Parámetros comunes: @empresa_id, @desde y @hasta (ventana de la regla) y @corte (fin exclusivo de lo que se sabía
// al evaluar): complementos de pago y cancelaciones posteriores al corte no cuentan.

/// <summary>Cómo se mide una regla de facturación.</summary>
internal sealed record MedidaFacturacion(
    string Numerador,
    string? Denominador,
    bool PorMonto,
    string Que,
    string DeQue,
    Action<NpgsqlCommand, ContextoRiesgo>? Parametros = null);

internal static class Facturacion
{
    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");

    public const string Emitidos = "v.empresa_id = @empresa_id AND v.clasificacion IN ('EMITIDO', 'PROPIO')";
    public const string Recibidos = "v.empresa_id = @empresa_id AND v.clasificacion = 'RECIBIDO'";
    public const string Ventana = "v.fecha_emision >= @desde AND v.fecha_emision < @hasta";

    /// <summary>Cancelado a la fecha de corte (sin fecha de cancelación conocida se toma como cancelado).</summary>
    public const string CanceladoAlCorte = "(v.cancelado AND (v.fecha_cancelacion IS NULL OR v.fecha_cancelacion < @corte))";
    public const string VigenteAlCorte = "NOT " + CanceladoAlCorte;

    /// <summary>
    /// Documentos pagados por complementos de pago vigentes emitidos antes del corte. lado: 'EMITIDO' (los que la
    /// empresa emite a sus clientes) o 'RECIBIDO' (los que le emiten sus proveedores).
    /// </summary>
    public static string Pagos(string lado) => $@"
        SELECT UPPER(d.uuid_documento) AS uuid, d.imp_saldo_insoluto, d.fecha_pago, p.uuid AS uuid_pago, p.fecha_emision AS fecha_rep
        FROM cfdi_pagos_doctos d
        JOIN v_riesgo_cfdi p ON p.cfdi_id = d.cfdi_id
        WHERE p.empresa_id = @empresa_id AND p.tipo_cfdi = 'P'
          AND p.clasificacion {(lado == "EMITIDO" ? "IN ('EMITIDO', 'PROPIO')" : "= 'RECIBIDO'")}
          AND NOT (p.cancelado AND (p.fecha_cancelacion IS NULL OR p.fecha_cancelacion < @corte))
          AND p.fecha_emision < @corte";

    /// <summary>
    /// La bóveda tiene CFDI del lado indicado en cada mes desde el del CFDI v hasta el del corte. Las reglas que buscan
    /// algo que debió llegar después (complemento de pago) solo cuentan los CFDI cubiertos: si falta un mes en la
    /// bóveda, el complemento puede estar ahí.
    /// </summary>
    public static string Cubierto(string lado) => $@"NOT EXISTS (
        SELECT 1 FROM GENERATE_SERIES(DATE_TRUNC('month', v.fecha_emision), DATE_TRUNC('month', @corte - INTERVAL '1 day'), INTERVAL '1 month') g(mes)
        WHERE NOT EXISTS (SELECT 1 FROM cfdi x
                          WHERE x.empresa_id = @empresa_id
                            AND x.clasificacion {(lado == "EMITIDO" ? "IN ('EMITIDO', 'PROPIO')" : "= 'RECIBIDO'")}
                            AND x.fecha_emision >= g.mes AND x.fecha_emision < g.mes + INTERVAL '1 month'))";

    public static async Task<ResultadoRegla> MedirAsync(ContextoRiesgo c, string reglaId, MedidaFacturacion m, CancellationToken ct)
    {
        (DateTime desde, DateTime hasta) = c.RangoDe(reglaId);

        void Parametros(NpgsqlCommand cmd)
        {
            cmd.Parameters.AddWithValue("@desde", desde);
            cmd.Parameters.AddWithValue("@hasta", hasta);
            cmd.Parameters.AddWithValue("@corte", c.FechaCorte);
            m.Parametros?.Invoke(cmd, c);
        }

        var cfdi = new List<HallazgoCfdiDto>();
        await using (NpgsqlCommand cmd = c.Comando($@"
            SELECT q.uuid, q.cfdi_id, q.monto, q.detalle FROM ({m.Numerador}) q
            WHERE {ContextoRiesgo.SinExcepciones(reglaId, "q.uuid")}
            ORDER BY q.monto DESC NULLS LAST;"))
        {
            Parametros(cmd);
            await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
            while (await dr.ReadAsync(ct))
            {
                cfdi.Add(new HallazgoCfdiDto
                {
                    Uuid = dr.GetString(0),
                    CfdiId = dr.IsDBNull(1) ? null : dr.GetInt64(1),
                    Monto = dr.IsDBNull(2) ? null : Math.Round(dr.GetDecimal(2), 2),
                    Detalle = dr.IsDBNull(3) ? null : dr.GetString(3)
                });
            }
        }

        if (cfdi.Count == 0)
        {
            return ResultadoRegla.Cero();
        }

        decimal suma = cfdi.Sum(x => x.Monto ?? 0m);
        string periodo = string.Format(Mx, "del {0:dd/MM/yyyy} al {1:dd/MM/yyyy}", desde, hasta.AddDays(-1));

        // Sin denominador la regla cuenta casos (escalón): x = número de CFDI.
        if (m.Denominador is null)
        {
            return new ResultadoRegla
            {
                Valor = cfdi.Count,
                Monto = suma,
                Cfdi = cfdi,
                Mensaje = string.Format(Mx, "{0:N0} {1} {2} ({3:C}).", cfdi.Count, m.Que, periodo, suma)
            };
        }

        decimal denominador;
        await using (NpgsqlCommand cmd = c.Comando(m.Denominador))
        {
            Parametros(cmd);
            denominador = Convert.ToDecimal(await cmd.ExecuteScalarAsync(ct) ?? 0m);
        }

        decimal numerador = m.PorMonto ? suma : cfdi.Count;
        decimal x = denominador > 0 ? Math.Min(1m, numerador / denominador) : 1m;
        string mensaje = m.PorMonto
            ? string.Format(Mx, "{0:N0} {1} por {2:C}: {3:P2} de {4:C} de {5} {6}.", cfdi.Count, m.Que, suma, x, denominador, m.DeQue, periodo)
            : string.Format(Mx, "{0:N0} {1}: {2:P2} de {3:N0} {4} {5} ({6:C}).", cfdi.Count, m.Que, x, denominador, m.DeQue, periodo, suma);

        return new ResultadoRegla { Valor = x, Monto = suma, Cfdi = cfdi, Mensaje = mensaje };
    }

    public static string Fecha(string columna) => $"TO_CHAR({columna}, 'DD/MM/YYYY')";
}

/// <summary>F01: ingresos PUE con forma de pago 99 (por definir): un cobro que no se sabe cómo se recibió.</summary>
public sealed class F01PueForma99 : IReglaRiesgo
{
    public string Id => "F01";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto, 'PUE con forma de pago 99' AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND v.metodo_pago = 'PUE' AND v.forma_pago = '99'",
        Denominador: $@"SELECT COUNT(*) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}",
        PorMonto: false, Que: "ingresos PUE con forma de pago 99", DeQue: "ingresos vigentes"), ct);
}

/// <summary>F02: ingresos PPD con forma de pago distinta de 99 (el Anexo 20 pide 99 en PPD).</summary>
public sealed class F02PpdFormaNo99 : IReglaRiesgo
{
    public string Id => "F02";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto, 'PPD con forma de pago ' || COALESCE(NULLIF(v.forma_pago, ''), '(vacía)') AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND v.metodo_pago = 'PPD' AND COALESCE(v.forma_pago, '') <> '99'",
        Denominador: $@"SELECT COUNT(*) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}",
        PorMonto: false, Que: "ingresos PPD con forma de pago distinta de 99", DeQue: "ingresos vigentes"), ct);
}

/// <summary>F03: ingresos PUE que además tienen complemento de pago (PUE ya se considera pagado).</summary>
public sealed class F03PueConComplemento : IReglaRiesgo
{
    public string Id => "F03";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto,
                             'PUE pagada con el complemento ' || MIN(pg.uuid_pago) || ' del ' || {Facturacion.Fecha("MIN(pg.fecha_rep)")} AS detalle
                      FROM v_riesgo_cfdi v
                      JOIN ({Facturacion.Pagos("EMITIDO")}) pg ON pg.uuid = v.uuid
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND v.metodo_pago = 'PUE'
                      GROUP BY v.uuid, v.cfdi_id, v.total_mxn",
        Denominador: $@"SELECT COUNT(*) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                          AND v.metodo_pago = 'PUE'",
        PorMonto: false, Que: "ingresos PUE con complemento de pago", DeQue: "ingresos PUE vigentes"), ct);
}

/// <summary>
/// F04: ingresos PPD sin ningún complemento de pago a más de 90 días del corte. El denominador son los PPD que ya
/// tienen más de 90 días: los recientes todavía no pueden estar atrasados.
/// </summary>
public sealed class F04PpdSinPago : IReglaRiesgo
{
    public string Id => "F04";
    private static readonly string Antiguos = "v.fecha_emision < @corte - INTERVAL '90 days' AND " + Facturacion.Cubierto("EMITIDO");

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto,
                             'PPD sin complemento de pago a ' || (@corte::date - 1 - v.fecha_emision::date) || ' días' AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND v.metodo_pago = 'PPD' AND {Antiguos}
                        AND NOT EXISTS (SELECT 1 FROM ({Facturacion.Pagos("EMITIDO")}) pg WHERE pg.uuid = v.uuid)",
        Denominador: $@"SELECT COALESCE(SUM(v.total_mxn), 0) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                          AND v.metodo_pago = 'PPD' AND {Antiguos}",
        PorMonto: true, Que: "ingresos PPD sin complemento de pago después de 90 días", DeQue: "ingresos PPD con más de 90 días"), ct);
}

/// <summary>F05: complementos de pago emitidos después del día 5 del mes siguiente al pago (regla 2.7.1.35 RMF).</summary>
public sealed class F05RepExtemporaneo : IReglaRiesgo
{
    public string Id => "F05";

    // Límite: día 5 del mes siguiente al primer pago que ampara el complemento.
    private const string Rep = @"
        SELECT v.uuid, v.cfdi_id, v.fecha_emision, MIN(d.fecha_pago) AS pago, SUM(d.imp_pagado) AS pagado,
               (DATE_TRUNC('month', MIN(d.fecha_pago)) + INTERVAL '1 month' + INTERVAL '4 days')::date AS limite
        FROM v_riesgo_cfdi v
        JOIN cfdi_pagos_doctos d ON d.cfdi_id = v.cfdi_id";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT r.uuid, r.cfdi_id, r.pagado AS monto,
                             'Pago del ' || {Facturacion.Fecha("r.pago")} || ', complemento del ' || {Facturacion.Fecha("r.fecha_emision")}
                             || ' (límite ' || {Facturacion.Fecha("r.limite")} || ')' AS detalle
                      FROM ({Rep}
                            WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'P' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                            GROUP BY v.uuid, v.cfdi_id, v.fecha_emision) r
                      WHERE r.pago IS NOT NULL AND r.fecha_emision::date > r.limite",
        Denominador: $@"SELECT COUNT(*) FROM ({Rep}
                            WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'P' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                            GROUP BY v.uuid, v.cfdi_id, v.fecha_emision) r
                        WHERE r.pago IS NOT NULL",
        PorMonto: false, Que: "complementos de pago emitidos fuera de plazo", DeQue: "complementos de pago vigentes"), ct);
}

/// <summary>
/// F06: cancelaciones fuera del plazo del Art. 29-A CFF: después del mes en que vence la declaración anual del ejercicio
/// en que se emitió el CFDI (marzo personas morales, abril personas físicas). Cuenta por fecha de cancelación.
/// </summary>
public sealed class F06CancelacionExtemporanea : IReglaRiesgo
{
    public string Id => "F06";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT q.uuid, q.cfdi_id, q.total_mxn AS monto,
                             'Emitido el ' || {Facturacion.Fecha("q.fecha_emision")} || ', cancelado el ' || {Facturacion.Fecha("q.fecha_cancelacion")}
                             || ' (límite ' || {Facturacion.Fecha("q.limite - 1")} || ')' AS detalle
                      FROM (SELECT v.*, (MAKE_DATE(EXTRACT(YEAR FROM v.fecha_emision)::int + 1, @mes_anual, 1) + INTERVAL '1 month')::date AS limite
                            FROM v_riesgo_cfdi v
                            WHERE {Facturacion.Emitidos} AND v.tipo_cfdi IN ('I', 'E') AND v.cancelado
                              AND v.fecha_cancelacion >= @desde AND v.fecha_cancelacion < @hasta AND v.fecha_cancelacion < @corte) q
                      WHERE q.fecha_cancelacion::date >= q.limite",
        Denominador: null,
        PorMonto: false, Que: "CFDI cancelados fuera del plazo del Art. 29-A CFF", DeQue: "",
        Parametros: (cmd, ctx) => cmd.Parameters.AddWithValue("@mes_anual", ctx.Perfil.TipoPersona == 'M' ? 3 : 4)), ct);
}

/// <summary>F07: proporción de ingresos cancelados (al corte) entre los emitidos de la ventana.</summary>
public sealed class F07TasaCancelacion : IReglaRiesgo
{
    public string Id => "F07";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto,
                             'Cancelado' || COALESCE(' el ' || {Facturacion.Fecha("v.fecha_cancelacion")}, '') AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.CanceladoAlCorte}",
        Denominador: $@"SELECT COUNT(*) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana}",
        PorMonto: false, Que: "ingresos cancelados", DeQue: "ingresos emitidos"), ct);
}

/// <summary>
/// F08 (informativa): ingresos cancelados sin CFDI vigente que los sustituya (relación 04). Los motivos 02 y 03 no llevan
/// sustituto y no se guarda el motivo, así que no suma puntos (puntos_max = 0 en el catálogo).
/// </summary>
public sealed class F08CanceladoSinSustituto : IReglaRiesgo
{
    public string Id => "F08";

    private const string Sustituto = @"
        EXISTS (SELECT 1 FROM cfdi_relacionados r
                JOIN v_riesgo_cfdi n ON n.cfdi_id = r.cfdi_id
                WHERE UPPER(r.uuid_relacionado) = v.uuid AND r.tipo_relacion = '04'
                  AND n.empresa_id = @empresa_id AND n.fecha_emision < @corte
                  AND NOT (n.cancelado AND (n.fecha_cancelacion IS NULL OR n.fecha_cancelacion < @corte)))";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto, 'Cancelado sin CFDI que lo sustituya' AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.CanceladoAlCorte}
                        AND NOT {Sustituto}",
        Denominador: $@"SELECT COUNT(*) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.CanceladoAlCorte}",
        PorMonto: false, Que: "ingresos cancelados sin sustituto", DeQue: "ingresos cancelados"), ct);
}

/// <summary>F09: notas de crédito emitidas sin CFDI relacionado.</summary>
public sealed class F09NotaSinRelacion : IReglaRiesgo
{
    public string Id => "F09";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto, 'Nota de crédito sin CFDI relacionado' AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'E' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND NOT EXISTS (SELECT 1 FROM cfdi_relacionados r WHERE r.cfdi_id = v.cfdi_id)",
        Denominador: $@"SELECT COALESCE(SUM(v.total_mxn), 0) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'E' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}",
        PorMonto: true, Que: "notas de crédito sin CFDI relacionado", DeQue: "notas de crédito vigentes"), ct);
}

/// <summary>
/// F10: complementos de pago vigentes que pagan un CFDI de la empresa cancelado al corte (para cancelar una factura con
/// complemento primero se cancela el complemento). Un documento que no está en la bóveda no se cuenta: el complemento
/// no trae la fecha de la factura y puede ser anterior a lo descargado.
/// </summary>
public sealed class F10RepDocumentoCancelado : IReglaRiesgo
{
    public string Id => "F10";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, SUM(d.imp_pagado) AS monto,
                             'Paga ' || STRING_AGG(DISTINCT doc.uuid || ' cancelado' || COALESCE(' el ' || {Facturacion.Fecha("doc.fecha_cancelacion")}, ''), ', ') AS detalle
                      FROM v_riesgo_cfdi v
                      JOIN cfdi_pagos_doctos d ON d.cfdi_id = v.cfdi_id
                      JOIN v_riesgo_cfdi doc ON doc.empresa_id = @empresa_id AND doc.uuid = UPPER(d.uuid_documento)
                      WHERE {Facturacion.Emitidos} AND v.tipo_cfdi = 'P' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND doc.cancelado AND (doc.fecha_cancelacion IS NULL OR doc.fecha_cancelacion < @corte)
                      GROUP BY v.uuid, v.cfdi_id",
        Denominador: null,
        PorMonto: false, Que: "complementos de pago vigentes que pagan un CFDI cancelado", DeQue: ""), ct);
}

/// <summary>
/// F13 (informativa): meses de la ventana sin CFDI emitidos o recibidos en la bóveda, en una empresa que sí tiene de ese
/// lado en la ventana. Avisa que la evaluación es parcial (descarga incompleta).
/// </summary>
public sealed class F13MesesSinCfdi : IReglaRiesgo
{
    public string Id => "F13";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        (DateTime desde, DateTime hasta) = c.RangoDe(Id);
        await using NpgsqlCommand cmd = c.Comando(@"
            WITH meses AS (
                SELECT g.mes FROM GENERATE_SERIES(@desde::timestamp, LEAST(@hasta, @corte) - INTERVAL '1 day', INTERVAL '1 month') g(mes)),
            lados AS (
                SELECT lado FROM (VALUES ('EMITIDO'), ('RECIBIDO')) l(lado)
                WHERE EXISTS (SELECT 1 FROM cfdi x WHERE x.empresa_id = @empresa_id
                                AND (CASE WHEN x.clasificacion = 'PROPIO' THEN 'EMITIDO' ELSE x.clasificacion END) = l.lado
                                AND x.fecha_emision >= @desde AND x.fecha_emision < @hasta))
            SELECT l.lado, TO_CHAR(m.mes, 'MM/YYYY')
            FROM lados l CROSS JOIN meses m
            WHERE NOT EXISTS (SELECT 1 FROM cfdi x WHERE x.empresa_id = @empresa_id
                                AND (CASE WHEN x.clasificacion = 'PROPIO' THEN 'EMITIDO' ELSE x.clasificacion END) = l.lado
                                AND x.fecha_emision >= m.mes AND x.fecha_emision < m.mes + INTERVAL '1 month')
            ORDER BY l.lado, m.mes;");
        cmd.Parameters.AddWithValue("@desde", desde);
        cmd.Parameters.AddWithValue("@hasta", hasta);
        cmd.Parameters.AddWithValue("@corte", c.FechaCorte);

        var faltan = new List<(string Lado, string Mes)>();
        await using (NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct))
        {
            while (await dr.ReadAsync(ct))
            {
                faltan.Add((dr.GetString(0), dr.GetString(1)));
            }
        }

        if (faltan.Count == 0)
        {
            return ResultadoRegla.Cero();
        }

        string Lista(string lado) => string.Join(", ", faltan.Where(f => f.Lado == lado).Select(f => f.Mes));
        var partes = new List<string>();
        if (faltan.Any(f => f.Lado == "EMITIDO")) partes.Add("sin emitidos: " + Lista("EMITIDO"));
        if (faltan.Any(f => f.Lado == "RECIBIDO")) partes.Add("sin recibidos: " + Lista("RECIBIDO"));

        return new ResultadoRegla
        {
            Valor = faltan.Select(f => f.Mes).Distinct().Count(),
            Mensaje = "La bóveda no tiene CFDI de algunos meses (" + string.Join("; ", partes) +
                      "). Las reglas que esperan un complemento de pago no cuentan los CFDI de esos meses en adelante; revisa la descarga."
        };
    }
}

/// <summary>
/// F11: gastos PPD con más de 60 días sin complemento de pago del proveedor, o con saldo insoluto: el IVA no se puede
/// acreditar sin el complemento. Monto: el total sin complemento, o el saldo insoluto en MXN si ya hay pagos parciales
/// (lo pagado sí es acreditable); el saldo viene en la moneda del documento y se convierte con total_mxn / total.
/// </summary>
public sealed class F11GastoPpdSinComplemento : IReglaRiesgo
{
    public string Id => "F11";

    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id,
                             CASE WHEN pg.saldo IS NULL THEN v.total_mxn
                                  ELSE LEAST(v.total_mxn, pg.saldo * COALESCE(v.total_mxn / NULLIF(c.total, 0), 1)) END AS monto,
                             CASE WHEN pg.saldo IS NULL THEN 'Sin complemento de pago'
                                  ELSE 'Saldo insoluto ' || TO_CHAR(pg.saldo, 'FM999,999,999,990.00') END
                             || ' a ' || (@corte::date - 1 - v.fecha_emision::date) || ' días' AS detalle
                      FROM v_riesgo_cfdi v
                      JOIN cfdi c ON c.cfdi_id = v.cfdi_id
                      LEFT JOIN (SELECT uuid, MIN(COALESCE(imp_saldo_insoluto, 0)) AS saldo
                                 FROM ({Facturacion.Pagos("RECIBIDO")}) x GROUP BY uuid) pg ON pg.uuid = v.uuid
                      WHERE {Facturacion.Recibidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND v.metodo_pago = 'PPD' AND v.fecha_emision < @corte - INTERVAL '60 days' AND {Facturacion.Cubierto("RECIBIDO")}
                        AND (pg.saldo IS NULL OR pg.saldo > 0.01)",
        Denominador: $@"SELECT COALESCE(SUM(v.total_mxn), 0) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Recibidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}",
        PorMonto: true, Que: "gastos PPD sin complemento de pago o con saldo después de 60 días", DeQue: "gastos vigentes"), ct);
}

/// <summary>F12: gastos PUE con forma de pago 99.</summary>
public sealed class F12GastoPueForma99 : IReglaRiesgo
{
    public string Id => "F12";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) => await Facturacion.MedirAsync(c, Id, new MedidaFacturacion(
        Numerador: $@"SELECT v.uuid, v.cfdi_id, v.total_mxn AS monto, 'PUE con forma de pago 99' AS detalle
                      FROM v_riesgo_cfdi v
                      WHERE {Facturacion.Recibidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}
                        AND v.metodo_pago = 'PUE' AND v.forma_pago = '99'",
        Denominador: $@"SELECT COALESCE(SUM(v.total_mxn), 0) FROM v_riesgo_cfdi v
                        WHERE {Facturacion.Recibidos} AND v.tipo_cfdi = 'I' AND {Facturacion.Ventana} AND {Facturacion.VigenteAlCorte}",
        PorMonto: true, Que: "gastos PUE con forma de pago 99", DeQue: "gastos vigentes"), ct);
}
