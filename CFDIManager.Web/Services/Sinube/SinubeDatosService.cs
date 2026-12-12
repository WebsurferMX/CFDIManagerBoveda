using System.Text;
using CFDIParser.Models;

namespace CFDIManager.Web.Services.Sinube;

/// <summary>
/// Consultas de solo lectura a la base de SINUBE por su servicio getpost, con el protocolo de
/// HerramientasSinube 13.9 (ClsSiNubeGetPost.ejecutarConsulta + ClsBlobReader, analizado con REA):
/// POST form-urlencoded "&amp;tipo=3&amp;emp=&amp;suc=&amp;usu=&amp;pas=&amp;cns=" donde cns es un SELECT sobre
/// entidades Db* (p. ej. DbFacturaProveedorDeXML) con TAMPAG/CURSOR para paginar.
/// Ver Documentacion\Conciliacion_SINUBE_vs_SAT.md.
/// </summary>
public class SinubeDatosService(SinubeService sinube, IHttpClientFactory http)
{
    public const string ClienteHttp = "SinubeDatos";

    private const string UrlProduccion = "http://getpost.si-nube.appspot.com/getpost";
    private const string UrlPruebas = "http://getpost.facturanube.appspot.com/getpost";

    private const string Nulo = "&NullSiNube;";
    private const char SeparadorFilas = '¬';
    private const int TamanoPagina = 1000;

    // Escapes del lector del portal (rOr): primero el nivel 1, luego los niveles 2→1 y 3→2.
    private static readonly (string Escape, string Valor)[] Escapes =
    [
        ("&PipeSiNube;", "|"), ("&EnterSiNube;", "\n"), ("&SeparadorSiNube;", "¬"),
        ("&DiagonalSiNube;", "/"), ("&MasSiNube;", "+"), ("&IgualSiNube;", "="),
        ("&Pipe2SiNube;", "&PipeSiNube;"), ("&Enter2SiNube;", "&EnterSiNube;"), ("&Separador2SiNube;", "&SeparadorSiNube;"),
        ("&Diagonal2SiNube;", "&DiagonalSiNube;"), ("&Mas2SiNube;", "&MasSiNube;"), ("&Igual2SiNube;", "&IgualSiNube;"),
        ("&Pipe3SiNube;", "&Pipe2SiNube;"), ("&Enter3SiNube;", "&Enter2SiNube;"), ("&Separador3SiNube;", "&Separador2SiNube;"),
        ("&Diagonal3SiNube;", "&Diagonal2SiNube;"), ("&Mas3SiNube;", "&Mas2SiNube;"), ("&Igual3SiNube;", "&Igual2SiNube;")
    ];

    /// <summary>
    /// UUID de las facturas de clientes (DbFactura) que ya están en SINUBE en esos meses (por fecha de factura).
    /// Una consulta por mes: así no se manda uno por uno lo que SINUBE ya tiene.
    /// </summary>
    public Task<HashSet<string>> UuidsFacturasClientesAsync(
        SinubeConfiguracionDto configuracion,
        IEnumerable<DateTime> meses,
        CancellationToken cancelacion = default) =>
        UuidsEnSinubeAsync(configuracion, clientes: true, meses, cancelacion);

    /// <summary>
    /// UUID que SINUBE ya tiene en esos meses: facturas de clientes (DbFactura) o de proveedores
    /// (DbFacturaProveedorDeXML), las mismas entidades que la Conciliación.
    /// </summary>
    public async Task<HashSet<string>> UuidsEnSinubeAsync(
        SinubeConfiguracionDto configuracion,
        bool clientes,
        IEnumerable<DateTime> meses,
        CancellationToken cancelacion = default)
    {
        var uuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string empresa = configuracion.Empresa.Replace("'", "");
        (string entidad, string campo) = clientes ? ("DbFactura", "uuid") : ("DbFacturaProveedorDeXML", "UUID");

        foreach (int periodo in meses.Select(m => m.Year * 100 + m.Month).Distinct())
        {
            List<FilaSinube> filas = await ConsultarAsync(
                configuracion, $"SELECT {campo} FROM {entidad} WHERE empresa = '{empresa}' AND mes = {periodo}", cancelacion);

            foreach (FilaSinube fila in filas)
            {
                if (fila.Texto(campo) is { Length: > 0 } uuid)
                    uuids.Add(uuid.Trim());
            }
        }

        return uuids;
    }

    /// <summary>
    /// UUID de los complementos de pago de clientes de esos meses. SINUBE guarda cada XML de pago en
    /// DbRecepcionPagosXML ("Consulta de CFDI Complemento Recepción Pago", mes de emisión) con la serie con la que se
    /// subió; los depósitos (DbDeposito, mes de pago) casi nunca traen el UUID. Se juntan ambos.
    /// </summary>
    public async Task<HashSet<string>> UuidsDepositosAsync(
        SinubeConfiguracionDto configuracion, IEnumerable<DateTime> meses, CancellationToken cancelacion = default)
    {
        string empresa = configuracion.Empresa.Replace("'", "");
        var uuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (int periodo in meses.Select(m => m.Year * 100 + m.Month).Distinct())
        {
            foreach (string entidad in new[] { "DbRecepcionPagosXML", "DbDeposito" })
            {
                List<FilaSinube> filas = await ConsultarAsync(
                    configuracion, $"SELECT uuid FROM {entidad} WHERE empresa = '{empresa}' AND mes = {periodo}", cancelacion);

                foreach (FilaSinube fila in filas)
                {
                    if (fila.Texto("uuid") is { Length: > 0 } uuid)
                        uuids.Add(uuid.Trim());
                }
            }
        }

        return uuids;
    }

    /// <summary>
    /// Complementos de pago de clientes que SINUBE ya tiene (DbRecepcionPagosXML) con esas series, de cualquier mes.
    /// SINUBE rechaza un pago cuyo serie-folio ya ocupa otro, aunque el UUID sea distinto.
    /// </summary>
    public async Task<List<PagoSinube>> PagosClientesAsync(
        SinubeConfiguracionDto configuracion, IEnumerable<string> series, CancellationToken cancelacion = default)
    {
        string empresa = configuracion.Empresa.Replace("'", "");
        var pagos = new List<PagoSinube>();

        foreach (string serie in series.Select(s => s.Trim().ToUpperInvariant()).Where(s => s != "").Distinct())
        {
            List<FilaSinube> filas = await ConsultarAsync(configuracion,
                $"SELECT uuid, serieRecepcionPago, folioRecepcionPago FROM DbRecepcionPagosXML " +
                $"WHERE empresa = '{empresa}' AND serieRecepcionPago = '{serie.Replace("'", "")}'", cancelacion);

            foreach (FilaSinube fila in filas)
            {
                if (fila.Entero("folioRecepcionPago") is long folio)
                    pagos.Add(new PagoSinube((fila.Texto("uuid") ?? "").Trim().ToUpperInvariant(), serie, folio));
            }
        }

        return pagos;
    }

    /// <summary>
    /// Cliente en el catálogo de SINUBE (DbCliente) con sus direcciones (DbClienteDireccion: 1 fiscal, 2 genérica, 3 envío),
    /// o null si no está.
    /// </summary>
    public async Task<ClienteSinube?> ClienteAsync(
        SinubeConfiguracionDto configuracion, string rfc, CancellationToken cancelacion = default)
    {
        string empresa = configuracion.Empresa.Replace("'", "");
        List<FilaSinube> filas = await ConsultarAsync(configuracion,
            $"SELECT cliente, email, nombreComercial, codigoAuxiliar, referenciaBancaria FROM DbCliente WHERE empresa = '{empresa}' AND rfcCliente = '{rfc.Trim().ToUpperInvariant().Replace("'", "")}'",
            cancelacion);

        if (filas.Count == 0)
            return null;

        FilaSinube f = filas[0];
        // SINUBE separa varios correos con ";".
        string email = string.Join(", ", (f.Texto("email") ?? "")
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        var direcciones = new Dictionary<int, DireccionSinube>();
        if (long.TryParse(f.Texto("cliente"), out long numero))
        {
            foreach (FilaSinube d in await ConsultarAsync(configuracion,
                         $"SELECT * FROM DbClienteDireccion WHERE empresa = '{empresa}' AND cliente = {numero}", cancelacion))
            {
                if (int.TryParse(d.Texto("tipo"), out int tipo) && Direccion(d) is { Vacia: false } direccion)
                    direcciones[tipo] = direccion;
            }
        }

        return new ClienteSinube(email, T(f, "nombreComercial"), T(f, "codigoAuxiliar"), T(f, "referenciaBancaria"),
            direcciones.GetValueOrDefault(1) ?? direcciones.GetValueOrDefault(2), direcciones.GetValueOrDefault(3));
    }

    /// <summary>Dirección de la matriz o sucursal de la empresa en SINUBE (DbMatrizSucursal), o null.</summary>
    public async Task<DireccionSinube?> DireccionEmpresaAsync(SinubeConfiguracionDto configuracion, CancellationToken cancelacion = default)
    {
        string empresa = configuracion.Empresa.Replace("'", "");
        List<FilaSinube> filas = await ConsultarAsync(configuracion, $"SELECT * FROM DbMatrizSucursal WHERE empresa = '{empresa}'", cancelacion);
        FilaSinube? fila = filas.FirstOrDefault(f => string.Equals(T(f, "sucursal"), configuracion.Sucursal, StringComparison.OrdinalIgnoreCase))
                           ?? filas.FirstOrDefault();
        return fila is null ? null : Direccion(fila);
    }

    private static string T(FilaSinube f, string campo) => (f.Texto(campo) ?? "").Trim();

    private static DireccionSinube Direccion(FilaSinube d) => new(
        T(d, "calle"), T(d, "noExterior"), T(d, "noInterior"), T(d, "colonia"), T(d, "localidad"), T(d, "referencia"),
        T(d, "municipio"), T(d, "estado"), T(d, "pais"), T(d, "codigoPostal"));

    /// <summary>Tipo de reporte de SINUBE (DbReporte.tipoReporte) de los formatos de impresión de CFDI.</summary>
    public const int FormatoFactura = 31;

    /// <summary>Tipo de reporte de SINUBE de los formatos del complemento de pago.</summary>
    public const int FormatoPago = 32;

    /// <summary>
    /// Formatos de impresión de facturas y pagos de la empresa (DbReporte, los del diálogo "CFDI 3.3 Y 4.0" de SINUBE)
    /// con su plantilla HTML tal como está hoy.
    /// </summary>
    public async Task<List<FormatoImpresionSinube>> FormatosImpresionAsync(
        SinubeConfiguracionDto configuracion, CancellationToken cancelacion = default)
    {
        string empresa = configuracion.Empresa.Replace("'", "");
        List<FilaSinube> filas = await ConsultarAsync(configuracion,
            $"SELECT reporte, tipoReporte, plantillaHTML FROM DbReporte WHERE empresa = '{empresa}'", cancelacion);

        return filas
            .Select(f => new FormatoImpresionSinube(
                (f.Texto("reporte") ?? "").Trim(),
                int.TryParse(f.Texto("tipoReporte"), out int tipo) ? tipo : 0,
                f.Texto("plantillaHTML") ?? ""))
            .Where(f => f.Tipo is FormatoFactura or FormatoPago && f.Nombre != "" && f.Html != "")
            .OrderBy(f => f.Nombre, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Ejecuta un SELECT y regresa todas las filas (sigue el CURSOR hasta la última página).
    /// La consulta no debe incluir TAMPAG/CURSOR/NOADMINSINUBE: se agregan aquí.
    /// </summary>
    public async Task<List<FilaSinube>> ConsultarAsync(
        SinubeConfiguracionDto configuracion,
        string consulta,
        CancellationToken cancelacion = default)
    {
        if (SinubeService.FaltanDatos(configuracion, requierePassword: true) is string falta)
            throw new InvalidOperationException(falta);

        if (string.IsNullOrWhiteSpace(configuracion.Usuario))
            throw new InvalidOperationException("Captura el usuario de SINUBE (el del portal) en Importación a SINUBE → Acceso.");

        // getpost solo tiene producción y facturanube (ClsSiNubeGetPost: ambiente 2 / 1).
        string url = configuracion.Ambiente == SinubeAmbientes.PruebasFacturanube ? UrlPruebas : UrlProduccion;
        string password = sinube.Password(configuracion);
        HttpClient cliente = http.CreateClient(ClienteHttp);

        var filas = new List<FilaSinube>();
        string? cursor = null;

        do
        {
            string cns = $"{consulta} TAMPAG {TamanoPagina}{(cursor is null ? "" : " CURSOR " + cursor)} NOADMINSINUBE";
            string cuerpo =
                $"&tipo=3&emp={Escapar(configuracion.Empresa)}&suc={Escapar(configuracion.Sucursal)}" +
                $"&usu={Escapar(configuracion.Usuario)}&pas={Escapar(password)}&cns={Escapar(cns)}";

            string texto = await PaginaConReintentosAsync(cliente, url, cuerpo, cancelacion);
            cursor = LeerPagina(texto, filas);
        }
        while (cursor is not null);

        return filas;
    }

    /// <summary>Esperas entre intentos de una página: el datastore de SINUBE falla a ratos, sobre todo justo después de un envío.</summary>
    private static readonly TimeSpan[] EsperasReintento = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)];

    /// <summary>
    /// Pide una página; si SINUBE responde un error temporal ("Internal Datastore Error", HTTP 5xx o falla de red)
    /// o limita las peticiones (HTTP 429) la vuelve a pedir con el mismo cursor. Otros errores (usuario, consulta) se lanzan de inmediato.
    /// </summary>
    private static async Task<string> PaginaConReintentosAsync(
        HttpClient cliente, string url, string cuerpo, CancellationToken cancelacion)
    {
        for (int intento = 0; ; intento++)
        {
            bool reintentable = intento < EsperasReintento.Length;

            try
            {
                using HttpResponseMessage respuesta = await cliente.PostAsync(
                    url, new StringContent(cuerpo, Encoding.UTF8, "application/x-www-form-urlencoded"), cancelacion);

                string texto = await respuesta.Content.ReadAsStringAsync(cancelacion);

                if (texto.StartsWith("Error:", StringComparison.Ordinal))
                {
                    string mensaje = texto["Error:".Length..].Trim();

                    if (!(reintentable && ErrorTemporal(mensaje)))
                        throw new InvalidOperationException("SINUBE: " + mensaje);
                }
                else if (!respuesta.IsSuccessStatusCode)
                {
                    if (!(reintentable && ((int)respuesta.StatusCode >= 500 || (int)respuesta.StatusCode == 429)))
                        throw new InvalidOperationException($"SINUBE respondió HTTP {(int)respuesta.StatusCode}.");
                }
                else
                {
                    return texto;
                }
            }
            catch (Exception ex) when (reintentable && !cancelacion.IsCancellationRequested
                                       && ex is HttpRequestException or TaskCanceledException)
            {
            }

            await Task.Delay(EsperasReintento[intento], cancelacion);
        }
    }

    private static bool ErrorTemporal(string mensaje) =>
        mensaje.Contains("Datastore", StringComparison.OrdinalIgnoreCase)
        || mensaje.Contains("timeout", StringComparison.OrdinalIgnoreCase)
        || mensaje.Contains("Deadline", StringComparison.OrdinalIgnoreCase)
        || mensaje.Contains("Internal", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Agrega las filas de una página y regresa el cursor de la siguiente (null si es la última).
    /// Formato (ClsBlobReader): filas separadas por '¬'; la primera es
    /// "cantidad|cursor|campo1|tipo1|campo2|tipo2…" y las demás traen los valores separados por '|'.
    /// </summary>
    internal static string? LeerPagina(string texto, List<FilaSinube> filas)
    {
        string[] renglones = texto.Trim().Split(SeparadorFilas);
        string[] encabezado = renglones[0].Split('|');

        if (encabezado.Length < 2)
            throw new InvalidOperationException("SINUBE devolvió una respuesta con formato desconocido.");

        var campos = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        for (int i = 2; i + 1 < encabezado.Length; i += 2)
            campos[encabezado[i]] = (i - 2) / 2;

        foreach (string renglon in renglones.Skip(1))
        {
            if (renglon.Length > 0)
                filas.Add(new FilaSinube(campos, renglon.Split('|')));
        }

        // Sin filas en la página no hay más que pedir aunque venga un cursor.
        string cursor = encabezado[1];
        return cursor == Nulo || string.IsNullOrWhiteSpace(cursor) || renglones.Length == 1 ? null : cursor;
    }

    internal static string? Decodificar(string valor)
    {
        if (valor == Nulo)
            return null;

        foreach ((string escape, string real) in Escapes)
            valor = valor.Replace(escape, real);

        return valor;
    }

    // Igual que ClsSiNubeGetPost.sustituirEscapes: solo '&' rompe el form-urlencoded de SINUBE.
    private static string Escapar(string? valor) => (valor ?? "").Replace("&", "%26");
}

/// <summary>Dirección de SINUBE (cliente o matriz/sucursal de la empresa).</summary>
public sealed record DireccionSinube(
    string Calle, string NoExterior, string NoInterior, string Colonia, string Localidad, string Referencia,
    string Municipio, string Estado, string Pais, string CodigoPostal)
{
    public bool Vacia => Calle == "" && Colonia == "" && CodigoPostal == "" && Municipio == "";
}

/// <summary>Datos del cliente en SINUBE que usan los correos y los formatos de impresión.</summary>
public sealed record ClienteSinube(
    string Email, string NombreComercial, string CodigoAux, string RefBancaria, DireccionSinube? Fiscal, DireccionSinube? Envio);

/// <summary>Formato de impresión de SINUBE (DbReporte): nombre, tipo (31 factura, 32 pago) y plantilla HTML con variables #…#.</summary>
public sealed record FormatoImpresionSinube(string Nombre, int Tipo, string Html);

/// <summary>Complemento de pago registrado en SINUBE (DbRecepcionPagosXML).</summary>
public sealed record PagoSinube(string Uuid, string Serie, long Folio)
{
    public string Llave => SerieFolio(Serie, Folio.ToString());

    /// <summary>"SERIE|FOLIO" en mayúsculas y sin ceros a la izquierda en el folio numérico.</summary>
    public static string SerieFolio(string? serie, string? folio)
    {
        string f = (folio ?? "").Trim();
        return $"{(serie ?? "").Trim().ToUpperInvariant()}|{(long.TryParse(f, out long n) ? n.ToString() : f.ToUpperInvariant())}";
    }
}

/// <summary>Una fila de una consulta a SINUBE; los valores se leen por nombre de campo.</summary>
public sealed class FilaSinube(IReadOnlyDictionary<string, int> campos, string[] valores)
{
    public string? Texto(string campo) =>
        campos.TryGetValue(campo, out int i) && i < valores.Length ? SinubeDatosService.Decodificar(valores[i]) : null;

    public long? Entero(string campo) =>
        long.TryParse(Texto(campo), out long n) ? n : null;

    public decimal? Decimal(string campo) =>
        decimal.TryParse(Texto(campo), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out decimal d) ? d : null;

    public bool Booleano(string campo) =>
        string.Equals(Texto(campo), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Las fechas vienen en milisegundos desde 1970 (UTC); se regresan en hora local.</summary>
    public DateTime? Fecha(string campo) =>
        Entero(campo) is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime : null;
}
