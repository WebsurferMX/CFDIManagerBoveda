using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CFDIManager.Web.Services.Sat;
using CFDIParser.Models;
using CFDIParser.Services;
using HtmlAgilityPack;
using Microsoft.AspNetCore.DataProtection;

namespace CFDIManager.Web.Services.AdministracionXml;

/// <summary>Contraseña de NominaX (nominax_cuenta.password).</summary>
public class NominaXPasswordProtector(IDataProtectionProvider proveedor) : ProtectorConPrefijo(
    proveedor,
    "CFDIManager.NominaX",
    "No se pudo leer la contraseña de NominaX (cambiaron las llaves de cifrado). Captúrala de nuevo en Trabajadores → NominaX.");

/// <summary>Lo que se muestra y se edita en Trabajadores → NominaX.</summary>
public sealed record ConfiguracionNominaX(string Usuario, bool TienePassword, string NombreEmpresa);

/// <summary>
/// Descarga el reporte "Datos Generales del Empleado" de NominaX (login.nominax.com, ASP.NET WebForms + Telerik)
/// e importa el CSV. Recorrido observado en los HAR del 10/12/2026: login → panel del despacho → renglón de la
/// empresa → menú Reportes → reporte → ReporteExecute → ReporteExportToFile → Descargar.
/// La empresa y el reporte se eligen por nombre, no por posición; si no se encuentran, no se importa nada.
/// </summary>
public class NominaXService
{
    private const string Base = "https://login.nominax.com/login/";
    private const string NombreReporte = "Datos Generales del Empleado";

    private readonly PostgreSqlRepository _repo;
    private readonly NominaXPasswordProtector _protector;
    private readonly EmpleadosNominaService _empleados;
    private readonly ILogger<NominaXService> _logger;

    public NominaXService(
        PostgreSqlRepository repo,
        NominaXPasswordProtector protector,
        EmpleadosNominaService empleados,
        ILogger<NominaXService> logger)
    {
        _repo = repo;
        _protector = protector;
        _empleados = empleados;
        _logger = logger;
    }

    /// <summary>Si la empresa está marcada como que usa NominaX (Empresas → Acceso NOMINAX).</summary>
    public bool UsaNominaX(long empresaId) => _repo.ObtenerUsoSistemas(empresaId).NominaX;

    /// <summary>Cuenta guardada y el nombre capturado para la empresa ("" si se busca con su nombre corto y razón social).</summary>
    public ConfiguracionNominaX ObtenerConfiguracion(string rfcPatron)
    {
        NominaXCuentaDto? cuenta = _repo.ObtenerCuentaNominaX();
        string nombre = _repo.ObtenerNombreEmpresaNominaX(rfcPatron) ?? "";
        return new ConfiguracionNominaX(cuenta?.Usuario ?? "", !string.IsNullOrEmpty(cuenta?.Password), nombre);
    }

    /// <summary>
    /// Guarda la cuenta y el nombre de la empresa; con <paramref name="nuevaPassword"/> vacía se conserva la anterior y
    /// con <paramref name="nombreEmpresa"/> vacío se borra (se vuelve a buscar con el nombre corto y la razón social).
    /// </summary>
    public void GuardarConfiguracion(string usuario, string? nuevaPassword, string rfcPatron, string nombreEmpresa)
    {
        NominaXCuentaDto cuenta = _repo.ObtenerCuentaNominaX() ?? new NominaXCuentaDto();
        cuenta.Usuario = usuario.Trim();
        if (!string.IsNullOrEmpty(nuevaPassword))
            cuenta.Password = _protector.Cifrar(nuevaPassword)!;
        _repo.GuardarCuentaNominaX(cuenta);

        if (string.IsNullOrWhiteSpace(nombreEmpresa))
            _repo.BorrarNombreEmpresaNominaX(rfcPatron);
        else
            _repo.GuardarNombreEmpresaNominaX(rfcPatron, nombreEmpresa);
    }

    /// <summary>Nombres con que se busca la empresa en NominaX: el capturado; si no hay, el nombre corto y la razón social.</summary>
    private List<string> Nombres(string rfcPatron, string nombreCorto, string razonSocial)
    {
        if (_repo.ObtenerNombreEmpresaNominaX(rfcPatron) is { Length: > 0 } capturado)
            return [capturado];
        return new[] { nombreCorto, razonSocial }.Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
    }

    /// <summary>Prueba los nombres en orden; el primero que aparece en el panel gana.</summary>
    private static List<EmpresaPanel> Buscar(List<EmpresaPanel> todas, List<string> nombres, string rfc, Sesion sesion)
    {
        if (nombres.Count == 0)
            throw new InvalidOperationException("La empresa no tiene nombre corto ni razón social para buscarla en NominaX.");

        for (int i = 0; i < nombres.Count - 1; i++)
        {
            try { return Coincidencias(todas, nombres[i], rfc, sesion, guardarDiagnostico: false); }
            catch (InvalidOperationException) { }
        }
        return Coincidencias(todas, nombres[^1], rfc, sesion);
    }

    /// <summary>
    /// Entra a NominaX, descarga el catálogo de la empresa y lo importa. Si la empresa también existe con sufijo
    /// (p. ej. "[ASIMILADOS]"), descarga e importa las dos al mismo RFC patrón, cada una con su propia sesión.
    /// </summary>
    public Task<ImportacionEmpleadosNomina> DescargarEImportar(
        long empresaId, string rfcPatron, string nombreCorto, string razonSocial, CancellationToken ct = default) =>
        Bitacora.RegistrarAsync(TipoMovimiento.Entrada, "NominaX", "Descargar trabajadores de NominaX", empresaId,
            () => DescargarEImportarSinBitacora(empresaId, rfcPatron, nombreCorto, razonSocial, ct));

    private async Task<ImportacionEmpleadosNomina> DescargarEImportarSinBitacora(long empresaId, string rfcPatron, string nombreCorto, string razonSocial, CancellationToken ct)
    {
        if (!_repo.ObtenerUsoSistemas(empresaId).NominaX)
            throw new InvalidOperationException("Esta empresa está marcada como que no usa NominaX. Cámbialo en Empresas → Acceso NOMINAX.");

        var (usuario, password) = Cuenta();
        List<string> nombres = Nombres(rfcPatron, nombreCorto, razonSocial);

        List<EmpresaPanel> empresas;
        using (var lista = new Sesion(_logger))
        {
            await lista.Entrar(usuario, password, ct);
            empresas = Buscar(await lista.TodasLasEmpresas(ct), nombres, rfcPatron, lista);
        }

        // Primero descarga todas, cada una en su propia sesión; si una falla, no se importa ninguna.
        var archivos = new List<(string Empresa, byte[] Csv)>();
        foreach (EmpresaPanel e in empresas)
        {
            using var sesion = new Sesion(_logger);
            await sesion.Entrar(usuario, password, ct);
            string empresaNominaX = await sesion.AbrirEmpresa(e, ct);
            byte[] csv = await sesion.DescargarReporte(ct);
            _logger.LogInformation("NominaX: {Bytes} bytes de {Reporte} de {Empresa} para {Rfc}.", csv.Length, NombreReporte, empresaNominaX, rfcPatron);
            archivos.Add((empresaNominaX, csv));
        }

        var resultados = new List<ImportacionEmpleadosNomina>();
        foreach (var (empresa, csv) in archivos)
            resultados.Add(await Task.Run(() => _empleados.Importar(empresaId, rfcPatron, csv, empresa, EmpleadosNominaService.OrigenNominaX), ct));

        return new ImportacionEmpleadosNomina(
            resultados.Sum(r => r.Empleados),
            resultados.Sum(r => r.ConSalarioDiario),
            resultados.Sum(r => r.ConRecibos),
            string.Join(" + ", archivos.Select(a => a.Empresa)));
    }

    /// <summary>Entra a NominaX y lee el panel del despacho: cuántas empresas y páginas, y dónde está la empresa configurada.</summary>
    public async Task<(bool Ok, string Mensaje)> ProbarAcceso(string rfcPatron, string nombreCorto, string razonSocial, CancellationToken ct = default)
    {
        try
        {
            var (usuario, password) = Cuenta();
            List<string> nombres = Nombres(rfcPatron, nombreCorto, razonSocial);

            using var sesion = new Sesion(_logger);
            await sesion.Entrar(usuario, password, ct);
            List<EmpresaPanel> todas = await sesion.TodasLasEmpresas(ct);
            int paginas = todas.Max(e => e.Pagina) + 1;
            string resumen = $"Acceso correcto: {todas.Count:N0} empresas en {paginas} página(s) del panel de NominaX.";

            try
            {
                List<EmpresaPanel> propias = Buscar(todas, nombres, rfcPatron, sesion);
                return (true, resumen + " " + string.Join("; ", propias.Select(p => $"«{p.Texto}» en la página {p.Pagina + 1}")));
            }
            catch (InvalidOperationException ex)
            {
                return (false, resumen + " " + ex.Message);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, ex.Message);
        }
    }

    private (string Usuario, string Password) Cuenta()
    {
        NominaXCuentaDto? cuenta = _repo.ObtenerCuentaNominaX();
        if (cuenta is null || cuenta.Usuario == "" || cuenta.Password == "")
            throw new InvalidOperationException("Falta capturar el usuario y la contraseña de NominaX (Empresas → Acceso NOMINAX).");
        return (cuenta.Usuario, _protector.Descifrar(cuenta.Password) ?? "");
    }

    /// <summary>
    /// Empresas del panel que corresponden a <paramref name="nombre"/> (o al RFC). Varias solo si son la misma empresa
    /// con un sufijo entre corchetes, p. ej. "EMPRESA" y "EMPRESA [ASIMILADOS]".
    /// </summary>
    private static List<EmpresaPanel> Coincidencias(List<EmpresaPanel> todas, string nombre, string rfc, Sesion sesion, bool guardarDiagnostico = true)
    {
        // Primero las iguales sin régimen capital ("EMPRESA" y "EMPRESA [ASIMILADOS]"); si no hay, las que contienen el nombre.
        string buscado = EmpleadosNominaService.SinRegimen(nombre);
        var exactas = todas.Where(r => EmpleadosNominaService.SinRegimen(SinSufijo(r.Texto)) == buscado).ToList();
        var coincidencias = (exactas.Count > 0 ? exactas : todas
                .Where(r => EmpleadosNominaService.MismaEmpresa(r.Texto, nombre)
                    || EmpleadosNominaService.SoloLetras(r.Texto).Contains(EmpleadosNominaService.SoloLetras(rfc))))
            .GroupBy(r => r.Texto)
            .Select(g => g.First())
            .ToList();

        if (coincidencias.Count == 0)
        {
            string? archivo = guardarDiagnostico ? sesion.GuardarDiagnosticoPanel() : null;
            int paginas = todas.Count == 0 ? 0 : todas.Max(e => e.Pagina) + 1;
            throw new InvalidOperationException(
                $"No encontré «{nombre}» en las {todas.Count} empresas ({paginas} página(s)) del panel de NominaX. Corrige el nombre en Empresas → Acceso NOMINAX."
                + (paginas <= 1 && archivo is not null ? $" Página guardada en {archivo}." : ""));
        }

        if (coincidencias.Select(t => EmpleadosNominaService.SinRegimen(SinSufijo(t.Texto))).Distinct().Count() > 1)
            throw new InvalidOperationException(
                $"«{nombre}» coincide con {coincidencias.Count} empresas distintas de NominaX; escribe el nombre completo. Empresas: {string.Join("; ", coincidencias.Select(c => c.Texto))}");

        return coincidencias;
    }

    private static string SinSufijo(string texto) => Regex.Replace(texto, @"\s*\[[^\]]*\]\s*$", "");

    /// <summary>Renglón del panel del despacho: página (desde 0), índice en la página, postback que abre la empresa y su texto.</summary>
    private sealed record EmpresaPanel(int Pagina, int Indice, string Destino, string Texto);

    // ───────────── Sesión con NominaX ─────────────

    private sealed class Sesion : IDisposable
    {
        private readonly HttpClient _http;
        private readonly ILogger _logger;

        /// <summary>Campos del formulario de la página actual, como los mandaría el navegador.</summary>
        private readonly Dictionary<string, string> _campos = new(StringComparer.Ordinal);
        private Uri _pagina = new(Base);
        private string _html = "";

        public Sesion(ILogger logger)
        {
            _logger = logger;
            var handler = new HttpClientHandler
            {
                CookieContainer = new CookieContainer(),
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.All
            };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36");
            _http.DefaultRequestHeaders.AcceptLanguage.ParseAdd("es-MX,es;q=0.9");
        }

        public void Dispose() => _http.Dispose();

        public async Task Entrar(string usuario, string password, CancellationToken ct)
        {
            await Cargar(new Uri(Base), ct);
            if (!_campos.ContainsKey("txtUser"))
                throw new InvalidOperationException("La página de entrada de NominaX cambió: no se encontró el campo de usuario.");

            _campos.Remove("cbRecordarUsuario");
            await Enviar(new Dictionary<string, string>
            {
                ["txtUser"] = usuario,
                ["txtPassword"] = password,
                ["btnLogin"] = "Entrar"
            }, ct);

            if (!_pagina.AbsolutePath.Contains("ShellDespachos", StringComparison.OrdinalIgnoreCase))
            {
                string aviso = Texto(_html, "//*[contains(@id,'lblError') or contains(@id,'lblMensaje') or contains(@class,'error')]");
                throw new InvalidOperationException("NominaX no aceptó el usuario o la contraseña"
                    + (aviso != "" ? $": {aviso}" : "."));
            }
        }

        /// <summary>HTML con la lista de empresas: la página completa o, después de paginar, los paneles que devolvió NominaX.</summary>
        private string _panel = "";

        /// <summary>Todas las empresas del panel del despacho, recorriendo sus páginas con el botón Siguiente.</summary>
        public async Task<List<EmpresaPanel>> TodasLasEmpresas(CancellationToken ct)
        {
            _panel = _html;
            var todas = new List<EmpresaPanel>();
            var vistas = new HashSet<string>();

            for (int pagina = 0; pagina < 100; pagina++)
            {
                var renglones = RenglonesEmpresas(_panel);
                if (renglones.Count == 0)
                {
                    if (pagina > 0)
                        break;
                    string? archivo = GuardarDiagnosticoPanel();
                    throw new InvalidOperationException("No se encontró la lista de empresas en el panel del despacho de NominaX."
                        + (archivo is not null ? $" Página guardada en {archivo}." : ""));
                }

                // Si "Siguiente" ya no avanza (última página), NominaX devuelve la misma.
                if (!vistas.Add(string.Join("|", renglones.Select(r => r.Texto))))
                    break;

                todas.AddRange(renglones.Select(r => new EmpresaPanel(pagina, r.Indice, r.Destino, r.Texto)));
                if (!await SiguientePagina(ct))
                    break;
            }

            _logger.LogInformation("NominaX: {Empresas} empresas en el panel del despacho.", todas.Count);
            return todas;
        }

        /// <summary>Entra a la empresa del panel (va a su página y la busca por su texto exacto). Devuelve el nombre que muestra NominaX.</summary>
        public async Task<string> AbrirEmpresa(EmpresaPanel e, CancellationToken ct)
        {
            _panel = _html;
            for (int i = 0; i < e.Pagina; i++)
                if (!await SiguientePagina(ct))
                    throw new InvalidOperationException($"NominaX no avanzó a la página {e.Pagina + 1} del panel del despacho.");

            var renglon = RenglonesEmpresas(_panel).Where(r => r.Texto == e.Texto).ToList();
            if (renglon.Count != 1)
                throw new InvalidOperationException($"No encontré «{e.Texto}» en la página {e.Pagina + 1} del panel de NominaX.");

            var (indiceRenglon, destino, _) = renglon[0];
            _campos["pnlCon__grid_ClientState"] = ClientStateGrid(indiceRenglon);
            Delta delta = await EnviarAsincrono("conPanel", destino, "", ct);

            await Cargar(delta.Redireccion is { } url ? new Uri(_pagina, url) : new Uri(Base + "Shell.aspx"), ct);
            string empresa = _campos.GetValueOrDefault("hddEmpresa") ?? "";
            if (empresa == "" || !_pagina.AbsolutePath.EndsWith("Shell.aspx", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"NominaX no abrió «{e.Texto}».");
            // El renglón puede traer numeración ("1.- EMPRESA"); el sufijo [ASIMILADOS] debe coincidir.
            if (!EmpleadosNominaService.SoloLetras(e.Texto).EndsWith(EmpleadosNominaService.SoloLetras(empresa), StringComparison.Ordinal))
                throw new InvalidOperationException($"NominaX abrió «{empresa}» en lugar de «{e.Texto}».");

            return empresa;
        }

        /// <summary>
        /// Avanza una página. NominaX usa el paginador numérico de Telerik (rgNumPart: 1…8 y "…" para el siguiente
        /// grupo): se sigue el enlace que va después de la página actual (rgCurrentPage). Si no hay, el botón
        /// rgPageNext. False en la última página.
        /// </summary>
        private async Task<bool> SiguientePagina(CancellationToken ct)
        {
            var doc = Documento(_panel);
            var numeros = doc.DocumentNode.SelectNodes("//div[contains(@class,'rgNumPart')]/a")?.ToList();
            if (numeros is { Count: > 0 })
            {
                int actual = numeros.FindIndex(a => a.GetAttributeValue("class", "").Contains("rgCurrentPage"));
                if (actual < 0 || actual + 1 >= numeros.Count)
                    return false;

                Match enlace = Regex.Match(WebUtility.HtmlDecode(numeros[actual + 1].GetAttributeValue("href", "")), @"__doPostBack\('([^']+)','([^']*)'\)");
                if (!enlace.Success)
                    return false;

                Delta paginado = await EnviarAsincrono("conPanel", enlace.Groups[1].Value, enlace.Groups[2].Value, ct);
                if (paginado.Paneles.Count == 0)
                    return false;
                _panel = string.Join("\n", paginado.Paneles);
                return true;
            }

            HtmlNode? siguiente = doc.DocumentNode.SelectSingleNode("//*[contains(@class,'rgPageNext')]");
            if (siguiente is null || siguiente.Attributes["disabled"] is not null
                || siguiente.GetAttributeValue("onclick", "").Contains("return false", StringComparison.OrdinalIgnoreCase))
                return false;

            Delta delta;
            string fuente = WebUtility.HtmlDecode(siguiente.OuterHtml);
            Match postback = Regex.Match(fuente, @"__doPostBack\('([^']+)','([^']*)'\)");
            if (siguiente.Name is "input" or "button" && siguiente.GetAttributeValue("name", "") is { Length: > 0 } nombre && !postback.Success)
                delta = await EnviarAsincrono("conPanel", nombre, "", ct, boton: (nombre, WebUtility.HtmlDecode(siguiente.GetAttributeValue("value", " "))));
            else if (postback.Success)
                delta = await EnviarAsincrono("conPanel", postback.Groups[1].Value, postback.Groups[2].Value, ct);
            else
                return false;

            if (delta.Paneles.Count == 0)
                return false;
            _panel = string.Join("\n", delta.Paneles);
            return true;
        }

        public string? GuardarDiagnosticoPanel() => GuardarDiagnostico("despachos", _html);

        /// <summary>Menú Reportes → "Datos Generales del Empleado" → descarga del CSV.</summary>
        public async Task<byte[]> DescargarReporte(CancellationToken ct)
        {
            string itemMenu = ItemMenu("Reportes") ?? "0:9";
            _campos["Menu_ClientState"] = $"{{\"expandedItems\":[\"0\"],\"logEntries\":[],\"selectedItems\":[\"{itemMenu}\"]}}";
            Delta menu = await EnviarAsincrono("MenuPanel", "Menu", itemMenu, ct);

            var doc = Documento(string.Join("", menu.Paneles));
            int? indiceReporte = null;
            var nombres = new List<string>();
            foreach (HtmlNode tr in doc.DocumentNode.SelectNodes("//tr[contains(@id,'gridReportes_ctl00__')]") ?? Enumerable.Empty<HtmlNode>())
            {
                string texto = Limpiar(tr.InnerText);
                nombres.Add(texto);
                if (indiceReporte is null && EmpleadosNominaService.SoloLetras(texto).Contains(EmpleadosNominaService.SoloLetras(NombreReporte))
                    && int.TryParse(tr.Id[(tr.Id.LastIndexOf("__", StringComparison.Ordinal) + 2)..], out int i))
                    indiceReporte = i;
            }

            if (indiceReporte is null)
                GuardarDiagnostico("reportes", string.Join("\n<!-- panel -->\n", menu.Paneles));
            if (indiceReporte is null)
                throw new InvalidOperationException($"No se encontró el reporte «{NombreReporte}» en NominaX."
                    + (nombres.Count > 0 ? $" Reportes listados: {string.Join("; ", nombres.Take(30))}" : " El menú Reportes no mostró la lista."));

            _campos["pnlCon__gridReportes_ClientState"] = ClientStateGrid(indiceReporte.Value);
            await EnviarAsincrono("conPanel", "pnlCon_$gridReportes$ctl00$ctl02$ctl00$ctl01", "", ct);

            string aleatorio = Random.Shared.NextDouble().ToString(System.Globalization.CultureInfo.InvariantCulture);
            using (HttpResponseMessage r = await _http.GetAsync(Base + "Paginas/Reporteador/ReporteExecute.aspx?rwndrnd=" + aleatorio, ct))
                r.EnsureSuccessStatusCode();

            await Cargar(new Uri(Base + "Paginas/Reporteador/ReporteExportToFile.aspx"), ct);
            if (!_campos.ContainsKey("__EVENTVALIDATION"))
                throw new InvalidOperationException("NominaX no generó el reporte para descargar.");

            var formulario = new Dictionary<string, string>(_campos) { ["ctl00$Contenedor$btnDownload"] = "Descargar" };
            using HttpResponseMessage descarga = await _http.PostAsync(_pagina, new FormUrlEncodedContent(formulario), ct);
            descarga.EnsureSuccessStatusCode();

            string? archivo = descarga.Content.Headers.ContentDisposition?.FileName?.Trim('"');
            byte[] bytes = await descarga.Content.ReadAsByteArrayAsync(ct);
            if (archivo is null || !archivo.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("NominaX no entregó el archivo CSV del reporte.");

            try
            {
                // Cierra la ventana del reporte, como el botón Cerrar.
                var cerrar = new Dictionary<string, string>(_campos) { ["ctl00$Contenedor$btnClose"] = "Cerrar" };
                using HttpResponseMessage _ = await _http.PostAsync(_pagina, new FormUrlEncodedContent(cerrar), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogDebug(ex, "NominaX: no se pudo cerrar la ventana del reporte.");
            }

            return bytes;
        }

        // ───────────── Formularios WebForms ─────────────

        private async Task Cargar(Uri url, CancellationToken ct)
        {
            using HttpResponseMessage r = await _http.GetAsync(url, ct);
            r.EnsureSuccessStatusCode();
            _pagina = r.RequestMessage?.RequestUri ?? url;
            _html = await r.Content.ReadAsStringAsync(ct);
            _campos.Clear();
            LeerCampos(_html);
        }

        /// <summary>Postback completo (envía el formulario como el botón de la página).</summary>
        private async Task Enviar(Dictionary<string, string> extras, CancellationToken ct)
        {
            var formulario = new Dictionary<string, string>(_campos);
            foreach (var (k, v) in extras)
                formulario[k] = v;

            using HttpResponseMessage r = await _http.PostAsync(_pagina, new FormUrlEncodedContent(formulario), ct);
            r.EnsureSuccessStatusCode();
            _pagina = r.RequestMessage?.RequestUri ?? _pagina;
            _html = await r.Content.ReadAsStringAsync(ct);
            _campos.Clear();
            LeerCampos(_html);
        }

        /// <summary>Postback asíncrono de ASP.NET AJAX / RadAjaxManager (respuesta en formato delta).</summary>
        /// <remarks>Con <paramref name="boton"/> el evento lo dispara un botón submit: va con su valor y __EVENTTARGET vacío.</remarks>
        private async Task<Delta> EnviarAsincrono(string panel, string destino, string argumento, CancellationToken ct,
            (string Nombre, string Valor)? boton = null)
        {
            var formulario = new Dictionary<string, string>(_campos)
            {
                ["RadScriptManager1"] = $"{panel}|{destino}",
                ["__EVENTTARGET"] = boton is null ? destino : "",
                ["__EVENTARGUMENT"] = argumento,
                ["__ASYNCPOST"] = "true",
                ["RadAJAXControlID"] = "ajxMng"
            };
            if (boton is { } b)
                formulario[b.Nombre] = b.Valor;

            using var solicitud = new HttpRequestMessage(HttpMethod.Post, _pagina) { Content = new FormUrlEncodedContent(formulario) };
            solicitud.Headers.Add("X-MicrosoftAjax", "Delta=true");
            solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");
            solicitud.Headers.Referrer = _pagina;

            using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
            r.EnsureSuccessStatusCode();
            Delta delta = Delta.Leer(await r.Content.ReadAsStringAsync(ct));

            if (delta.Error is { } error)
                throw new InvalidOperationException($"NominaX respondió con un error: {error}");

            foreach (var (id, valor) in delta.Ocultos)
                _campos[id] = valor;
            foreach (string html in delta.Paneles)
                LeerCampos(html);

            _logger.LogDebug("NominaX: postback {Destino} → {Paneles} paneles.", destino, delta.Paneles.Count);
            return delta;
        }

        /// <summary>Lee inputs (hidden, text, checkbox/radio marcados), selects y textareas, como los envía el navegador.</summary>
        private void LeerCampos(string html)
        {
            var doc = Documento(html);
            foreach (HtmlNode n in doc.DocumentNode.SelectNodes("//input[@name]") ?? Enumerable.Empty<HtmlNode>())
            {
                if (n.Attributes["disabled"] is not null)
                    continue;
                string tipo = n.GetAttributeValue("type", "text").ToLowerInvariant();
                if (tipo is "submit" or "button" or "image" or "reset" or "file")
                    continue;
                if (tipo is "checkbox" or "radio" && n.Attributes["checked"] is null)
                    continue;
                _campos[n.GetAttributeValue("name", "")] = WebUtility.HtmlDecode(n.GetAttributeValue("value", tipo is "checkbox" or "radio" ? "on" : ""));
            }

            foreach (HtmlNode n in doc.DocumentNode.SelectNodes("//textarea[@name]") ?? Enumerable.Empty<HtmlNode>())
                _campos[n.GetAttributeValue("name", "")] = WebUtility.HtmlDecode(n.InnerText);

            foreach (HtmlNode s in doc.DocumentNode.SelectNodes("//select[@name]") ?? Enumerable.Empty<HtmlNode>())
            {
                HtmlNode? opcion = s.SelectSingleNode(".//option[@selected]") ?? s.SelectSingleNode(".//option");
                if (opcion is not null)
                    _campos[s.GetAttributeValue("name", "")] = WebUtility.HtmlDecode(opcion.GetAttributeValue("value", Limpiar(opcion.InnerText)));
            }
        }

        /// <summary>Índice jerárquico ("0:9") del elemento del menú principal con ese texto.</summary>
        private string? ItemMenu(string texto)
        {
            var doc = Documento(_html);
            HtmlNode? raiz = doc.DocumentNode.SelectSingleNode("//div[@id='Menu']//ul[contains(@class,'rmRootGroup')]");
            if (raiz is null)
                return null;

            var primeros = raiz.SelectNodes("./li") ?? Enumerable.Empty<HtmlNode>();
            int i = 0;
            foreach (HtmlNode li in primeros)
            {
                var hijos = li.SelectNodes("./div/ul/li|./ul/li") ?? Enumerable.Empty<HtmlNode>();
                int j = 0;
                foreach (HtmlNode hijo in hijos)
                {
                    HtmlNode? etiqueta = hijo.SelectSingleNode("./a//span[contains(@class,'rmText')]") ?? hijo.SelectSingleNode("./a");
                    if (etiqueta is not null && Limpiar(etiqueta.InnerText).Equals(texto, StringComparison.OrdinalIgnoreCase))
                        return $"{i}:{j}";
                    j++;
                }
                i++;
            }
            return null;
        }

        /// <summary>
        /// Renglones del panel del despacho: cada elemento que dispara un btnLigaCliente, con el texto de su renglón.
        /// El índice del renglón sale del ctlNN de Telerik (ctl04 es el primero, de dos en dos).
        /// </summary>
        private static List<(int Indice, string Destino, string Texto)> RenglonesEmpresas(string html)
        {
            var doc = Documento(html);
            var renglones = new List<(int, string, string)>();
            var vistos = new HashSet<string>();
            var nodos = doc.DocumentNode.SelectNodes(
                "//*[contains(@href,'btnLigaCliente') or contains(@onclick,'btnLigaCliente') or contains(@name,'btnLigaCliente') or contains(@id,'btnLigaCliente')]");

            foreach (HtmlNode n in nodos ?? Enumerable.Empty<HtmlNode>())
            {
                string fuente = WebUtility.HtmlDecode(n.OuterHtml);
                Match m = Regex.Match(fuente, @"([A-Za-z0-9_]+\$)+ctl(\d+)\$btnLigaCliente");
                string destino;
                int ctl;
                if (m.Success)
                {
                    destino = m.Value;
                    ctl = int.Parse(m.Groups[2].Value);
                }
                else
                {
                    Match id = Regex.Match(fuente, @"(\w+?)_ctl00_ctl(\d+)_btnLigaCliente");
                    if (!id.Success)
                        continue;
                    ctl = int.Parse(id.Groups[2].Value);
                    destino = id.Groups[1].Value.Replace("__", "_$") + $"$ctl00$ctl{ctl:00}$btnLigaCliente";
                }

                if (!vistos.Add(destino))
                    continue;

                HtmlNode? tr = n.AncestorsAndSelf("tr").FirstOrDefault();
                string texto = Limpiar(tr?.InnerText ?? n.InnerText);
                if (texto == "")
                    texto = Limpiar(n.GetAttributeValue("title", n.GetAttributeValue("value", "")));
                renglones.Add((Math.Max(0, (ctl - 4) / 2), destino, texto));
            }

            return renglones;
        }

        /// <summary>Guarda la página que no se pudo leer en Storage\Diagnostico\NominaX para revisarla.</summary>
        private string? GuardarDiagnostico(string paso, string html)
        {
            try
            {
                string carpeta = CarpetaStorage.Ruta("Diagnostico", "NominaX");
                Directory.CreateDirectory(carpeta);
                string archivo = Path.Combine(carpeta, $"{paso}-{DateTime.Now:yyyyMMdd-HHmmss}.html");
                File.WriteAllText(archivo, $"<!-- {_pagina} -->\n{html}", Encoding.UTF8);
                return archivo;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "NominaX: no se pudo guardar el diagnóstico de {Paso}.", paso);
                return null;
            }
        }

        private static string ClientStateGrid(int indice) =>
            $"{{\"selectedIndexes\":[\"{indice}\"],\"selectedCellsIndexes\":[],\"unselectableItemsIndexes\":[],\"reorderedColumns\":[],"
            + "\"expandedItems\":[],\"expandedGroupItems\":[],\"expandedFilterItems\":[],\"deletedItems\":[],\"hidedColumns\":[],"
            + "\"showedColumns\":[],\"groupColsState\":{},\"hierarchyState\":{},\"popUpLocations\":{},\"draggedItemsIndexes\":[]}";

        private static HtmlDocument Documento(string html)
        {
            var doc = new HtmlDocument();
            doc.LoadHtml(html);
            return doc;
        }

        private static string Texto(string html, string xpath) =>
            Documento(html).DocumentNode.SelectSingleNode(xpath) is { } n ? Limpiar(n.InnerText) : "";

        private static string Limpiar(string s) => Regex.Replace(WebUtility.HtmlDecode(s), @"\s+", " ").Trim();
    }

    /// <summary>Respuesta delta de ASP.NET AJAX: "largo|tipo|id|contenido|" repetido.</summary>
    private sealed class Delta
    {
        public List<string> Paneles { get; } = [];
        public Dictionary<string, string> Ocultos { get; } = new(StringComparer.Ordinal);
        public string? Redireccion { get; private set; }
        public string? Error { get; private set; }

        public static Delta Leer(string texto)
        {
            var d = new Delta();
            int i = 0;
            while (i < texto.Length)
            {
                int a = texto.IndexOf('|', i);
                if (a < 0 || !int.TryParse(texto.AsSpan(i, a - i), out int largo))
                    break;
                int b = texto.IndexOf('|', a + 1);
                int c = b < 0 ? -1 : texto.IndexOf('|', b + 1);
                if (c < 0 || c + 1 + largo > texto.Length)
                    break;

                string tipo = texto[(a + 1)..b];
                string id = texto[(b + 1)..c];
                string contenido = texto.Substring(c + 1, largo);
                i = c + 1 + largo + 1;

                switch (tipo)
                {
                    case "updatePanel": d.Paneles.Add(contenido); break;
                    case "hiddenField": d.Ocultos[id] = contenido; break;
                    case "pageRedirect": d.Redireccion = WebUtility.UrlDecode(contenido); break;
                    case "error": d.Error = contenido; break;
                }
            }

            if (i == 0 && texto.Length > 0)
                d.Error = "la respuesta no tiene el formato esperado.";
            return d;
        }
    }
}
