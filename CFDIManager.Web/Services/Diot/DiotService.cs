using System.Globalization;
using System.Text;
using System.Xml.Linq;
using CFDIManager.Web.Services.Sinube;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Diot;

/// <summary>Un renglón de la DIOT: proveedor y tipo de operación, con importes en pesos (sin redondear).</summary>
public sealed class DiotLinea
{
    public string Rfc { get; init; } = "";
    public string Nombre { get; set; } = "";
    public string TipoOperacion { get; init; } = "85";
    public string TipoTercero { get; set; } = "04";

    /// <summary>El tipo de operación salió del catálogo de SINUBE (si no, se infirió de los conceptos).</summary>
    public bool DelCatalogo { get; set; }

    public decimal Valor16 { get; set; }
    public decimal Devoluciones16 { get; set; }
    public decimal IvaAcreditable16 { get; set; }
    public decimal IvaRetenido { get; set; }
    public decimal Exentos { get; set; }
    public decimal Tasa0 { get; set; }
    public decimal NoObjeto { get; set; }
    public int Comprobantes { get; set; }
    public HashSet<string> Notas { get; } = [];

    /// <summary>Todos los importes redondeados (art. 20 CFF) quedan en cero: no va en el TXT.</summary>
    public bool Vacia =>
        new[] { Valor16, Devoluciones16, IvaAcreditable16, IvaRetenido, Exentos, Tasa0, NoObjeto }.All(v => DiotService.RedondeoCff(v) == 0);
}

public sealed record DiotRevision(string Tipo, string Texto);

/// <summary>Resultado del cálculo de la DIOT de un mes.</summary>
public sealed class DiotCalculo
{
    public string Rfc { get; init; } = "";
    public int Anio { get; init; }
    public int Mes { get; init; }
    public DateTime Calculado { get; init; } = DateTime.Now;

    /// <summary>El catálogo se leyó de SINUBE en este cálculo (si no, se usó la última copia guardada).</summary>
    public bool CatalogoEnVivo { get; init; }
    public string MensajeCatalogo { get; init; } = "";
    public int ProveedoresCatalogo { get; init; }

    public List<DiotLinea> Lineas { get; init; } = [];
    public List<DiotRevision> Revisiones { get; init; } = [];

    public int Pue { get; init; }
    public int NotasCredito { get; init; }
    public int Pagos { get; init; }

    public IEnumerable<DiotLinea> LineasTxt => Lineas.Where(l => !l.Vacia);

    public string NombreTxt => $"DIOT_{Rfc}_{Anio}{Mes:00}.txt";
}

/// <summary>
/// DIOT con el layout del SAT vigente desde 2025 (54 campos separados por "|", UTF-8 sin BOM, pesos enteros), calculada
/// con los CFDI recibidos de la bóveda y el catálogo de proveedores de SINUBE, que se lee en vivo antes de cada cálculo.
/// Base de flujo (lo pagado): PUE y notas de crédito por fecha de emisión; PPD por la fecha de pago del complemento,
/// proporcional a lo pagado. Notas de crédito neteadas contra el valor del mes, como SINUBE. Conceptos con ObjetoImp 01
/// van a no objeto (campo 52). Solo IVA (el IEPS y el ISR retenido no van en la DIOT).
/// </summary>
public class DiotService(PostgreSqlRepository repo, SinubeService sinube, SinubeDatosService datos, ILogger<DiotService> log)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // El complemento de pago puede emitirse meses después del pago.
    private const int MesesDespuesParaPagos = 3;

    public static readonly IReadOnlyDictionary<string, string> TiposTercero = new Dictionary<string, string>
    {
        ["04"] = "Proveedor nacional",
        ["05"] = "Proveedor extranjero",
        ["15"] = "Proveedor global"
    };

    public static readonly IReadOnlyDictionary<string, string> TiposOperacion = new Dictionary<string, string>
    {
        ["02"] = "Enajenación de bienes",
        ["03"] = "Servicios profesionales",
        ["06"] = "Uso o goce temporal de bienes",
        ["07"] = "Importación de bienes o servicios",
        ["08"] = "Importación por transferencia virtual",
        ["85"] = "Otros",
        ["87"] = "Operaciones globales"
    };

    // ───────────── Catálogo de proveedores (SINUBE) ─────────────

    /// <summary>
    /// Lee el catálogo de proveedores de SINUBE y reemplaza la copia local. Regresa cuántos proveedores quedaron.
    /// tipoOperacion y tipoTerceros (pestaña Cuentas → DIOT del proveedor) son la clave de los catálogos de la empresa
    /// DbTipoOperacion y DbTipoTerceros, que muestran su descripción ("OTROS", "PROVEEDOR NACIONAL"); el código SAT sale
    /// de esa descripción. No están en DbProveedor: se buscan por número de proveedor en <see cref="EntidadesDiot"/>.
    /// </summary>
    public async Task<int> ActualizarCatalogoAsync(EmpresaDto empresa, CancellationToken cancelacion = default)
    {
        SinubeConfiguracionDto configuracion = sinube.ObtenerConfiguracion(empresa);
        string emp = configuracion.Empresa.Replace("'", "");

        Task<List<FilaSinube>> tareaProveedores = datos.ConsultarAsync(configuracion,
            $"SELECT proveedor, rfcProveedor, razonSocial FROM DbProveedor WHERE empresa = '{emp}'", cancelacion);
        Task<Dictionary<string, string>> tareaOperaciones = DescripcionesAsync(configuracion,
            $"SELECT tipoOperacion, descripcion FROM DbTipoOperacion WHERE empresa = '{emp}'", "tipoOperacion", cancelacion);
        Task<Dictionary<string, string>> tareaTerceros = DescripcionesAsync(configuracion,
            $"SELECT tipoTerceros, descripcion FROM DbTipoTerceros WHERE empresa = '{emp}'", "tipoTerceros", cancelacion);

        List<FilaSinube> filas = await tareaProveedores;
        Dictionary<string, string> operaciones = await tareaOperaciones;
        Dictionary<string, string> terceros = await tareaTerceros;
        Dictionary<string, (string Operacion, string Terceros)> diot = await DiotPorProveedorAsync(configuracion, emp, cancelacion);

        var proveedores = new Dictionary<string, DiotProveedorCatalogoDto>(StringComparer.OrdinalIgnoreCase);
        foreach (FilaSinube f in filas)
        {
            string rfc = (f.Texto("rfcProveedor") ?? "").Trim().ToUpperInvariant();
            if (rfc.Length < 12)
                continue;

            (string claveOperacion, string claveTerceros) = diot.GetValueOrDefault((f.Texto("proveedor") ?? "").Trim(), ("", ""));
            (string operacion, string operacionSinube) = Resolver(claveOperacion, operaciones, CodigoOperacion);
            (string tercero, string terceroSinube) = Resolver(claveTerceros, terceros, CodigoTercero);

            proveedores.TryAdd(rfc, new DiotProveedorCatalogoDto
            {
                Rfc = rfc,
                RazonSocial = (f.Texto("razonSocial") ?? "").Trim(),
                TipoOperacion = operacion,
                TipoTercero = tercero,
                TipoOperacionSinube = operacionSinube,
                TipoTerceroSinube = terceroSinube
            });
        }

        repo.ReemplazarProveedoresDiot(empresa.EmpresaId, proveedores.Values);
        return proveedores.Count;
    }

    public List<DiotProveedorCatalogoDto> Catalogo(long empresaId) => repo.ObtenerProveedoresDiot(empresaId);

    // Entidades donde puede estar la pestaña Cuentas → DIOT del proveedor: no está en DbProveedor ("No puede usar el
    // campo '.tipoOperacion' pues no existe en 'DbProveedor'"); el portal la arma en el servidor (SerProveedor).
    private static readonly string[] EntidadesDiot = ["DbProveedorSucursal", "DbProveedorBlob", "DbProveedor_A"];

    /// <summary>
    /// Número de proveedor → (clave de tipo de operación, clave de tipo de terceros), de la primera entidad que tenga
    /// esos campos. Si hay un renglón por sucursal, gana el de la sucursal configurada. Si ninguna los tiene, el error
    /// lista los nombres de campo de cada una (nunca valores) para saber dónde están.
    /// </summary>
    private async Task<Dictionary<string, (string Operacion, string Terceros)>> DiotPorProveedorAsync(
        SinubeConfiguracionDto configuracion, string emp, CancellationToken cancelacion)
    {
        var diagnostico = new List<string>();
        foreach (string entidad in EntidadesDiot)
        {
            List<FilaSinube> filas;
            try
            {
                filas = await datos.ConsultarAsync(configuracion, $"SELECT * FROM {entidad} WHERE empresa = '{emp}'", cancelacion);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                diagnostico.Add($"{entidad}: {ex.Message}");
                continue;
            }

            string[] campos = filas.FirstOrDefault()?.Campos.ToArray() ?? [];
            string? Campo(string nombre) => campos.FirstOrDefault(c => c.Equals(nombre, StringComparison.OrdinalIgnoreCase));
            if (Campo("proveedor") is not string cProveedor || Campo("tipoOperacion") is not string cOperacion ||
                (Campo("tipoTerceros") ?? Campo("tipoTercero")) is not string cTerceros)
            {
                diagnostico.Add($"{entidad}: " + (campos.Length == 0 ? "sin registros" : string.Join(", ", campos.Order(StringComparer.OrdinalIgnoreCase))));
                continue;
            }

            string? cSucursal = Campo("sucursal");
            var resultado = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            foreach (FilaSinube f in filas)
            {
                string proveedor = (f.Texto(cProveedor) ?? "").Trim();
                var valor = ((f.Texto(cOperacion) ?? "").Trim(), (f.Texto(cTerceros) ?? "").Trim());
                if (proveedor.Length == 0 || valor is ("", ""))
                    continue;

                bool deLaSucursal = cSucursal is not null &&
                                    string.Equals((f.Texto(cSucursal) ?? "").Trim(), configuracion.Sucursal, StringComparison.OrdinalIgnoreCase);
                if (deLaSucursal || !resultado.ContainsKey(proveedor))
                    resultado[proveedor] = valor;
            }

            log.LogInformation("DIOT: tipo de operación y de tercero leídos de {Entidad} ({Proveedores} proveedores).", entidad, resultado.Count);
            return resultado;
        }

        throw new InvalidOperationException(
            "No se encontró en SINUBE dónde guarda el tipo de operación y de tercero del proveedor. Campos de cada entidad revisada: " +
            string.Join(" | ", diagnostico));
    }

    /// <summary>Clave → descripción de un catálogo de SINUBE; vacío si no se pudo leer (se usa la clave sola).</summary>
    private async Task<Dictionary<string, string>> DescripcionesAsync(
        SinubeConfiguracionDto configuracion, string consulta, string campoClave, CancellationToken cancelacion)
    {
        var descripciones = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (FilaSinube f in await datos.ConsultarAsync(configuracion, consulta, cancelacion))
            {
                if (f.Texto(campoClave) is { Length: > 0 } clave)
                    descripciones[clave.Trim()] = (f.Texto("descripcion") ?? "").Trim();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "DIOT: no se pudo leer el catálogo de SINUBE ({Consulta}).", consulta);
        }

        return descripciones;
    }

    /// <summary>
    /// Código SAT de la clave del proveedor: primero por la descripción del catálogo de SINUBE ("OTROS" → 85) y, si no
    /// se reconoce, por la clave misma si ya es un código SAT. Regresa también lo que dice SINUBE, para mostrarlo.
    /// </summary>
    private static (string Codigo, string Sinube) Resolver(string clave, Dictionary<string, string> descripciones, Func<string, string> codigo)
    {
        if (clave.Length == 0)
            return ("", "");

        string descripcion = descripciones.GetValueOrDefault(clave, "");
        string sinube = descripcion.Length > 0 ? $"{clave} · {descripcion}" : clave;
        string porDescripcion = descripcion.Length > 0 ? codigo(descripcion) : "";
        return (porDescripcion.Length > 0 ? porDescripcion : codigo(clave), sinube);
    }

    /// <summary>Código SAT de tipo de operación (02, 03, 06, 07, 08, 85, 87) a partir del valor de SINUBE; vacío si no se reconoce.</summary>
    public static string CodigoOperacion(string valor)
    {
        if (Digitos(valor) is string codigo)
            return TiposOperacion.ContainsKey(codigo) ? codigo : "";

        string v = Normalizar(valor);
        return v switch
        {
            _ when v.Contains("PROFESIONAL") => "03",
            _ when v.Contains("ARRENDAMIENTO") || v.Contains("USO O GOCE") => "06",
            _ when v.Contains("VIRTUAL") => "08",
            _ when v.Contains("IMPORTACION") => "07",
            _ when v.Contains("ENAJENACION") || v.Contains("BIENES") => "02",
            _ when v.Contains("GLOBAL") => "87",
            _ when v.Contains("OTRO") => "85",
            _ => ""
        };
    }

    /// <summary>Código SAT de tipo de tercero (04, 05, 15) a partir del valor de SINUBE; vacío si no se reconoce.</summary>
    public static string CodigoTercero(string valor)
    {
        if (Digitos(valor) is string codigo)
            return TiposTercero.ContainsKey(codigo) ? codigo : "";

        string v = Normalizar(valor);
        return v switch
        {
            _ when v.Contains("EXTRANJERO") => "05",
            _ when v.Contains("GLOBAL") => "15",
            _ when v.Contains("NACIONAL") => "04",
            _ => ""
        };
    }

    /// <summary>Los dígitos con que empieza el valor ("85", "85 - Otros", "4"), a dos posiciones.</summary>
    private static string? Digitos(string valor)
    {
        string d = new(valor.Trim().TakeWhile(char.IsDigit).ToArray());
        return d.Length is 0 or > 2 ? null : d.PadLeft(2, '0');
    }

    private static string Normalizar(string valor)
    {
        string formD = valor.ToUpperInvariant().Normalize(NormalizationForm.FormD);
        return new string(formD.Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray());
    }

    // ───────────── Cálculo ─────────────

    /// <summary>
    /// Actualiza el catálogo de SINUBE y calcula la DIOT del mes. Si SINUBE no responde, calcula con la última copia
    /// del catálogo y lo avisa.
    /// </summary>
    public async Task<DiotCalculo> CalcularAsync(EmpresaDto empresa, int anio, int mes, CancellationToken cancelacion = default)
    {
        bool enVivo;
        string mensajeCatalogo;
        try
        {
            int n = await ActualizarCatalogoAsync(empresa, cancelacion);
            enVivo = true;
            mensajeCatalogo = $"Catálogo leído de SINUBE: {n} proveedores.";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "DIOT: no se pudo leer el catálogo de proveedores de SINUBE para {Rfc}.", empresa.Rfc);
            enVivo = false;
            List<DiotProveedorCatalogoDto> guardado = repo.ObtenerProveedoresDiot(empresa.EmpresaId);
            mensajeCatalogo = guardado.Count == 0
                ? $"No se pudo leer el catálogo de SINUBE ({ex.Message}) y no hay copia guardada: los tipos se infirieron."
                : $"No se pudo leer el catálogo de SINUBE ({ex.Message}). Se usó la copia del {guardado.Max(p => p.Actualizado):dd/MM/yyyy HH:mm}.";
        }

        Dictionary<string, DiotProveedorCatalogoDto> catalogo = repo.ObtenerProveedoresDiot(empresa.EmpresaId)
            .ToDictionary(p => p.Rfc, StringComparer.OrdinalIgnoreCase);

        return Calcular(empresa, anio, mes, catalogo, enVivo, mensajeCatalogo);
    }

    private DiotCalculo Calcular(EmpresaDto empresa, int anio, int mes, Dictionary<string, DiotProveedorCatalogoDto> catalogo,
        bool catalogoEnVivo, string mensajeCatalogo)
    {
        var desde = new DateTime(anio, mes, 1);
        var hasta = desde.AddMonths(1);
        string periodo = $"{anio}-{mes:00}";
        var revisiones = new List<DiotRevision>();
        var lineas = new Dictionary<(string Rfc, string TipoOp), DiotLinea>();
        var notasCredito = new List<(Comprobante Nota, string TipoOp)>();
        int nPue = 0, nPagos = 0;

        DiotLinea Linea(string rfc, string nombre, string tipoOp)
        {
            if (!lineas.TryGetValue((rfc, tipoOp), out DiotLinea? l))
                lineas[(rfc, tipoOp)] = l = new DiotLinea { Rfc = rfc, Nombre = nombre, TipoOperacion = tipoOp };
            return l;
        }

        string TipoOperacion(string rfc, Comprobante? c)
        {
            if (catalogo.TryGetValue(rfc, out var p) && p.TipoOperacion.Length > 0)
                return p.TipoOperacion;

            string clave = c?.Conceptos.OrderByDescending(x => x.Importe).Select(x => x.ClaveProdServ).FirstOrDefault() ?? "";
            if (clave.StartsWith("1510")) return "02"; // combustibles y mercancías
            if (clave.StartsWith("8011")) return "03"; // servicios profesionales (heurístico)
            return "85";
        }

        List<DiotComprobanteDto> registros = repo.ObtenerComprobantesDiot(empresa.EmpresaId, desde, hasta, hasta.AddMonths(MesesDespuesParaPagos));
        var vistos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var comprobantes = new List<Comprobante>();

        foreach (DiotComprobanteDto r in registros)
        {
            if (!vistos.Add(r.Uuid))
                continue;

            if (Leer(r.RutaXml) is Comprobante c)
                comprobantes.Add(c);
            else
                revisiones.Add(new("Sin XML", $"No se pudo leer el XML de {r.NombreEmisor} ({r.Uuid}); no entró al cálculo."));
        }

        // Facturas PPD que pagan los complementos del mes (pueden ser de cualquier mes).
        Dictionary<string, string> rutasFacturas = repo.ObtenerRutasRecibidosPorUuid(empresa.EmpresaId,
            comprobantes.Where(c => c.Tipo == "P").SelectMany(c => c.Pagos)
                .Where(p => p.FechaPago >= desde && p.FechaPago < hasta).SelectMany(p => p.Doctos).Select(d => d.Uuid));
        var facturas = new Dictionary<string, Comprobante?>(StringComparer.OrdinalIgnoreCase);
        Comprobante? Factura(string uuid)
        {
            if (!facturas.TryGetValue(uuid, out Comprobante? f))
                facturas[uuid] = f = rutasFacturas.TryGetValue(uuid, out string? ruta) ? Leer(ruta) : null;
            return f;
        }

        foreach (Comprobante c in comprobantes)
        {
            switch (c.Tipo)
            {
                case "I":
                {
                    if (c.MetodoPago != "PUE")
                    {
                        revisiones.Add(new("Sin método de pago", $"{c.EmisorNombre} ({c.Uuid}) no tiene método de pago; no se sumó."));
                        break;
                    }

                    Desglose d = Desglosar(c);
                    decimal tc = c.TipoCambio;
                    DiotLinea l = Linea(c.EmisorRfc, c.EmisorNombre, TipoOperacion(c.EmisorRfc, c));
                    Sumar(l, d, tc);
                    l.Comprobantes++;
                    Anotar(l, d, revisiones, c);
                    nPue++;
                    break;
                }
                case "E":
                    notasCredito.Add((c, TipoOperacion(c.EmisorRfc, c)));
                    break;
                case "P":
                    foreach (Pago pago in c.Pagos.Where(p => p.FechaPago >= desde && p.FechaPago < hasta))
                    {
                        foreach (DoctoRel docto in pago.Doctos)
                        {
                            nPagos++;
                            // Importe del documento (en su moneda) a pesos: ÷ equivalencia → moneda del pago, × tipo de cambio.
                            decimal factor = pago.TipoCambio / (docto.Equivalencia > 0 ? docto.Equivalencia : 1);
                            Comprobante? fac = Factura(docto.Uuid);

                            if (fac is not null && fac.MetodoPago != "PPD")
                            {
                                revisiones.Add(new("Pago inesperado",
                                    $"El complemento {c.Uuid} de {c.EmisorNombre} paga la factura {docto.Uuid}, que es {fac.MetodoPago}, no PPD; se ignoró."));
                                continue;
                            }

                            DiotLinea l = Linea(c.EmisorRfc, fac?.EmisorNombre ?? c.EmisorNombre, TipoOperacion(c.EmisorRfc, fac));
                            l.Comprobantes++;

                            if (fac is not null && fac.Total > 0)
                            {
                                // Proporcional a lo pagado, con el desglose completo de la factura.
                                Desglose d = Desglosar(fac);
                                Sumar(l, d, docto.ImpPagado / fac.Total * factor);
                                Anotar(l, d, revisiones, fac);
                            }
                            else if (docto.Impuestos is Desglose dr)
                            {
                                // La factura no está en la bóveda: impuestos del documento en el complemento (Pagos 2.0).
                                Sumar(l, dr, factor);
                                l.Notas.Add("Pago de factura que no está en la bóveda: se tomaron los impuestos del complemento.");
                            }
                            else if (docto.ObjetoImp == "01")
                            {
                                l.NoObjeto += docto.ImpPagado * factor;
                            }
                            else
                            {
                                decimal pesos = docto.ImpPagado * factor;
                                decimal baseEst = pesos / 1.16m;
                                l.Valor16 += baseEst;
                                l.IvaAcreditable16 += pesos - baseEst;
                                l.Notas.Add("IVA estimado al 16 % (pago sin factura en la bóveda ni impuestos en el complemento).");
                                revisiones.Add(new("Pago sin factura",
                                    $"{c.EmisorNombre}: pago de {pesos:N2} el {pago.FechaPago:dd/MM/yyyy} de la factura {docto.Uuid}, que no está en la bóveda; IVA estimado al 16 %."));
                            }
                        }
                    }
                    break;
            }
        }

        // Notas de crédito: se netean contra el valor del mes (como SINUBE); el SAT no acepta devoluciones mayores al valor.
        foreach ((Comprobante nota, string tipoOp) in notasCredito)
        {
            Desglose d = Desglosar(nota);
            decimal b16 = d.Base16 * nota.TipoCambio, i16 = d.Iva16 * nota.TipoCambio;
            DiotLinea l = Linea(nota.EmisorRfc, nota.EmisorNombre, tipoOp);
            decimal aplicaBase = Math.Min(b16, l.Valor16), aplicaIva = Math.Min(i16, l.IvaAcreditable16);
            l.Valor16 -= aplicaBase;
            l.IvaAcreditable16 -= aplicaIva;
            l.Comprobantes++;
            l.Notas.Add("Nota de crédito neteada contra el valor del mes.");

            if (b16 - aplicaBase > 0.5m || i16 - aplicaIva > 0.5m)
                revisiones.Add(new("Devolución pendiente",
                    $"La nota de crédito {nota.Uuid} de {nota.EmisorNombre} (base {b16:N2}, IVA {i16:N2}) es mayor que el valor del mes; revísala."));
            if (d.Tasa0 + d.Exento + d.NoObjeto > 0)
                revisiones.Add(new("Nota de crédito",
                    $"La nota de crédito {nota.Uuid} de {nota.EmisorNombre} trae importes a tasa 0 %, exentos o no objeto: no se restaron."));
        }

        // Tipo de tercero y revisiones por proveedor.
        foreach (DiotLinea l in lineas.Values)
        {
            catalogo.TryGetValue(l.Rfc, out DiotProveedorCatalogoDto? p);
            l.DelCatalogo = p is { TipoOperacion.Length: > 0 };
            l.TipoTercero = p is { TipoTercero.Length: > 0 } ? p.TipoTercero
                : l.Rfc.StartsWith("XEXX", StringComparison.OrdinalIgnoreCase) ? "05" : "04";

            if (l.Vacia)
                continue;

            if (p is null)
                revisiones.Add(new("Proveedor sin catálogo",
                    $"{l.Rfc} ({l.Nombre}) no está en el catálogo de SINUBE; su tipo de operación ({l.TipoOperacion}) se infirió."));
            else if (!l.DelCatalogo)
                revisiones.Add(new("Proveedor sin catálogo",
                    $"{l.Rfc} ({l.Nombre}): el tipo de operación de SINUBE (\"{p.TipoOperacionSinube}\") no es válido; se infirió {l.TipoOperacion}."));

            if (l.TipoTercero == "15" && l.TipoOperacion != "87")
                revisiones.Add(new("Tipo de operación", $"{l.Rfc} es proveedor global (15) y su tipo de operación es {l.TipoOperacion}; para global debe ser 87."));
            if (l.TipoTercero == "05")
                revisiones.Add(new("Extranjero", $"{l.Rfc} ({l.Nombre}) es proveedor extranjero: los campos 4 a 7 del TXT hay que llenarlos a mano."));
        }

        return new DiotCalculo
        {
            Rfc = empresa.Rfc,
            Anio = anio,
            Mes = mes,
            CatalogoEnVivo = catalogoEnVivo,
            MensajeCatalogo = mensajeCatalogo,
            ProveedoresCatalogo = catalogo.Count,
            Lineas = lineas.Values.OrderBy(l => l.Nombre, StringComparer.OrdinalIgnoreCase).ToList(),
            Revisiones = revisiones,
            Pue = nPue,
            NotasCredito = notasCredito.Count,
            Pagos = nPagos
        };
    }

    private static void Sumar(DiotLinea l, Desglose d, decimal factor)
    {
        l.Valor16 += d.Base16 * factor;
        l.IvaAcreditable16 += d.Iva16 * factor;
        l.Tasa0 += d.Tasa0 * factor;
        l.Exentos += d.Exento * factor;
        l.NoObjeto += d.NoObjeto * factor;
        l.IvaRetenido += d.IvaRetenido * factor;
    }

    private static void Anotar(DiotLinea l, Desglose d, List<DiotRevision> revisiones, Comprobante c)
    {
        if (d.SinTraslados && d.Exento > 0) l.Notas.Add("Comprobante sin IVA trasladado: se tomó como exento.");
        if (d.NoObjeto > 0) l.Notas.Add("Conceptos no objeto de IVA (ObjetoImp 01).");
        if (d.OtraTasa)
            revisiones.Add(new("Otra tasa", $"{c.EmisorNombre} ({c.Uuid}) tiene IVA a una tasa distinta de 16 % y 0 %; se sumó con el 16 %."));
    }

    // ───────────── TXT ─────────────

    /// <summary>Redondeo del art. 20 del CFF: .01 a .50 baja, .51 a .99 sube.</summary>
    public static long RedondeoCff(decimal v)
    {
        decimal piso = Math.Floor(v);
        return (long)(v - piso <= 0.50m ? piso : piso + 1);
    }

    /// <summary>Archivo de carga batch: 54 campos por renglón, UTF-8 sin BOM, fin de línea CRLF.</summary>
    public static byte[] GenerarTxt(DiotCalculo calculo) =>
        new UTF8Encoding(false).GetBytes(string.Concat(calculo.LineasTxt.Select(l => RenglonTxt(l) + "\r\n")));

    public static string RenglonTxt(DiotLinea l)
    {
        static string N(decimal v) => RedondeoCff(v).ToString(Inv);

        var campos = Enumerable.Repeat("0", 54).ToArray();
        campos[0] = l.TipoTercero;
        campos[1] = l.TipoOperacion;
        campos[2] = l.Rfc;
        campos[3] = campos[4] = campos[5] = campos[6] = ""; // solo extranjeros
        campos[11] = N(l.Valor16);            // valor de actos al 16 %
        campos[12] = N(l.Devoluciones16);     // devoluciones al 16 %
        campos[21] = N(l.IvaAcreditable16);   // IVA acreditable al 16 % (exclusivo de gravados)
        campos[47] = N(l.IvaRetenido);        // IVA retenido
        campos[49] = N(l.Exentos);            // actos exentos
        campos[50] = N(l.Tasa0);              // tasa 0 %
        campos[51] = N(l.NoObjeto);           // no objeto en territorio nacional
        campos[53] = "01";                    // manifiesto de efectos fiscales
        return string.Join("|", campos);
    }

    // ───────────── Lectura del XML ─────────────

    private sealed record Desglose(decimal Base16, decimal Iva16, decimal Tasa0, decimal Exento, decimal NoObjeto, decimal IvaRetenido,
        bool SinTraslados = false, bool OtraTasa = false);

    private sealed class DoctoRel
    {
        public string Uuid = "";
        public decimal ImpPagado;
        public decimal Equivalencia = 1;
        public string ObjetoImp = "";
        public Desglose? Impuestos;
    }

    private sealed class Pago
    {
        public DateTime FechaPago;
        public decimal TipoCambio = 1;
        public List<DoctoRel> Doctos = [];
    }

    private sealed class Comprobante
    {
        public string Uuid = "";
        public string Tipo = "";
        public string? MetodoPago;
        public string EmisorRfc = "";
        public string EmisorNombre = "";
        public decimal TipoCambio = 1;
        public decimal SubTotal;
        public decimal Descuento;
        public decimal Total;
        public List<(string Impuesto, string TipoFactor, decimal Base, decimal Tasa, decimal Importe)> Traslados = [];
        public decimal IvaRetenido;
        public List<(string ClaveProdServ, decimal Importe, string ObjetoImp)> Conceptos = [];
        public List<Pago> Pagos = [];
    }

    private static string A(XElement e, string nombre) => e.Attributes().FirstOrDefault(a => a.Name.LocalName == nombre)?.Value ?? "";

    private static decimal N(XElement e, string nombre) =>
        decimal.TryParse(A(e, nombre), NumberStyles.Number, Inv, out decimal v) ? v : 0;

    private static IEnumerable<XElement> Hijos(XElement e, string nombre) => e.Elements().Where(x => x.Name.LocalName == nombre);

    private static IEnumerable<XElement> Nietos(XElement e, string grupo, string nombre) => Hijos(e, grupo).SelectMany(g => Hijos(g, nombre));

    private static Comprobante? Leer(string ruta)
    {
        XElement raiz;
        try
        {
            raiz = XDocument.Load(ruta).Root!;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException or ArgumentException)
        {
            return null;
        }

        var c = new Comprobante
        {
            Tipo = A(raiz, "TipoDeComprobante"),
            MetodoPago = A(raiz, "MetodoPago") is { Length: > 0 } m ? m : null,
            SubTotal = N(raiz, "SubTotal"),
            Descuento = N(raiz, "Descuento"),
            Total = N(raiz, "Total")
        };

        string moneda = A(raiz, "Moneda");
        c.TipoCambio = moneda is "" or "MXN" or "XXX" ? 1 : N(raiz, "TipoCambio") is > 0 and var tc ? tc : 1;

        if (Hijos(raiz, "Emisor").FirstOrDefault() is XElement emisor)
        {
            c.EmisorRfc = A(emisor, "Rfc").Trim().ToUpperInvariant();
            c.EmisorNombre = A(emisor, "Nombre");
        }

        c.Uuid = raiz.Descendants().FirstOrDefault(e => e.Name.LocalName == "TimbreFiscalDigital") is XElement timbre
            ? A(timbre, "UUID").ToUpperInvariant() : "";

        foreach (XElement impuestos in Hijos(raiz, "Impuestos"))
        {
            foreach (XElement t in Nietos(impuestos, "Traslados", "Traslado"))
            {
                decimal tasa = N(t, "TasaOCuota"), importe = N(t, "Importe"), @base = N(t, "Base");
                if (@base == 0 && tasa > 0 && importe > 0) @base = importe / tasa;
                c.Traslados.Add((A(t, "Impuesto"), A(t, "TipoFactor"), @base, tasa, importe));
            }

            c.IvaRetenido += Nietos(impuestos, "Retenciones", "Retencion").Where(r => A(r, "Impuesto") == "002").Sum(r => N(r, "Importe"));
        }

        foreach (XElement con in Nietos(raiz, "Conceptos", "Concepto"))
            c.Conceptos.Add((A(con, "ClaveProdServ"), N(con, "Importe") - N(con, "Descuento"), A(con, "ObjetoImp")));

        foreach (XElement p in raiz.Descendants().Where(e => e.Name.LocalName == "Pago"))
        {
            if (!DateTime.TryParse(A(p, "FechaPago"), Inv, DateTimeStyles.None, out DateTime fecha))
                continue;

            var pago = new Pago
            {
                FechaPago = fecha,
                TipoCambio = A(p, "MonedaP") is "" or "MXN" ? 1 : N(p, "TipoCambioP") is > 0 and var t ? t : 1
            };

            foreach (XElement d in Hijos(p, "DoctoRelacionado"))
            {
                var docto = new DoctoRel
                {
                    Uuid = A(d, "IdDocumento").Trim().ToUpperInvariant(),
                    ImpPagado = N(d, "ImpPagado"),
                    Equivalencia = N(d, "EquivalenciaDR") is > 0 and var eq ? eq : 1,
                    ObjetoImp = A(d, "ObjetoImpDR")
                };

                if (Hijos(d, "ImpuestosDR").FirstOrDefault() is XElement imp)
                {
                    var traslados = Nietos(imp, "TrasladosDR", "TrasladoDR")
                        .Select(t => (Impuesto: A(t, "ImpuestoDR"), TipoFactor: A(t, "TipoFactorDR"), Base: N(t, "BaseDR"),
                            Tasa: N(t, "TasaOCuotaDR"), Importe: N(t, "ImporteDR")))
                        .ToList();
                    decimal retenido = Nietos(imp, "RetencionesDR", "RetencionDR").Where(r => A(r, "ImpuestoDR") == "002").Sum(r => N(r, "ImporteDR"));
                    docto.Impuestos = DesglosarIva(traslados, 0, retenido);
                }

                pago.Doctos.Add(docto);
            }

            c.Pagos.Add(pago);
        }

        return c;
    }

    /// <summary>Desglose de IVA del comprobante, en su moneda.</summary>
    private static Desglose Desglosar(Comprobante c)
    {
        // Conceptos con ObjetoImp 01: actos no objeto (campo 52), también en facturas mixtas, como lo hace SINUBE.
        decimal noObjeto = c.Conceptos.Where(x => x.ObjetoImp == "01").Sum(x => x.Importe);
        Desglose d = DesglosarIva(c.Traslados, noObjeto, c.IvaRetenido);

        // Sin IVA trasladado: lo que no es no objeto se toma como exento (campo 50).
        if (!c.Traslados.Any(t => t.Impuesto == "002"))
        {
            decimal exento = c.Conceptos.Count == 0 ? c.SubTotal - c.Descuento : c.Conceptos.Where(x => x.ObjetoImp != "01").Sum(x => x.Importe);
            d = d with { Exento = d.Exento + Math.Max(0, exento), SinTraslados = true };
        }

        return d;
    }

    private static Desglose DesglosarIva(
        IEnumerable<(string Impuesto, string TipoFactor, decimal Base, decimal Tasa, decimal Importe)> traslados, decimal noObjeto, decimal retenido)
    {
        decimal b16 = 0, i16 = 0, b0 = 0, exento = 0;
        bool otraTasa = false;
        foreach (var t in traslados.Where(t => t.Impuesto == "002")) // el IEPS (003) no va en la DIOT
        {
            if (t.TipoFactor == "Exento") exento += t.Base;
            else if (t.Tasa == 0m) b0 += t.Base;
            else
            {
                // Otra tasa (p. ej. 8 % de frontera): se suma al 16 % y se avisa.
                if (t.Tasa != 0.16m) otraTasa = true;
                b16 += t.Base;
                i16 += t.Importe;
            }
        }

        return new Desglose(b16, i16, b0, exento, noObjeto, retenido, OtraTasa: otraTasa);
    }
}
