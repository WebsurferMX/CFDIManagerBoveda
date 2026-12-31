using System.Security.Claims;
using CFDIParser.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Caching.Memory;

namespace CFDIManager.Web.Services.Seguridad;

/// <summary>Una opción del menú que se puede asignar o quitar a cada usuario.</summary>
/// <param name="Roles">Roles que pueden tenerla (el rol es el tope; al usuario se le pueden quitar).</param>
/// <param name="Fija">Siempre asignada (no aparece para quitar).</param>
public sealed record Tarea(
    string Clave, string Nombre, string Grupo, string Icono, string Ruta, string[] Roles,
    bool Fija = false, bool CoincidenciaExacta = false)
{
    public string Politica => "Tarea:" + Clave;

    /// <summary>Submenú: opciones con el mismo permiso que la tarea (vacío = la tarea es una opción directa).</summary>
    public IReadOnlyList<OpcionMenu> Opciones { get; init; } = [];

    /// <summary>Línea divisoria en el menú lateral antes de esta opción.</summary>
    public bool DivisorAntes { get; init; }

    /// <summary>Menú contenedor (Tareas.Menus) dentro del que se pinta; null = va suelta en el menú lateral.</summary>
    public string? Menu { get; init; }
}

/// <summary>
/// Menú contenedor del menú lateral (SAT): agrupa varias tareas, cada una con su propio permiso. Se ve si el usuario
/// tiene al menos una; sus tareas van seguidas en Tareas.Catalogo.
/// </summary>
public sealed record MenuContenedor(string Clave, string Nombre, string Icono, bool DivisorAntes = false)
{
    public string Politica => "Menu:" + Clave;
}

/// <summary>Opción de un submenú del menú lateral.</summary>
/// <param name="Tarea">Clave de otra tarea que además se necesita para ver la opción (null = basta la del submenú).</param>
public sealed record OpcionMenu(string Nombre, string Icono, string Ruta, bool CoincidenciaExacta = false, string? Tarea = null)
{
    /// <summary>Segundo nivel: la opción es un grupo (su Ruta no se usa para navegar).</summary>
    public IReadOnlyList<OpcionMenu> Opciones { get; init; } = [];
}

/// <summary>
/// Catálogo de tareas (menú). Una tarea se permite si el rol del usuario la incluye y no se la quitaron en
/// Configuración → Usuarios (tabla usuario_tareas_denegadas). El Administrador tiene todas.
/// </summary>
public static class Tareas
{
    private static readonly string[] Todos = Roles.Todos;
    private static readonly string[] Operativos = [Roles.Administrador, Roles.Supervisor, Roles.Contador];

    /// <summary>Clave del menú SAT; también es el grupo de sus tareas en Configuración → Usuarios.</summary>
    public const string MenuSat = "SAT";

    // "bi-sat" no es de Bootstrap Icons: layout.css dibuja ahí el logo del SAT.
    public static readonly IReadOnlyList<MenuContenedor> Menus = [new(MenuSat, "SAT", "bi-sat", DivisorAntes: true)];

    public static readonly IReadOnlyList<Tarea> Catalogo =
    [
        new("resumen", "Resumen", "Consulta", "bi-grid-1x2-fill", "", Todos, Fija: true, CoincidenciaExacta: true),
        new("cfdi-ingresos", "CFDI de ingresos", "Consulta", "bi-file-earmark-arrow-up-fill", "cfdi/emitidos", Todos),
        new("cfdi-egresos", "CFDI de egresos", "Consulta", "bi-file-earmark-arrow-down-fill", "cfdi/recibidos", Todos),
        new("retenciones", "Retenciones", "Consulta", "bi-scissors", "cfdi/retenciones", Todos),
        new("administracion-xml", "Administración de XML", "Operación", "bi-folder2-open", "administracion-xml", Todos)
        {
            DivisorAntes = true,
            Opciones =
            [
                new("Todos", "bi-files", "administracion-xml", CoincidenciaExacta: true),
                new("Nómina", "bi-cash-coin", "")
                {
                    Opciones =
                    [
                        new("Trabajadores", "bi-person-badge", "")
                        {
                            Opciones =
                            [
                                new("Descarga", "bi-cloud-download", "administracion-xml/trabajadores/descarga"),
                                new("Consulta", "bi-person-vcard", "administracion-xml/trabajadores/consulta")
                            ]
                        },
                        new("Visor de nómina", "bi-person-vcard", "administracion-xml/nominas"),
                        new("Cierre de mes", "bi-calendar-check", "administracion-xml/cierre-mes", Tarea: "descargas-sat")
                    ]
                }
            ]
        },
        new("descargas-sat", "Descargas SAT", "Operación", "bi-cloud-arrow-down-fill", "sat-descargas", Operativos),
        new("importaciones", "Importaciones", "Operación", "bi-cloud-arrow-up-fill", "importaciones", Operativos) { DivisorAntes = true },
        new("exportaciones", "Exportaciones", "Consulta", "bi-file-earmark-excel-fill", "exportaciones", Todos),
        new("exportacion-sinube", "Importación a SINUBE", "SINUBE", "bi-send-fill", "exportacion-sinube", Operativos),
        new("conciliacion-sinube", "Conciliación SINUBE", "SINUBE", "bi-arrow-left-right", "conciliacion-sinube", Operativos),
        new("xml-azulejeras", "XML Azulejeras (Clientes)","Utilerías", "bi-file-earmark-zip-fill", "utilerias/xmlazulejeras", Todos),
        // Menú SAT (Menus): estas cinco van seguidas.
        new("contabilidad-electronica", "Contabilidad Electrónica\nAnexo 24", MenuSat, "bi-journal-code", "contabilidad-electronica", Operativos)
        {
            Menu = MenuSat,
            Opciones =
            [
                new("Consulta", "bi-search", "contabilidad-electronica/consulta"),
                new("Cuentas", "bi-list-nested", "contabilidad-electronica/cuentas"),
                new("Balanza de Comprobación", "bi-clipboard-data", "contabilidad-electronica/balanza"),
                new("Pólizas", "bi-receipt", "contabilidad-electronica/polizas"),
                new("Auxiliar de cuentas", "bi-card-list", "contabilidad-electronica/auxiliar"),
                new("Envío", "bi-mailbox2-flag", "contabilidad-electronica/envio")
            ]
        },
        // "bi-buzon" no es de Bootstrap Icons: layout.css dibuja ahí el logo del Buzón Tributario.
        new("buzon-tributario", "Buzón tributario", MenuSat, "bi-buzon", "buzon-tributario", Operativos) { Menu = MenuSat },
        new("efos", "EFOS / EDOS", MenuSat, "bi-shield-exclamation", "efos", Todos, CoincidenciaExacta: true) { Menu = MenuSat },
        new("diot", "DIOT", MenuSat, "bi-journal-text", "diot", Operativos)
        {
            Menu = MenuSat,
            Opciones =
            [
                new("Catálogo de proveedores", "bi-person-lines-fill", "diot/proveedores"),
                new("Calcula DIOT", "bi-calculator", "diot/calcular"),
                new("Conciliar con SINUBE", "bi-intersect", "diot/conciliar"),
                new("Genera TXT", "bi-filetype-txt", "diot/txt")
            ]
        },
        new("riesgo-fiscal", "Riesgo fiscal", MenuSat, "bi-speedometer2", "riesgo-fiscal", Todos)
        {
            Menu = MenuSat,
            Opciones =
            [
                new("Dashboard", "bi-grid-1x2", "riesgo-fiscal/dashboard"),
                new("Matriz de riesgo", "bi-grid-3x3-gap", "riesgo-fiscal/matriz"),
                new("Evaluación", "bi-clipboard2-pulse", "riesgo-fiscal/evaluacion")
            ]
        },
        // Fija: todos gestionan sus empresas; la pestaña Herramientas SINUBE pide además "exportacion-sinube".
        new("empresas", "Empresas", "Configuración", "bi-building", "configuracion/empresas", Todos, Fija: true),
        new("usuarios", "Usuarios", "Configuración", "bi-people-fill", "configuracion/usuarios", [Roles.Administrador]),
        new("bitacora", "Bitácora", "Configuración", "bi-clock-history", "configuracion/bitacora", [Roles.Administrador]),
        // El correo del sistema está en Herramientas (pestaña Correo del sistema); cada usuario configura el suyo en Mi correo.
        new("herramientas", "Herramientas", "Configuración", "bi-tools", "configuracion/herramientas", [Roles.Administrador])
    ];

    /// <summary>Grupo de las herramientas de Administración de XML en Configuración → Usuarios.</summary>
    public const string GrupoHerramientasXml = "Herramientas de XML";

    /// <summary>
    /// Botones del panel de herramientas de Administración de XML, en su orden. No son opciones del menú lateral:
    /// se asignan o quitan por usuario igual que las tareas, y la página solo muestra los permitidos.
    /// </summary>
    public static readonly IReadOnlyList<Tarea> HerramientasXml =
    [
        new("xml-exportar-excel", "Exportar a Excel", GrupoHerramientasXml, "bi-file-earmark-excel", "", Todos),
        new("xml-imagen-resumen", "Imagen del resumen", GrupoHerramientasXml, "bi-image", "", Todos),
        new("xml-resumen-general", "Resumen General", GrupoHerramientasXml, "bi-building", "", Todos),
        new("xml-enviar-correo", "Enviar por correo", GrupoHerramientasXml, "bi-envelope-paper", "", Todos),
        new("xml-enviar-cfdi", "Enviar CFDI", GrupoHerramientasXml, "bi-send", "", Todos),
        new("xml-abrir-xml", "Abrir XML", GrupoHerramientasXml, "bi-filetype-xml", "", Todos),
        new("xml-generar-pdf", "Generar PDF", GrupoHerramientasXml, "bi-file-earmark-pdf", "", Todos),
        new("xml-validar-sat", "Valida Estado SAT", GrupoHerramientasXml, "bi-shield-check", "", Todos),
        new("xml-localizar", "Localizar XML", GrupoHerramientasXml, "bi-search", "", Todos),
        new("xml-importar", "Importar XML", GrupoHerramientasXml, "bi-upload", "", Todos),
        new("xml-zip-xml", "Descargar XML (ZIP)", GrupoHerramientasXml, "bi-file-earmark-zip", "", Todos),
        new("xml-zip-pdf", "Descargar PDF (ZIP)", GrupoHerramientasXml, "bi-file-earmark-zip", "", Todos),
        new("xml-agrupaciones", "Agrupaciones", GrupoHerramientasXml, "bi-diagram-3", "", Todos),
        new("xml-renombrar", "Renombrar XML's", GrupoHerramientasXml, "bi-input-cursor-text", "", Todos),
        new("xml-logos", "Catálogo de logos", GrupoHerramientasXml, "bi-images", "", Todos),
        new("xml-series", "Verifica series", GrupoHerramientasXml, "bi-123", "", Todos),
        new("xml-complemento", "Leer complemento", GrupoHerramientasXml, "bi-braces", "", Todos),
        new("xml-externos", "XML externos", GrupoHerramientasXml, "bi-box-arrow-in-down", "", Todos),
        new("xml-direccion-datos", "Dirección de datos", GrupoHerramientasXml, "bi-hdd-network", "", Todos)
    ];

    /// <summary>Grupo de los reportes del menú Exportar a Excel de Administración de XML en Configuración → Usuarios.</summary>
    public const string GrupoReportesXml = "Reportes de XML";

    /// <summary>
    /// Reportes del menú Exportar a Excel de Administración de XML (y los que adjunta Enviar por correo). La ruta es el tipo de
    /// reporte que recibe AdministracionXmlService.GenerarExcel; "agrupado:contraparte" es por emisor en recibidos y
    /// por receptor en emitidos.
    /// </summary>
    public static readonly IReadOnlyList<Tarea> ReportesXml =
    [
        new("xml-rep-general", "Reporte general (por tipo)", GrupoReportesXml, "bi-table", "general", Todos),
        new("xml-rep-conceptos", "Conceptos", GrupoReportesXml, "bi-list-ul", "conceptos", Todos),
        new("xml-rep-contraparte", "Agrupado por emisor / receptor", GrupoReportesXml, "bi-people", "agrupado:contraparte", Todos),
        new("xml-rep-mes", "Agrupado por mes", GrupoReportesXml, "bi-calendar3", "agrupado:mes", Todos),
        new("xml-rep-uso", "Uso CFDI", GrupoReportesXml, "bi-tag", "agrupado:uso", Todos),
        new("xml-rep-metodo", "Método de pago", GrupoReportesXml, "bi-credit-card", "agrupado:metodo", Todos),
        new("xml-rep-tipo", "Tipo", GrupoReportesXml, "bi-collection", "agrupado:tipo", Todos),
        new("xml-rep-pareto", "Análisis 80-20 (Pareto) con dashboard", GrupoReportesXml, "bi-bar-chart", "pareto", Todos),
        new("xml-rep-anual", "Reporte anual (análisis por mes y anual)", GrupoReportesXml, "bi-calendar-range", "anual", Todos)
    ];

    /// <summary>Grupos de Administración de XML que Configuración → Usuarios muestra aparte del menú.</summary>
    public static readonly IReadOnlyList<(string Grupo, string Icono)> GruposAdministracionXml =
        [(GrupoHerramientasXml, "bi-tools"), (GrupoReportesXml, "bi-file-earmark-bar-graph")];

    /// <summary>Menú, herramientas y reportes: todo lo que se puede asignar o quitar a un usuario.</summary>
    private static readonly IReadOnlyList<Tarea> Todas = [.. Catalogo, .. HerramientasXml, .. ReportesXml];

    /// <summary>
    /// Lo que un usuario nuevo (o que cambia a ese rol) empieza sin tener: a Consulta no se le dan de inicio las
    /// herramientas que modifican archivos o datos o envían CFDI a terceros; se le pueden marcar después.
    /// </summary>
    public static IEnumerable<string> DenegadasPorOmision(string rol) => rol switch
    {
        Roles.Consulta => ["empresas", "xml-importar", "xml-externos", "xml-renombrar", "xml-logos", "xml-validar-sat", "xml-enviar-cfdi"],
        Roles.Contador => ["empresas"],
        _ => []
    };

    private static readonly Dictionary<string, Tarea> PorClave = Todas.ToDictionary(t => t.Clave);

    public static Tarea Obtener(string clave) => PorClave[clave];

    public static string Politica(string clave) => PorClave[clave].Politica;

    /// <summary>Tareas que se pueden quitar a un usuario con ese rol (las que el rol permite y no son fijas).</summary>
    public static IEnumerable<Tarea> AsignablesPara(string rol) =>
        rol == Roles.Administrador ? [] : Todas.Where(t => !t.Fija && t.Roles.Contains(rol));

    public static void Registrar(AuthorizationOptions opciones)
    {
        foreach (Tarea t in Todas)
            opciones.AddPolicy(t.Politica, p => p.RequireAuthenticatedUser().AddRequirements(new TareaRequisito(t)));

        foreach (MenuContenedor m in Menus)
        {
            Tarea[] delMenu = Catalogo.Where(t => t.Menu == m.Clave).ToArray();
            opciones.AddPolicy(m.Politica, p => p.RequireAuthenticatedUser().AddRequirements(new MenuRequisito(delMenu)));
        }
    }

    public static MenuContenedor ObtenerMenu(string clave) => Menus.First(m => m.Clave == clave);
}

public sealed record TareaRequisito(Tarea Tarea) : IAuthorizationRequirement;

/// <summary>Se cumple si el usuario tiene al menos una de las tareas del menú contenedor.</summary>
public sealed record MenuRequisito(Tarea[] Tareas) : IAuthorizationRequirement;

/// <summary>Tareas quitadas a cada usuario, en memoria 1 min (se invalida al guardar en Usuarios).</summary>
public sealed class TareasUsuarioCache(IMemoryCache cache, IServiceScopeFactory scopes)
{
    private static readonly TimeSpan Vigencia = TimeSpan.FromMinutes(1);

    public IReadOnlySet<string> Denegadas(long usuarioId) =>
        cache.GetOrCreate(Llave(usuarioId), entrada =>
        {
            entrada.AbsoluteExpirationRelativeToNow = Vigencia;
            using IServiceScope scope = scopes.CreateScope();
            return (IReadOnlySet<string>)scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>()
                .ObtenerTareasDenegadas(usuarioId).ToHashSet();
        })!;

    public void Invalidar(long usuarioId) => cache.Remove(Llave(usuarioId));

    private static string Llave(long usuarioId) => $"tareas-denegadas:{usuarioId}";
}

public sealed class TareaHandler(TareasUsuarioCache cache) : AuthorizationHandler<TareaRequisito>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, TareaRequisito requisito)
    {
        if (Permitida(context.User, requisito.Tarea, cache))
            context.Succeed(requisito);

        return Task.CompletedTask;
    }

    public static bool Permitida(ClaimsPrincipal usuario, Tarea tarea, TareasUsuarioCache cache) =>
        usuario.IsInRole(Roles.Administrador) ||
        tarea.Roles.Any(usuario.IsInRole) &&
        (tarea.Fija || AccesoEmpresasService.ObtenerUsuarioId(usuario) is long id && !cache.Denegadas(id).Contains(tarea.Clave));
}

public sealed class MenuHandler(TareasUsuarioCache cache) : AuthorizationHandler<MenuRequisito>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, MenuRequisito requisito)
    {
        if (requisito.Tareas.Any(t => TareaHandler.Permitida(context.User, t, cache)))
            context.Succeed(requisito);

        return Task.CompletedTask;
    }
}
