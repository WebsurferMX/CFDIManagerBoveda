using System.Collections.Concurrent;
using CFDIParser.Models;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>
/// Contabilidad Electrónica SAT 1.3 (Anexo 24) con los datos contables de SINUBE, leídos por getpost.
/// Replica lo que hace el portal de SINUBE (Contabilidad → Contabilidad SAT; generadores en su JavaScript GWT,
/// ver Documentacion\Contabilidad_Electronica_SINUBE.md): catálogo (CT), balanza (BN/BC), pólizas (PL) y
/// auxiliar de cuentas (XC). SINUBE no envía al SAT: el ZIP se sube en el portal de Contabilidad Electrónica.
/// </summary>
public class ContabilidadElectronicaService(SinubeService sinube, SinubeDatosService datos)
{
    /// <summary>Más meses que esto entre el último ejercicio cerrado y el periodo: se pide cerrar el ejercicio en SINUBE.</summary>
    private const int MaximoMesesAcumulados = 40;

    private const int ConsultasEnParalelo = 2;

    // ───────────── Catálogo de cuentas (CT) ─────────────

    public async Task<ArchivoContabilidad> CatalogoAsync(
        EmpresaDto empresa, int anio, int mes, int nivelMaximo, IProgress<string>? progreso = null, CancellationToken cancelacion = default)
    {
        SinubeConfiguracionDto conf = Configuracion(empresa);
        progreso?.Report("Leyendo el catálogo de cuentas de SINUBE…");
        Catalogo catalogo = await CatalogoSinubeAsync(conf, cancelacion);

        List<CuentaContable> cuentas = catalogo.Cuentas.Values
            .Where(c => c.Nivel <= nivelMaximo)
            .OrderBy(c => c.Cuenta, StringComparer.Ordinal)
            .ToList();

        // SINUBE se detiene en la primera: "La cuenta … no tiene asignado el Agrupador SAT".
        List<string> sinAgrupador = cuentas.Where(c => c.Agrupador == "").Select(c => $"{c.NumCta} {c.Descripcion}").ToList();

        if (sinAgrupador.Count > 0)
            throw new ContabilidadException(
                $"{sinAgrupador.Count:N0} cuentas no tienen asignado el Agrupador SAT en SINUBE. Actualiza sus cuentas e intenta de nuevo.",
                sinAgrupador);

        var archivo = new ArchivoContabilidad(TipoArchivoContabilidad.Catalogo, Base(empresa, anio, mes, "CT"),
            XmlContabilidad.Catalogo(Rfc(empresa), anio, mes, cuentas))
        {
            Registros = cuentas.Count
        };

        return Validar(archivo);
    }

    // ───────────── Balanza de comprobación (BN / BC) ─────────────

    public async Task<ArchivoContabilidad> BalanzaAsync(
        EmpresaDto empresa, int anio, int mes, bool complementaria, DateTime? fechaModificacion, int nivelMaximo,
        IProgress<string>? progreso = null, CancellationToken cancelacion = default)
    {
        if (complementaria && fechaModificacion is null)
            throw new ContabilidadException("La balanza complementaria requiere la fecha de modificación.");

        SinubeConfiguracionDto conf = Configuracion(empresa);
        progreso?.Report("Leyendo el catálogo de cuentas de SINUBE…");
        Catalogo catalogo = await CatalogoSinubeAsync(conf, cancelacion);
        Saldos saldos = await SaldosAsync(conf, catalogo, anio, mes, progreso, cancelacion);

        var renglones = new List<RenglonBalanza>();

        foreach (CuentaContable c in catalogo.Cuentas.Values.Where(c => c.Nivel <= nivelMaximo).OrderBy(c => c.Cuenta, StringComparer.Ordinal))
        {
            decimal inicial = saldos.Iniciales.GetValueOrDefault(c.Cuenta);
            (decimal debe, decimal haber) = saldos.DelMes.GetValueOrDefault(c.Cuenta);

            if (inicial == 0 && debe == 0 && haber == 0)
                continue;

            renglones.Add(new RenglonBalanza(c, inicial, debe, haber, c.Final(inicial, debe, haber)));
        }

        List<RenglonBalanza> primerNivel = renglones.Where(r => r.Cuenta.Nivel == 1).ToList();
        decimal totalDebe = primerNivel.Sum(r => r.Debe), totalHaber = primerNivel.Sum(r => r.Haber);

        var archivo = new ArchivoContabilidad(TipoArchivoContabilidad.Balanza,
            Base(empresa, anio, mes, complementaria ? "BC" : "BN"),
            XmlContabilidad.Balanza(Rfc(empresa), anio, mes, complementaria, fechaModificacion, renglones))
        {
            Registros = renglones.Count,
            TotalDebe = totalDebe,
            TotalHaber = totalHaber,
            Balanza = renglones
        };

        archivo.Avisos.AddRange(saldos.Avisos);

        if (Math.Abs(totalDebe - totalHaber) > 0.01m)
            archivo.Avisos.Add($"Las cuentas de primer nivel no cuadran: debe {totalDebe:N2} y haber {totalHaber:N2}.");

        decimal deudor = primerNivel.Where(r => r.Cuenta.Natur == 'D').Sum(r => r.SaldoFin);
        decimal acreedor = primerNivel.Where(r => r.Cuenta.Natur == 'A').Sum(r => r.SaldoFin);

        if (Math.Abs(deudor - acreedor) > 0.01m)
            archivo.Avisos.Add($"Los saldos finales de primer nivel no cuadran: deudores {deudor:N2} y acreedores {acreedor:N2}.");

        return Validar(archivo);
    }

    // ───────────── Pólizas del periodo (PL) ─────────────

    public async Task<ArchivoContabilidad> PolizasAsync(
        EmpresaDto empresa, int anio, int mes, SolicitudContabilidad solicitud,
        IProgress<string>? progreso = null, CancellationToken cancelacion = default)
    {
        solicitud.Validar();
        SinubeConfiguracionDto conf = Configuracion(empresa);
        string emp = Empresa(conf);
        int periodo = anio * 100 + mes;

        progreso?.Report("Leyendo el catálogo de cuentas de SINUBE…");
        Task<Catalogo> catalogoTarea = CatalogoSinubeAsync(conf, cancelacion);

        progreso?.Report($"Leyendo las pólizas de {periodo} en SINUBE…");
        Task<List<FilaSinube>> encabezados = datos.ConsultarAsync(conf,
            $"SELECT tipoPoliza, numPoliza, fecha, descripcionPoliza, cancelada FROM DbPoliza WHERE empresa = '{emp}' AND mesPoliza = {periodo}", cancelacion);
        Task<List<FilaSinube>> renglones = RenglonesAsync(conf, periodo, cancelacion);
        Task<List<FilaSinube>> comprobantes = datos.ConsultarAsync(conf,
            "SELECT tipoPoliza, numPoliza, renglon, tipoFacturaSAT, uuid, rfc, monto, moneda, tipCamb, serieCfdCbb, folioCfdCbb, " +
            $"numFactExtr, taxIDFacExtr FROM DbPolizaDetComprobantes WHERE empresa = '{emp}' AND mesPoliza = {periodo}", cancelacion);
        Task<List<FilaSinube>> bancos = datos.ConsultarAsync(conf,
            $"SELECT * FROM DbPolizaBanco WHERE empresa = '{emp}' AND mesPoliza = {periodo}", cancelacion);

        await Task.WhenAll(catalogoTarea, encabezados, renglones, comprobantes, bancos);
        Catalogo catalogo = catalogoTarea.Result;

        ILookup<string, FilaSinube> compPorRenglon = comprobantes.Result.ToLookup(f => LlaveRenglon(f));
        ILookup<string, FilaSinube> bancoPorRenglon = bancos.Result.ToLookup(f => LlaveRenglon(f));
        ILookup<string, FilaSinube> detPorPoliza = renglones.Result
            .Where(f => !f.Booleano("cancelada"))
            .ToLookup(f => LlavePoliza(f));

        var polizas = new List<PolizaContable>();
        var avisos = new List<string>();

        foreach (FilaSinube p in encabezados.Result
                     .Where(p => !p.Booleano("cancelada"))
                     .OrderBy(p => p.Fecha("fecha")).ThenBy(p => p.Texto("tipoPoliza")).ThenBy(p => p.Entero("numPoliza")))
        {
            string llave = LlavePoliza(p);
            var transacciones = new List<TransaccionContable>();

            foreach (FilaSinube d in detPorPoliza[llave].OrderBy(d => d.Entero("renglon")))
            {
                string cuenta = (d.Texto("cuenta") ?? "").Trim();
                catalogo.Cuentas.TryGetValue(cuenta, out CuentaContable? c);

                if (c is null)
                    avisos.Add($"Póliza {Identificador(p)}: la cuenta {cuenta} no está en el catálogo.");

                string llaveRenglon = llave + "|" + d.Entero("renglon");

                transacciones.Add(new TransaccionContable(
                    catalogo.Estructura.Formatear(cuenta),
                    c?.Descripcion ?? cuenta,
                    d.Texto("descripcion") is { Length: > 0 } concepto ? concepto : p.Texto("descripcionPoliza") ?? "",
                    d.Decimal("cargo") ?? 0,
                    d.Decimal("abono") ?? 0,
                    compPorRenglon[llaveRenglon].ToList(),
                    bancoPorRenglon[llaveRenglon].ToList()));
            }

            if (transacciones.Count == 0)
            {
                avisos.Add($"Póliza {Identificador(p)} sin renglones: no se incluye.");
                continue;
            }

            polizas.Add(new PolizaContable(Identificador(p), p.Fecha("fecha") ?? new DateTime(anio, Math.Min(mes, 12), 1),
                p.Texto("descripcionPoliza") ?? "", transacciones));
        }

        var archivo = new ArchivoContabilidad(TipoArchivoContabilidad.Polizas, Base(empresa, anio, mes, "PL"),
            XmlContabilidad.Polizas(Rfc(empresa), anio, mes, solicitud, polizas))
        {
            Registros = polizas.Count,
            Motivo = solicitud.Motivo,
            TotalDebe = polizas.Sum(p => p.Transacciones.Sum(t => t.Debe)),
            TotalHaber = polizas.Sum(p => p.Transacciones.Sum(t => t.Haber)),
            Comprobantes = polizas.Sum(p => p.Transacciones.Sum(t => t.Comprobantes.Count))
        };

        archivo.Avisos.AddRange(avisos);
        return Validar(archivo);
    }

    // ───────────── Auxiliar de cuentas (XC) ─────────────

    public async Task<ArchivoContabilidad> AuxiliarAsync(
        EmpresaDto empresa, int anio, int mes, SolicitudContabilidad solicitud,
        IProgress<string>? progreso = null, CancellationToken cancelacion = default)
    {
        solicitud.Validar();
        SinubeConfiguracionDto conf = Configuracion(empresa);
        string emp = Empresa(conf);
        int periodo = anio * 100 + mes;

        progreso?.Report("Leyendo el catálogo de cuentas de SINUBE…");
        Catalogo catalogo = await CatalogoSinubeAsync(conf, cancelacion);

        Task<Saldos> saldosTarea = SaldosAsync(conf, catalogo, anio, mes, progreso, cancelacion);
        Task<List<FilaSinube>> encabezados = datos.ConsultarAsync(conf,
            $"SELECT tipoPoliza, numPoliza, fecha, descripcionPoliza, cancelada FROM DbPoliza WHERE empresa = '{emp}' AND mesPoliza = {periodo}", cancelacion);
        Task<List<FilaSinube>> renglones = RenglonesAsync(conf, periodo, cancelacion);
        await Task.WhenAll(saldosTarea, encabezados, renglones);

        Saldos saldos = saldosTarea.Result;
        Dictionary<string, FilaSinube> polizas = encabezados.Result
            .Where(p => !p.Booleano("cancelada"))
            .GroupBy(p => LlavePoliza(p))
            .ToDictionary(g => g.Key, g => g.First());

        var cuentas = new List<CuentaAuxiliar>();

        foreach (IGrouping<string, FilaSinube> grupo in renglones.Result
                     .Where(d => !d.Booleano("cancelada") && polizas.ContainsKey(LlavePoliza(d)))
                     .GroupBy(d => (d.Texto("cuenta") ?? "").Trim())
                     .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            catalogo.Cuentas.TryGetValue(grupo.Key, out CuentaContable? c);

            var detalle = grupo
                .Select(d =>
                {
                    FilaSinube p = polizas[LlavePoliza(d)];
                    return new DetalleAuxiliar(
                        p.Fecha("fecha") ?? d.Fecha("fecha") ?? new DateTime(anio, Math.Min(mes, 12), 1),
                        Identificador(p),
                        d.Texto("descripcion") is { Length: > 0 } concepto ? concepto : p.Texto("descripcionPoliza") ?? "",
                        d.Decimal("cargo") ?? 0,
                        d.Decimal("abono") ?? 0,
                        d.Entero("renglon") ?? 0);
                })
                .OrderBy(x => x.Fecha).ThenBy(x => x.Poliza, StringComparer.Ordinal).ThenBy(x => x.Renglon)
                .ToList();

            decimal inicial = saldos.Iniciales.GetValueOrDefault(grupo.Key);
            decimal debe = detalle.Sum(x => x.Debe), haber = detalle.Sum(x => x.Haber);
            decimal final = c?.Final(inicial, debe, haber) ?? inicial + debe - haber;

            cuentas.Add(new CuentaAuxiliar(catalogo.Estructura.Formatear(grupo.Key), c?.Descripcion ?? grupo.Key, inicial, final, detalle));
        }

        var archivo = new ArchivoContabilidad(TipoArchivoContabilidad.Auxiliar, Base(empresa, anio, mes, "XC"),
            XmlContabilidad.Auxiliar(Rfc(empresa), anio, mes, solicitud, cuentas))
        {
            Registros = cuentas.Count,
            Motivo = solicitud.Motivo,
            TotalDebe = cuentas.Sum(c => c.Detalle.Sum(d => d.Debe)),
            TotalHaber = cuentas.Sum(c => c.Detalle.Sum(d => d.Haber))
        };

        archivo.Avisos.AddRange(saldos.Avisos);
        return Validar(archivo);
    }

    // ───────────── Lectura de SINUBE ─────────────

    private SinubeConfiguracionDto Configuracion(EmpresaDto empresa)
    {
        SinubeConfiguracionDto conf = sinube.ObtenerConfiguracion(empresa);

        if (SinubeService.FaltanDatos(conf, requierePassword: true) is string falta)
            throw new ContabilidadException(falta);

        return conf;
    }

    private static string Empresa(SinubeConfiguracionDto conf) => conf.Empresa.Replace("'", "");

    /// <summary>RFC del XML: el de la empresa (SINUBE toma lo que va antes de "-" en su clave de empresa).</summary>
    private static string Rfc(EmpresaDto empresa) => empresa.Rfc.Trim().ToUpperInvariant();

    /// <summary>Nombre que pide el SAT: RFC + año + mes + tipo (CT, BN, BC, PL, XC).</summary>
    private static string Base(EmpresaDto empresa, int anio, int mes, string tipo) => $"{Rfc(empresa)}{anio}{mes:00}{tipo}";

    private static string LlavePoliza(FilaSinube f) => $"{f.Texto("tipoPoliza")?.Trim()}|{f.Entero("numPoliza")}";

    private static string LlaveRenglon(FilaSinube f) => $"{LlavePoliza(f)}|{f.Entero("renglon")}";

    /// <summary>NumUnIdenPol: tipo y número de póliza, como "D-15" (en el portal la "|" se cambia por "-").</summary>
    private static string Identificador(FilaSinube p) => $"{p.Texto("tipoPoliza")?.Trim()}-{p.Entero("numPoliza")}";

    private Task<List<FilaSinube>> RenglonesAsync(SinubeConfiguracionDto conf, int periodo, CancellationToken cancelacion) =>
        datos.ConsultarAsync(conf,
            "SELECT tipoPoliza, numPoliza, renglon, cuenta, descripcion, cargo, abono, fecha, cancelada " +
            $"FROM DbPolizaDet WHERE empresa = '{Empresa(conf)}' AND mesPoliza = {periodo}", cancelacion);

    /// <summary>
    /// Cuentas (DbCuentas), estructura de la cuenta (DbParametro CtaNivel1..7 y CtaSeparador, "Opciones" del portal)
    /// y naturaleza por tipo y subtipo (DbTiposCuenta.naturaleza: verdadero = acreedora).
    /// </summary>
    private async Task<Catalogo> CatalogoSinubeAsync(SinubeConfiguracionDto conf, CancellationToken cancelacion)
    {
        string emp = Empresa(conf);

        Task<List<FilaSinube>> cuentas = datos.ConsultarAsync(conf,
            $"SELECT cuenta, descripcion, nivel, tipoCuenta, subTipoCuenta, agrupadorSAT, aceptaMov FROM DbCuentas WHERE empresa = '{emp}'", cancelacion);
        Task<List<FilaSinube>> tipos = datos.ConsultarAsync(conf,
            $"SELECT tipoCuenta, subTipoCuenta, naturaleza FROM DbTiposCuenta WHERE empresa = '{emp}'", cancelacion);
        Task<List<FilaSinube>> parametros = datos.ConsultarAsync(conf,
            $"SELECT parametro, valor FROM DbParametro WHERE empresa = '{emp}'", cancelacion);

        await Task.WhenAll(cuentas, tipos, parametros);

        Dictionary<string, string> p = parametros.Result
            .Where(f => f.Texto("parametro") is not null)
            .GroupBy(f => f.Texto("parametro")!)
            .ToDictionary(g => g.Key, g => g.First().Texto("valor") ?? "");

        var longitudes = new List<int>();

        for (int n = 1; n <= 7; n++)
        {
            if (int.TryParse(p.GetValueOrDefault($"CtaNivel{n}"), out int digitos) && digitos > 0)
                longitudes.Add(digitos);
            else
                break;
        }

        if (longitudes.Count == 0)
            throw new ContabilidadException("SINUBE no tiene la estructura de las cuentas (CtaNivel1… en Opciones).");

        var estructura = new EstructuraCuentas(longitudes, p.GetValueOrDefault("CtaSeparador") ?? "");

        HashSet<string> acreedoras = tipos.Result
            .Where(t => t.Booleano("naturaleza"))
            .Select(t => $"{t.Entero("tipoCuenta")}-{t.Texto("subTipoCuenta")}")
            .ToHashSet();

        var catalogo = new Dictionary<string, CuentaContable>(StringComparer.Ordinal);

        foreach (FilaSinube f in cuentas.Result)
        {
            string cuenta = estructura.SinSeparador(f.Texto("cuenta") ?? "");

            if (cuenta == "")
                continue;

            catalogo[cuenta] = new CuentaContable(
                cuenta,
                estructura.Formatear(cuenta),
                estructura.Padre(cuenta) is { Length: > 0 } padre ? estructura.Formatear(padre) : "",
                (f.Texto("descripcion") ?? "").Trim(),
                (int)(f.Entero("nivel") ?? estructura.Nivel(cuenta)),
                (f.Texto("agrupadorSAT") ?? "").Trim(),
                acreedoras.Contains($"{f.Entero("tipoCuenta")}-{f.Texto("subTipoCuenta")}") ? 'A' : 'D',
                f.Booleano("aceptaMov"));
        }

        if (catalogo.Count == 0)
            throw new ContabilidadException("SINUBE no regresó cuentas contables para esta empresa.");

        return new Catalogo(catalogo, estructura);
    }

    /// <summary>
    /// Saldos al inicio del mes y movimientos del mes por cuenta (todos los niveles: cada renglón trae en
    /// DbPolizaDet.cuentas la cuenta y sus cuentas padre). El punto de partida es DbSaldoCtbCuentaS del último ejercicio
    /// cerrado (saldo final del ejercicio, con signo según la naturaleza; comprobado: saldo 2024 + movimientos 2025 = saldo
    /// 2025); se suman los meses (incluido el 13, cierre) que haya entre ese ejercicio y el mes pedido.
    /// </summary>
    private async Task<Saldos> SaldosAsync(
        SinubeConfiguracionDto conf, Catalogo catalogo, int anio, int mes, IProgress<string>? progreso, CancellationToken cancelacion)
    {
        string emp = Empresa(conf);
        var avisos = new List<string>();

        List<FilaSinube> ejercicios = await datos.ConsultarAsync(conf,
            $"SELECT ejercicio, cerrado, sucursal FROM DbSaldoCtbEjercicioS WHERE empresa = '{emp}'", cancelacion);

        int? cerrado = ejercicios
            .Where(e => e.Booleano("cerrado") && e.Entero("ejercicio") < anio)
            .Select(e => (int?)e.Entero("ejercicio"))
            .Max();

        var iniciales = new ConcurrentDictionary<string, decimal>(StringComparer.Ordinal);

        if (cerrado is int ejercicio)
        {
            progreso?.Report($"Leyendo los saldos del ejercicio {ejercicio} cerrado en SINUBE…");

            foreach (FilaSinube s in await datos.ConsultarAsync(conf,
                         $"SELECT cuenta, saldo FROM DbSaldoCtbCuentaS WHERE empresa = '{emp}' AND ejercicio = {ejercicio}", cancelacion))
            {
                string cuenta = catalogo.Estructura.SinSeparador(s.Texto("cuenta") ?? "");
                iniciales.AddOrUpdate(cuenta, s.Decimal("saldo") ?? 0, (_, v) => v + (s.Decimal("saldo") ?? 0));
            }

            if (ejercicio < anio - 1)
                avisos.Add($"El último ejercicio cerrado en SINUBE es {ejercicio}: los saldos iniciales suman las pólizas desde {ejercicio + 1}.");
        }
        else
        {
            avisos.Add($"SINUBE no tiene un ejercicio cerrado antes de {anio}: los saldos iniciales parten de cero.");
        }

        int desde = (cerrado ?? anio - 1) + 1;
        var anteriores = new List<int>();

        for (int a = desde; a < anio; a++)
            for (int m = 1; m <= 13; m++)
                anteriores.Add(a * 100 + m);

        for (int m = 1; m < mes; m++)
            anteriores.Add(anio * 100 + m);

        if (anteriores.Count > MaximoMesesAcumulados)
            throw new ContabilidadException(
                $"Hay {anteriores.Count} meses entre el último ejercicio cerrado y {anio}{mes:00}. Cierra el ejercicio en SINUBE para calcular los saldos.");

        var delMes = new ConcurrentDictionary<string, (decimal Debe, decimal Haber)>(StringComparer.Ordinal);
        int leidos = 0;
        int total = anteriores.Count + 1;

        await Parallel.ForEachAsync(anteriores.Append(anio * 100 + mes),
            new ParallelOptions { MaxDegreeOfParallelism = ConsultasEnParalelo, CancellationToken = cancelacion },
            async (periodo, ct) =>
            {
                List<FilaSinube> filas = await datos.ConsultarAsync(conf,
                    $"SELECT cuentas, cuenta, cargo, abono, cancelada FROM DbPolizaDet WHERE empresa = '{emp}' AND mesPoliza = {periodo}", ct);

                bool esDelMes = periodo == anio * 100 + mes;

                foreach (FilaSinube f in filas.Where(f => !f.Booleano("cancelada")))
                {
                    decimal cargo = f.Decimal("cargo") ?? 0, abono = f.Decimal("abono") ?? 0;

                    foreach (string cuenta in CuentaYPadres(f, catalogo.Estructura))
                    {
                        if (esDelMes)
                        {
                            delMes.AddOrUpdate(cuenta, (cargo, abono), (_, v) => (v.Debe + cargo, v.Haber + abono));
                        }
                        else
                        {
                            char natur = catalogo.Cuentas.TryGetValue(cuenta, out CuentaContable? c) ? c.Natur : 'D';
                            decimal neto = natur == 'A' ? abono - cargo : cargo - abono;
                            iniciales.AddOrUpdate(cuenta, neto, (_, v) => v + neto);
                        }
                    }
                }

                progreso?.Report($"Leyendo pólizas de SINUBE: {Interlocked.Increment(ref leidos)} de {total} meses…");
            });

        return new Saldos(
            new Dictionary<string, decimal>(iniciales, StringComparer.Ordinal),
            new Dictionary<string, (decimal, decimal)>(delMes, StringComparer.Ordinal),
            avisos);
    }

    /// <summary>DbPolizaDet.cuentas = "117000030003,11700003,1170": la cuenta y sus padres. Sin el arreglo, por la estructura.</summary>
    private static IEnumerable<string> CuentaYPadres(FilaSinube f, EstructuraCuentas estructura)
    {
        string? lista = f.Texto("cuentas");

        if (!string.IsNullOrWhiteSpace(lista))
            return lista.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct();

        var cuentas = new List<string>();

        for (string c = estructura.SinSeparador(f.Texto("cuenta") ?? ""); c != ""; c = estructura.Padre(c))
            cuentas.Add(c);

        return cuentas;
    }

    private static ArchivoContabilidad Validar(ArchivoContabilidad archivo)
    {
        archivo.ErroresEsquema.AddRange(XmlContabilidad.Validar(archivo.Xml));
        return archivo;
    }

    private sealed record Catalogo(Dictionary<string, CuentaContable> Cuentas, EstructuraCuentas Estructura);

    private sealed record Saldos(
        Dictionary<string, decimal> Iniciales,
        Dictionary<string, (decimal Debe, decimal Haber)> DelMes,
        List<string> Avisos);
}

/// <summary>Estructura de la cuenta en SINUBE: dígitos de cada nivel (CtaNivel1..7) y separador (CtaSeparador).</summary>
public sealed class EstructuraCuentas(IReadOnlyList<int> digitosPorNivel, string separador)
{
    private readonly int[] _acumulados = digitosPorNivel.Select((_, i) => digitosPorNivel.Take(i + 1).Sum()).ToArray();

    public string Separador { get; } = separador;

    public string SinSeparador(string cuenta) =>
        (Separador == "" ? cuenta : cuenta.Replace(Separador, "")).Trim();

    /// <summary>Nivel por longitud (0 si no corresponde a ninguno).</summary>
    public int Nivel(string cuenta) => Array.IndexOf(_acumulados, SinSeparador(cuenta).Length) + 1;

    /// <summary>Como el portal (AWr/zWr): "111000010001" → "1110-0001-0001". Si la longitud no es de ningún nivel, sin cambios.</summary>
    public string Formatear(string cuenta)
    {
        string c = SinSeparador(cuenta);
        int nivel = Nivel(c);

        if (nivel <= 1 || Separador == "")
            return c;

        var partes = new List<string>();
        int inicio = 0;

        for (int i = 0; i < nivel; i++)
        {
            partes.Add(c[inicio.._acumulados[i]]);
            inicio = _acumulados[i];
        }

        return string.Join(Separador, partes);
    }

    /// <summary>Cuenta padre sin separador ("" en primer nivel), como DWr del portal.</summary>
    public string Padre(string cuenta)
    {
        string c = SinSeparador(cuenta);
        int nivel = Nivel(c);
        return nivel > 1 ? c[.._acumulados[nivel - 2]] : "";
    }
}

/// <summary>Cuenta del catálogo de SINUBE. Natur: 'A' acreedora, 'D' deudora.</summary>
public sealed record CuentaContable(
    string Cuenta, string NumCta, string SubCtaDe, string Descripcion, int Nivel, string Agrupador, char Natur, bool AceptaMovimientos)
{
    public decimal Final(decimal inicial, decimal debe, decimal haber) =>
        Natur == 'A' ? inicial - debe + haber : inicial + debe - haber;
}

public sealed record RenglonBalanza(CuentaContable Cuenta, decimal SaldoIni, decimal Debe, decimal Haber, decimal SaldoFin);

public sealed record TransaccionContable(
    string NumCta, string DesCta, string Concepto, decimal Debe, decimal Haber,
    List<FilaSinube> Comprobantes, List<FilaSinube> Bancos);

public sealed record PolizaContable(string NumUnIdenPol, DateTime Fecha, string Concepto, List<TransaccionContable> Transacciones);

public sealed record DetalleAuxiliar(DateTime Fecha, string Poliza, string Concepto, decimal Debe, decimal Haber, long Renglon);

public sealed record CuentaAuxiliar(string NumCta, string DesCta, decimal SaldoIni, decimal SaldoFin, List<DetalleAuxiliar> Detalle);

public enum TipoArchivoContabilidad { Catalogo, Balanza, Polizas, Auxiliar }

/// <summary>
/// Tipo de solicitud de pólizas y auxiliares (Anexo 24): AF acto de fiscalización y FC fiscalización compulsa
/// (con número de orden), DE devolución y CO compensación (con número de trámite).
/// </summary>
public sealed record SolicitudContabilidad(string Tipo, string? NumOrden, string? NumTramite)
{
    public static readonly (string Clave, string Nombre)[] Tipos =
    [
        ("AF", "AF · Acto de fiscalización"),
        ("FC", "FC · Fiscalización compulsa"),
        ("DE", "DE · Devolución"),
        ("CO", "CO · Compensación")
    ];

    public bool PideOrden => Tipo is "AF" or "FC";

    /// <summary>Motivo del portal de envío del SAT: 1 AF, 2 DE, 3 CO, 4 FC.</summary>
    public int Motivo => Tipo switch { "AF" => 1, "DE" => 2, "CO" => 3, _ => 4 };

    public void Validar()
    {
        if (!Tipos.Any(t => t.Clave == Tipo))
            throw new ContabilidadException("Elige el tipo de solicitud.");

        // Mismos mensajes que el portal de SINUBE.
        if (PideOrden && string.IsNullOrWhiteSpace(NumOrden))
            throw new ContabilidadException("El número de orden es requerido (AF o FC).");

        if (!PideOrden && string.IsNullOrWhiteSpace(NumTramite))
            throw new ContabilidadException("El número de trámite es requerido (DE o CO).");
    }
}

/// <summary>Un XML generado: nombre SAT, contenido, ZIP para el portal y resultado de la validación con el XSD.</summary>
public sealed class ArchivoContabilidad(TipoArchivoContabilidad tipo, string nombreBase, byte[] xml)
{
    public TipoArchivoContabilidad Tipo { get; } = tipo;
    public string NombreBase { get; } = nombreBase;
    public byte[] Xml { get; } = xml;
    public DateTime Generado { get; init; } = DateTime.Now;

    public int Registros { get; init; }

    /// <summary>Motivo para el portal de envío del SAT: 7 envío mensual (catálogo y balanza); en pólizas y auxiliar, el de la solicitud.</summary>
    public int Motivo { get; init; } = 7;
    public int Comprobantes { get; init; }
    public decimal TotalDebe { get; init; }
    public decimal TotalHaber { get; init; }
    public List<RenglonBalanza>? Balanza { get; init; }

    public List<string> ErroresEsquema { get; } = [];
    public List<string> Avisos { get; } = [];

    public byte[] Zip() => XmlContabilidad.Comprimir(NombreBase + ".xml", Xml);
}

public sealed class ContabilidadException(string mensaje, IReadOnlyList<string>? detalle = null) : InvalidOperationException(mensaje)
{
    public IReadOnlyList<string> Detalle { get; } = detalle ?? [];
}
