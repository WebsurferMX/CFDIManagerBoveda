using System.Globalization;
using CFDIParser.Models;
using CFDIParser.Services;
using Npgsql;

namespace CFDIManager.Web.Services.Riesgo.Reglas;

// Módulo 2, riesgo de terceros (Plan_Riesgo_Fiscal_Fase1.md, sección 4). Proveedores: x = Σ base de los recibidos I
// vigentes de proveedores en la lista / G, donde G = gasto con CFDI (recibidos I − E vigentes) de la misma ventana.
// La empresa en una lista: x = 1. Las listas 69-B se toman con la misma "lista efectiva" que la página EFOS
// (una situación por RFC), para que los UUID coincidan con lo que el usuario ve ahí.
//
// Cada lista se toma como estaba al corte de la evaluación (@corte = ContextoRiesgo.FechaCorte, exclusivo), con sus
// fechas de publicación: evaluar un mes pasado no usa lo que el SAT publicó después.

/// <summary>
/// Cómo se cruza una contraparte con una lista: JOIN sobre v (v_riesgo_cfdi), columnas de detalle y, si aplica, la
/// condición de "CFDI emitido después de la publicación".
/// </summary>
internal sealed record CruceLista(string Join, string Detalle, string Nombre, string? Cte = null,
    Action<NpgsqlCommand>? Parametros = null, string? Posterior = null);

internal static class Terceros
{
    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");

    // Contraparte normalizada como en la página EFOS.
    public const string RfcEmisor = "UPPER(TRIM(v.rfc_emisor))";
    public const string RfcReceptor = "UPPER(TRIM(v.rfc_receptor))";

    /// <summary>Proporción del gasto a partir de la cual un proveedor sin efectos fiscales se considera material (1%).</summary>
    public const decimal Materialidad = 0.01m;

    // Situación 69-B al corte: la última publicada antes del corte (fechas DOF; las del SAT si no hay).
    private const string SituacionAlCorte = @"
        CASE WHEN l.situacion = 'FAVORABLE' AND l.pub_favorable_dof < @corte THEN 'FAVORABLE'
             WHEN l.situacion = 'DESVIRTUADO' AND l.pub_desvirtuado_dof < @corte THEN 'DESVIRTUADO'
             WHEN COALESCE(l.pub_definitivo_dof, l.pub_definitivo_sat) < @corte THEN 'DEFINITIVO'
             WHEN COALESCE(l.pub_presunto_dof, l.pub_presunto_sat) < @corte THEN 'PRESUNTO'
        END";

    public static CruceLista Efos(string columnaRfc, params string[] situaciones) => new(
        Join: $@"JOIN (SELECT l.*, {SituacionAlCorte} AS sit FROM lista l) l
                    ON l.rfc = {columnaRfc} AND l.sit IN ({string.Join(", ", situaciones.Select(s => $"'{s}'"))})",
        Detalle: @"l.sit || COALESCE(' (DOF ' || TO_CHAR(CASE l.sit
                      WHEN 'DEFINITIVO' THEN COALESCE(l.pub_definitivo_dof, l.pub_definitivo_sat)
                      WHEN 'PRESUNTO' THEN COALESCE(l.pub_presunto_dof, l.pub_presunto_sat)
                      WHEN 'DESVIRTUADO' THEN l.pub_desvirtuado_dof
                      ELSE l.pub_favorable_dof END, 'DD/MM/YYYY') || ')', '')",
        Nombre: "COALESCE(l.razon_social, '')",
        Cte: "WITH " + PostgreSqlRepository.ListaEfectivaEfos,
        // Igual que la columna "posteriores" de la página EFOS.
        Posterior: "l.sit = 'DEFINITIVO' AND v.fecha_emision::date > COALESCE(l.pub_definitivo_dof, l.pub_definitivo_sat)");

    /// <summary>
    /// Supuestos del Art. 69 (o CSD sin efectos, 69-B Bis) publicados antes del corte. vigenciaAnios: solo los publicados
    /// en esos años (créditos fiscales: prescriben en 5 años, Art. 146 CFF). soloPosteriores: solo los CFDI emitidos
    /// después de la fecha del supuesto (CSD sin efectos: los anteriores se timbraron con un certificado válido).
    /// </summary>
    public static CruceLista Lista69(string columnaRfc, string[] supuestos, int? vigenciaAnios = null, bool soloPosteriores = false) => new(
        Join: $@"JOIN LATERAL (
                    SELECT STRING_AGG(s.supuesto || COALESCE(' ' || TO_CHAR(s.fecha_publicacion, 'DD/MM/YYYY'), ''), ', ' ORDER BY s.supuesto) AS sup,
                           MAX(s.razon_social) AS nombre
                    FROM sat_lista69 s
                    WHERE s.rfc = {columnaRfc} AND s.supuesto = ANY(@supuestos)
                      AND (s.fecha_publicacion IS NULL OR s.fecha_publicacion < @corte)
                      {(vigenciaAnios is int a ? $"AND s.fecha_publicacion >= @corte::date - INTERVAL '{a} years'" : "")}
                      {(soloPosteriores ? "AND v.fecha_emision::date > s.fecha_publicacion" : "")}) s69 ON s69.sup IS NOT NULL",
        Detalle: "s69.sup",
        Nombre: "COALESCE(s69.nombre, '')",
        Parametros: cmd => cmd.Parameters.AddWithValue("@supuestos", supuestos),
        Posterior: soloPosteriores ? "TRUE" : null);

    public static CruceLista Lista69(string columnaRfc, params string[] supuestos) => Lista69(columnaRfc, supuestos, null);

    public static CruceLista Lista49Bis(string columnaRfc) => new(
        Join: $"JOIN sat_lista49bis b ON b.rfc = {columnaRfc} AND COALESCE(b.fecha_efectos, b.fecha_oficio, DATE '1900-01-01') < @corte",
        Detalle: "'Art. 49 Bis, oficio ' || b.oficio || COALESCE(' (efectos ' || TO_CHAR(b.fecha_efectos, 'DD/MM/YYYY') || ')', '')",
        Nombre: "b.razon_social",
        Posterior: "v.fecha_emision::date >= COALESCE(b.fecha_efectos, b.fecha_oficio)");

    /// <summary>
    /// CFDI sin efectos fiscales (T01, T10): penalización crítica del catálogo solo si hay CFDI emitidos después de la
    /// publicación o si son material (≥ 1% del gasto); si no, 0 y la regla deja la empresa en amarillo, no en rojo.
    /// </summary>
    public static decimal? PenalizacionSinEfectos(decimal x, int posteriores) =>
        posteriores > 0 || x >= Materialidad ? null : 0m;

    /// <summary>G: gasto con CFDI de la ventana (recibidos I − E vigentes, base en MXN). Se calcula una vez por ventana.</summary>
    public static async Task<decimal> GastoAsync(ContextoRiesgo c, DateTime desde, DateTime hasta, CancellationToken ct) =>
        await TotalAsync(c, "RECIBIDO", desde, hasta, ct);

    /// <summary>Ingreso con CFDI: emitidos I vigentes (denominador de T07).</summary>
    public static async Task<decimal> IngresoAsync(ContextoRiesgo c, DateTime desde, DateTime hasta, CancellationToken ct) =>
        await TotalAsync(c, "EMITIDO", desde, hasta, ct);

    private static async Task<decimal> TotalAsync(ContextoRiesgo c, string lado, DateTime desde, DateTime hasta, CancellationToken ct)
    {
        string clave = $"{lado}:{desde:yyyyMMdd}:{hasta:yyyyMMdd}";
        if (c.Cache.TryGetValue(clave, out object? guardado))
        {
            return (decimal)guardado;
        }

        string sql = lado == "RECIBIDO"
            ? @"SELECT COALESCE(SUM(CASE WHEN v.tipo_cfdi = 'E' THEN -v.base_mxn ELSE v.base_mxn END), 0)
                FROM v_riesgo_cfdi v
                WHERE v.empresa_id = @empresa_id AND v.clasificacion = 'RECIBIDO' AND v.tipo_cfdi IN ('I', 'E')
                  AND NOT v.cancelado AND v.fecha_emision >= @desde AND v.fecha_emision < @hasta;"
            : @"SELECT COALESCE(SUM(v.base_mxn), 0)
                FROM v_riesgo_cfdi v
                WHERE v.empresa_id = @empresa_id AND v.clasificacion IN ('EMITIDO', 'PROPIO') AND v.tipo_cfdi = 'I'
                  AND NOT v.cancelado AND v.fecha_emision >= @desde AND v.fecha_emision < @hasta;";

        await using var cmd = c.Comando(sql);
        cmd.Parameters.AddWithValue("@desde", desde);
        cmd.Parameters.AddWithValue("@hasta", hasta);
        decimal total = (decimal)(await cmd.ExecuteScalarAsync(ct))!;
        c.Cache[clave] = total;
        return total;
    }

    /// <summary>
    /// Proporción del gasto (proveedores) o del ingreso (clientes) con contrapartes en una lista: recibidos o emitidos I
    /// vigentes de la ventana de la regla, sin los UUID justificados.
    /// </summary>
    public static async Task<ResultadoRegla> ProporcionAsync(ContextoRiesgo c, string reglaId, bool proveedores, CruceLista cruce, CancellationToken ct,
        Func<decimal, int, decimal?>? penalizacion = null)
    {
        (DateTime desde, DateTime hasta) = c.RangoDe(reglaId);
        string contraparte = proveedores ? RfcEmisor : RfcReceptor;
        string clasificacion = proveedores ? "v.clasificacion = 'RECIBIDO'" : "v.clasificacion IN ('EMITIDO', 'PROPIO')";

        await using var cmd = c.Comando($@"
            {cruce.Cte}
            SELECT v.uuid, v.cfdi_id, v.base_mxn, {contraparte} AS rfc, {cruce.Nombre} AS nombre, {cruce.Detalle} AS detalle,
                   COALESCE({cruce.Posterior ?? "FALSE"}, FALSE) AS posterior
            FROM v_riesgo_cfdi v
            {cruce.Join}
            WHERE v.empresa_id = @empresa_id AND {clasificacion} AND v.tipo_cfdi = 'I' AND NOT v.cancelado
              AND v.fecha_emision >= @desde AND v.fecha_emision < @hasta
              AND {ContextoRiesgo.SinExcepciones(reglaId, "v.uuid")}
            ORDER BY v.base_mxn DESC;");
        cmd.Parameters.AddWithValue("@desde", desde);
        cmd.Parameters.AddWithValue("@hasta", hasta);
        cmd.Parameters.AddWithValue("@corte", c.FechaCorte);
        cruce.Parametros?.Invoke(cmd);

        var cfdi = new List<HallazgoCfdiDto>();
        var porRfc = new Dictionary<string, (string Nombre, decimal Monto)>();
        int posteriores = 0;
        await using (NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct))
        {
            while (await dr.ReadAsync(ct))
            {
                string rfc = dr.GetString(3);
                string nombre = dr.GetString(4);
                decimal monto = dr.GetDecimal(2);
                cfdi.Add(new HallazgoCfdiDto
                {
                    Uuid = dr.GetString(0),
                    CfdiId = dr.GetInt64(1),
                    Monto = monto,
                    Detalle = $"{rfc} {nombre} · {dr.GetString(5)}{(dr.GetBoolean(6) ? " · posterior a la publicación" : "")}".Trim()
                });
                porRfc[rfc] = (porRfc.TryGetValue(rfc, out var p) ? p.Nombre : nombre, (p.Monto) + monto);
                if (dr.GetBoolean(6)) posteriores++;
            }
        }

        if (cfdi.Count == 0)
        {
            return ResultadoRegla.Cero();
        }

        decimal suma = cfdi.Sum(x => x.Monto ?? 0m);
        decimal denominador = proveedores ? await GastoAsync(c, desde, hasta, ct) : await IngresoAsync(c, desde, hasta, ct);
        decimal x = denominador > 0 ? Math.Min(1m, suma / denominador) : 1m;
        var mayor = porRfc.OrderByDescending(p => p.Value.Monto).First();
        string quien = proveedores ? "proveedor" : "cliente";
        string base_ = proveedores ? "gasto con CFDI" : "ingreso facturado";

        return new ResultadoRegla
        {
            Valor = x,
            Monto = suma,
            Clave = mayor.Key,
            Cfdi = cfdi,
            Penalizacion = penalizacion?.Invoke(x, posteriores),
            Mensaje = string.Format(Mx,
                "{0:N0} CFDI de {1:N0} {2}{3} por {4:C} de base: {5:P2} del {6} del {7:dd/MM/yyyy} al {8:dd/MM/yyyy} ({9:C}). Mayor: {10} {11} ({12:C}).",
                cfdi.Count, porRfc.Count, quien, porRfc.Count == 1 ? "" : "es", suma, x, base_, desde, hasta.AddDays(-1), denominador,
                mayor.Key, mayor.Value.Nombre, mayor.Value.Monto)
                + (posteriores > 0 ? string.Format(Mx, " {0:N0} emitidos después de la publicación.", posteriores) : "")
        };
    }

    /// <summary>La empresa misma en una lista: x = 1 con el detalle, o 0.</summary>
    public static async Task<ResultadoRegla> EmpresaAsync(ContextoRiesgo c, CruceLista cruce, string descripcion, CancellationToken ct,
        Func<string, decimal?>? penalizacion = null)
    {
        // Se reutiliza el cruce con una fila falsa "v" que solo trae el RFC de la empresa.
        await using var cmd = c.Comando($@"
            {cruce.Cte}
            SELECT {cruce.Detalle} AS detalle
            FROM (SELECT @rfc::varchar AS rfc_emisor) v
            {cruce.Join};");
        cmd.Parameters.AddWithValue("@rfc", c.Rfc);
        cmd.Parameters.AddWithValue("@corte", c.FechaCorte);
        cruce.Parametros?.Invoke(cmd);

        string? detalle = null;
        string? situacion = null;
        await using (NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct))
        {
            if (await dr.ReadAsync(ct))
            {
                detalle = dr.GetString(0);
                situacion = detalle.Split(' ')[0];
            }
        }

        return detalle is null
            ? ResultadoRegla.Cero()
            : new ResultadoRegla
            {
                Valor = 1m,
                Clave = c.Rfc,
                Mensaje = $"{descripcion}: {detalle}.",
                Penalizacion = penalizacion?.Invoke(situacion!)
            };
    }
}

// ---- Proveedores ----------------------------------------------------------------------------------------------

/// <summary>
/// T01: proveedores 69-B definitivos al corte, CFDI de los 5 años que el SAT puede revisar (anteriores o posteriores a la
/// publicación: ninguno tiene efectos). Penalización solo si hay posteriores o son material (ver PenalizacionSinEfectos).
/// </summary>
public sealed class T01ProveedorDefinitivo : IReglaRiesgo
{
    public string Id => "T01";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true, Terceros.Efos(Terceros.RfcEmisor, "DEFINITIVO"), ct, Terceros.PenalizacionSinEfectos);
}

/// <summary>T02: proveedores 69-B presuntos.</summary>
public sealed class T02ProveedorPresunto : IReglaRiesgo
{
    public string Id => "T02";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true, Terceros.Efos(Terceros.RfcEmisor, "PRESUNTO"), ct);
}

/// <summary>T03: proveedores no localizados (Art. 69).</summary>
public sealed class T03ProveedorNoLocalizado : IReglaRiesgo
{
    public string Id => "T03";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true, Terceros.Lista69(Terceros.RfcEmisor, Lista69Supuestos.NoLocalizado), ct);
}

/// <summary>
/// T04: proveedores con créditos firmes, exigibles o cancelados, o con sentencia, publicados en los últimos 5 años
/// (un crédito prescribe en 5 años, Art. 146 CFF). Condonados y retorno de inversiones no cuentan.
/// </summary>
public sealed class T04ProveedorCreditos : IReglaRiesgo
{
    public string Id => "T04";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true, Terceros.Lista69(Terceros.RfcEmisor, [
            Lista69Supuestos.Firme, Lista69Supuestos.Exigible, Lista69Supuestos.Cancelado, Lista69Supuestos.Sentencia], vigenciaAnios: 5), ct);
}

/// <summary>T07: clientes en la 69-B (presuntos o definitivos), sobre el ingreso facturado.</summary>
public sealed class T07ClientesEfos : IReglaRiesgo
{
    public string Id => "T07";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, false, Terceros.Efos(Terceros.RfcReceptor, "PRESUNTO", "DEFINITIVO"), ct);
}

/// <summary>T08: proveedores desvirtuados o con sentencia favorable (informativa).</summary>
public sealed class T08ProveedorDesvirtuado : IReglaRiesgo
{
    public string Id => "T08";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true, Terceros.Efos(Terceros.RfcEmisor, "DESVIRTUADO", "FAVORABLE"), ct);
}

/// <summary>T10: proveedores señalados por el Art. 49 Bis (CFDI falsos); mismo criterio que T01.</summary>
public sealed class T10Proveedor49Bis : IReglaRiesgo
{
    public string Id => "T10";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true, Terceros.Lista49Bis(Terceros.RfcEmisor), ct, Terceros.PenalizacionSinEfectos);
}

/// <summary>
/// T12: CFDI de proveedores emitidos después de que su certificado de sello digital quedó sin efectos. Los anteriores se
/// timbraron con un certificado válido y conservan sus efectos.
/// </summary>
public sealed class T12ProveedorCsd : IReglaRiesgo
{
    public string Id => "T12";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.ProporcionAsync(c, Id, true,
            Terceros.Lista69(Terceros.RfcEmisor, [Lista69Supuestos.CsdSinEfectos], soloPosteriores: true), ct);
}

// ---- La empresa misma ------------------------------------------------------------------------------------------

/// <summary>T05: la empresa en la 69-B. Penalización del catálogo si es DEFINITIVO; 60% de ella (30 de 50) si es PRESUNTO.</summary>
public sealed class T05EmpresaEfos : IReglaRiesgo
{
    public string Id => "T05";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct)
    {
        decimal catalogo = c.Regla(Id)?.PenalizacionCritica ?? 0m;
        return await Terceros.EmpresaAsync(c, Terceros.Efos("v.rfc_emisor", "PRESUNTO", "DEFINITIVO"),
            "La empresa está en la lista 69-B", ct,
            situacion => situacion == "PRESUNTO" ? Math.Round(catalogo * 0.6m, 2) : null);
    }
}

/// <summary>T06: la empresa como no localizada.</summary>
public sealed class T06EmpresaNoLocalizada : IReglaRiesgo
{
    public string Id => "T06";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.EmpresaAsync(c, Terceros.Lista69("v.rfc_emisor", Lista69Supuestos.NoLocalizado),
            "La empresa está publicada como no localizada (Art. 69)", ct);
}

/// <summary>T09: la empresa con créditos u otros supuestos del Art. 69 (aviso, sin puntos).</summary>
public sealed class T09EmpresaCreditos : IReglaRiesgo
{
    public string Id => "T09";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.EmpresaAsync(c, Terceros.Lista69("v.rfc_emisor",
                Lista69Supuestos.Firme, Lista69Supuestos.Exigible, Lista69Supuestos.Cancelado,
                Lista69Supuestos.Condonado, Lista69Supuestos.RetornoInversiones, Lista69Supuestos.Sentencia),
            "La empresa está en la lista del Art. 69", ct);
}

/// <summary>T11: la empresa señalada por el Art. 49 Bis.</summary>
public sealed class T11Empresa49Bis : IReglaRiesgo
{
    public string Id => "T11";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.EmpresaAsync(c, Terceros.Lista49Bis("v.rfc_emisor"), "La empresa está señalada por el Art. 49 Bis", ct);
}

/// <summary>T13: la empresa con su CSD sin efectos.</summary>
public sealed class T13EmpresaCsd : IReglaRiesgo
{
    public string Id => "T13";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.EmpresaAsync(c, Terceros.Lista69("v.rfc_emisor", Lista69Supuestos.CsdSinEfectos),
            "El certificado de sello digital de la empresa está sin efectos", ct);
}

/// <summary>T14: la empresa en la 69-B Bis (transmisión indebida de pérdidas fiscales), definitiva.</summary>
public sealed class T14Empresa69BBis : IReglaRiesgo
{
    public string Id => "T14";
    public async Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo c, CancellationToken ct) =>
        await Terceros.EmpresaAsync(c, Terceros.Lista69("v.rfc_emisor", Lista69Supuestos.B69Bis),
            "La empresa está en la lista 69-B Bis", ct);
}
