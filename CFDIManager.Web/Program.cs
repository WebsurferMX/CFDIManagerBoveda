using CFDIManager.Web.Components;
using CFDIManager.Web.Services;
using CFDIParser.Services;
using Npgsql;
using CFDIManager.Web.Services.Interfaces;
using CFDIManager.Web.Services.AdministracionXml;
using CFDIManager.Web.Services.Storage;
using CFDIParser.Models;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using CFDIManager.Web.Services.Seguridad;
using Microsoft.AspNetCore.Components.Authorization;
using MudBlazor.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting.WindowsServices;

// Como servicio de Windows arranca en System32; Storage se busca junto al ejecutable.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null
});

builder.Services.AddWindowsService(opciones => opciones.ServiceName = "CFDIManager");

// Apagado: los servicios en segundo plano se detienen todos a la vez y con un límite de 25 s; MedidorApagado anota
// en el Visor de eventos qué sigue corriendo si tarda. Va primero para que vigile a todos los demás.
builder.Services.Configure<HostOptions>(opciones =>
{
    opciones.ShutdownTimeout = TimeSpan.FromSeconds(25);
    opciones.ServicesStopConcurrently = true;
});
builder.Services.AddHostedService<MedidorApagado>();

// --Modo=Escritorio: la arranca CFDI Manager Escritorio en la PC de un cliente (ver Services\ModoApp.cs).
ModoApp.Configurar(builder.Configuration);

// La app de escritorio guarda esta salida en Logs\web.log: en UTF-8 para que los acentos se lean bien.
if (ModoApp.Escritorio)
    Console.OutputEncoding = System.Text.Encoding.UTF8;

// Carpeta de datos: la definida en Herramientas para este equipo, AppSettings:CarpetaStorage o "Storage" junto a la app.
// Al encender el equipo el servicio puede arrancar antes que PostgreSQL: se espera a la base (hasta ~3 min) en vez
// de caer en silencio a la carpeta de omisión, que dejaría los datos repartidos en dos carpetas.
string? carpetaDefinida = null;

for (int intento = 1; ; intento++)
{
    try
    {
        // Instalación propia: la base puede no existir todavía o venir vacía.
        if (ModoApp.Escritorio)
            CFDIManager.Web.Services.Esquema.EsquemaInicial.Asegurar(CadenaPostgres(builder.Configuration));

        carpetaDefinida = new PostgreSqlRepository(CadenaPostgres(builder.Configuration))
            .ObtenerConfiguracionApp(CarpetaStorage.ClaveConfiguracion);
        break;
    }
    catch (Exception) when (intento < 36)
    {
        Thread.Sleep(TimeSpan.FromSeconds(5));
    }
    catch (Exception)
    {
        // Sin base tras la espera: se usa la de configuración o la de omisión.
        break;
    }
}

CarpetaStorage.Configurar(builder.Configuration, builder.Environment.ContentRootPath, carpetaDefinida,
    ModoApp.Escritorio ? ModoApp.StorageEscritorio : null);

// Cultura de la app: fechas dd/MM/yyyy (también para servicios en segundo plano).
var CulturaMexico = new System.Globalization.CultureInfo("es-MX");
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = CulturaMexico;
System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = CulturaMexico;

// Servicios

builder.Services.AddScoped<ISatAuthService, SatAuthService>();

builder.Services.AddScoped<ISatDescargaService, SatDescargaService>();                            

builder.Services.AddScoped<EmpresaCertificadoService>();

builder.Services.AddHttpClient();

// Llaves para cifrar la CIEC, el SMTP y SINUBE. Con CFDI_CLAVE_MAESTRA van en la base
// (proteccion_llaves) cifradas con esa clave, así se leen en cualquier equipo que tenga la
// misma clave. Sin ella, como antes: Storage\Llaves con DPAPI, solo legibles en este equipo.
IDataProtectionBuilder proteccion = builder.Services.AddDataProtection()
    .SetApplicationName("CFDIManager");

if (ClaveMaestra.Leer(builder.Configuration) is byte[] claveMaestra)
{
    builder.Services.Configure<KeyManagementOptions>(opciones =>
    {
        opciones.XmlRepository = new LlavesProteccionPostgres(CadenaPostgres(builder.Configuration));
        opciones.XmlEncryptor = new CifradoLlaves(claveMaestra);
    });
}
else
{
    proteccion.PersistKeysToFileSystem(new DirectoryInfo(CarpetaStorage.Ruta("Llaves")));

    // En Escritorio, DPAPI del equipo: así las lee cualquier usuario de Windows de esa PC.
    if (OperatingSystem.IsWindows())
        proteccion.ProtectKeysWithDpapi(protectToLocalMachine: ModoApp.Escritorio);
}

// Si el SAT corta la conexión se reintenta hasta 3 veces y luego se avisa en español (ReintentoConexionSat).
builder.Services.AddTransient<CFDIManager.Web.Services.Sat.ReintentoConexionSat>();

// Los paquetes de la descarga masiva pueden pesar decenas de MB.
builder.Services.AddHttpClient(
    "SatDescargaMasiva",
    cliente => cliente.Timeout = TimeSpan.FromMinutes(10))
    .AddHttpMessageHandler<CFDIManager.Web.Services.Sat.ReintentoConexionSat>();

// Ruta XML general (AppSettings:CarpetaXml): cada empresa usa <ruta>\RFC.
builder.Services.AddSingleton<RutaXmlService>();

builder.Services.AddScoped<ImportacionCfdiService>();
builder.Services.AddSingleton<RetencionesArchivos>();

// EFOS / EDOS: Listado completo del artículo 69-B (≈4.5 MB desde el portal del SAT).
builder.Services.AddHttpClient(
    "SatListados",
    cliente => cliente.Timeout = TimeSpan.FromMinutes(3))
    .AddHttpMessageHandler<CFDIManager.Web.Services.Sat.ReintentoConexionSat>();

builder.Services.AddScoped<IEfosSatService, EfosSatService>();

// Listas del SAT: Art. 69, CSD sin efectos y 69-B Bis (10 CSV, ≈55 MB en total).
builder.Services.AddScoped<CFDIManager.Web.Services.Riesgo.Lista69Service>();
// Motor de riesgo fiscal; cada regla se registra como IReglaRiesgo (entregables 5 a 7).
builder.Services.AddScoped<CFDIManager.Web.Services.Riesgo.MotorRiesgoService>();
// Riesgo en pesos (impuestos y multas estimados) de una evaluación, para la Matriz de riesgo.
builder.Services.AddScoped<CFDIManager.Web.Services.Riesgo.RiesgoEconomicoService>();
foreach (Type regla in typeof(CFDIManager.Web.Services.Riesgo.IReglaRiesgo).Assembly.GetTypes()
             .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(CFDIManager.Web.Services.Riesgo.IReglaRiesgo).IsAssignableFrom(t)))
{
    builder.Services.AddSingleton(typeof(CFDIManager.Web.Services.Riesgo.IReglaRiesgo), regla);
}
// Evaluación diaria (EvaluacionRiesgo:Hora, 03:00) y las pedidas con "Evaluar todas"; EvaluacionRiesgo:Habilitada la apaga.
builder.Services.AddSingleton<CFDIManager.Web.Services.Riesgo.EstadoEvaluacionRiesgo>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Riesgo.EvaluacionRiesgoHostedService>();

// Indicadores económicos del Dashboard de riesgo fiscal (tipos de cambio del DOF, y con token de Banxico el INPC).
builder.Services.AddSingleton<CFDIManager.Web.Services.Indicadores.EquivalenciasDofService>();
// Publica cada descarga de indicadores en la lista "Indicadores" de la intranet (SharePoint, por Microsoft Graph).
builder.Services.AddSingleton<CFDIManager.Web.Services.Indicadores.IntranetSharePointService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Indicadores.IndicadoresEconomicosService>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Indicadores.IndicadoresEconomicosHostedService>();
// Correo diario a los usuarios con los tipos de cambio fiscales del DOF, en cuanto se publican.
builder.Services.AddSingleton<CFDIManager.Web.Services.Indicadores.AvisoTipoCambioService>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Indicadores.AvisoTipoCambioHostedService>();

// La carpeta de XML de cada empresa (Storage) es la fuente de verdad; la base se
// mantiene sincronizada sola al arrancar y cada SincronizacionStorage:Minutos.
builder.Services.AddSingleton<EstadoSincronizacionStorage>();

builder.Services.AddScoped<SincronizacionStorageService>();

builder.Services.AddHostedService<SincronizacionStorageHostedService>();

// Re-sincronizar con la bóveda (Herramientas): rehace los datos de todos los XML en segundo plano.
builder.Services.AddSingleton<ResincronizacionBoveda>();

// Descarga masiva automática del SAT para las empresas que la tienen encendida.
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.EstadoDescargaAutomaticaSat>();

// Cierre de mes del SAT (metadatos + XML faltantes); lo lanza la descarga automática o Descargas SAT.
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.CierreMesSatService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.BuzonTributarioService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.DescargaMasivaSatService>();

builder.Services.AddHostedService<CFDIManager.Web.Services.Sat.DescargaAutomaticaSatHostedService>();

// Administración de XML
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.CiecProtector>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.FielPasswordProtector>();

// Una sesión del portal del SAT por pestaña del navegador (circuito de Blazor).
builder.Services.AddScoped<CFDIManager.Web.Services.Sat.DescargaCiecService>();

builder.Services.AddSingleton<CFDIManager.Web.Services.Cif.ConstanciaFiscalService>();

// Opiniones de cumplimiento y acuses de declaraciones de cada empresa (Empresas → General / Declaraciones).
builder.Services.AddSingleton<CFDIManager.Web.Services.Cif.ArchivosSatService>();
builder.Services.AddScoped<CFDIManager.Web.Services.Intranet.ResumenIntranetService>();
// "Mis pendientes" de cada contador en la intranet de SharePoint (biblioteca Pendientes), cada 30 minutos.
builder.Services.AddSingleton<CFDIManager.Web.Services.Intranet.PendientesIntranetService>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Intranet.PendientesIntranetHostedService>();
// Tasas efectivas de ISR del SAT por actividad contra la de la empresa (Dashboard de riesgo fiscal).
builder.Services.AddSingleton<CFDIManager.Web.Services.Indicadores.TasasEfectivasIsrService>();
builder.Services.AddScoped<CFDIManager.Web.Services.Cif.DiotBovedaService>();
// DIOT: catálogo de proveedores de SINUBE, cálculo y TXT.
builder.Services.AddScoped<CFDIManager.Web.Services.Diot.DiotService>();
builder.Services.AddScoped<CFDIManager.Web.Services.AdministracionXml.VisorNominaService>();
builder.Services.AddScoped<CFDIManager.Web.Services.AdministracionXml.EmpleadosNominaService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.AdministracionXml.NominaXPasswordProtector>();
builder.Services.AddScoped<CFDIManager.Web.Services.AdministracionXml.NominaXService>();
builder.Services.AddScoped<CFDIManager.Web.Services.AdministracionXml.EnvioCfdiService>();

// Opinión y constancia por SAT Móvil (RFC + CIEC, sin captcha) y acuses de declaraciones
// por el portal del SAT (con captcha; una sesión por pestaña del navegador).
builder.Services.AddHttpClient(
    "SatMovil",
    cliente => cliente.Timeout = TimeSpan.FromSeconds(45));

builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.SatMovilCliente>();

// Respaldo diario (base + Storage) a la carpeta de Herramientas, p. ej. dentro de OneDrive.
builder.Services.AddSingleton<CFDIManager.Web.Services.Respaldo.RespaldoService>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Respaldo.RespaldoHostedService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Respaldo.RestauracionService>();
// Paquete de migración: pasar empresas y usuarios de la app de escritorio al servidor (Herramientas → Migración).
builder.Services.AddSingleton<CFDIManager.Web.Services.Migracion.ExportacionMigracionService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Migracion.ImportacionMigracionService>();

// Reporte "Empresas asignadas por usuario" (Empresas y Usuarios).
builder.Services.AddScoped<CFDIManager.Web.Services.Seguridad.ReporteAsignacionesService>();

// Mes con el que abren las pantallas (Herramientas, solo Administrador).
builder.Services.AddSingleton<PeriodoTrabajoService>();

// e.firma de cada empresa en Storage\Certificados\{RFC}\{RFC}.cer/.key.
builder.Services.AddSingleton<CFDIManager.Web.Services.Sat.CertificadosEmpresa>();

builder.Services.AddScoped<CFDIManager.Web.Services.Sat.DescargaArchivosSatService>();

builder.Services.AddSingleton<CatalogoLogosService>();

builder.Services.AddScoped<RepresentacionImpresaService>();
builder.Services.AddScoped<RepresentacionRetencionService>();
builder.Services.AddSingleton<HtmlPdfService>();

builder.Services.AddScoped<AdministracionXmlService>();

// "Valida Estado SAT" sigue aunque se cambie de pantalla.
builder.Services.AddSingleton<ValidacionSatSegundoPlano>();

// ZIP de XML y PDF que la pantalla arma y el navegador baja por /api/descargas/{token}.
builder.Services.AddSingleton<DescargasTemporales>();

// QuestPDF exige declarar la licencia antes de generar documentos.
// Community: gratuita para organizaciones con ingresos anuales menores a 1 millón de USD.
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

// Por omisión QuestPDF busca fuentes en toda la carpeta de la app (FontDiscoveryPath): si ahí queda Storage, con
// cientos de miles de XML y PDF, al pasar de 100,000 archivos se niega a generar. La app no trae fuentes propias;
// bastan las incluidas en QuestPDF y las del sistema (vacío = no revisa ninguna carpeta).
QuestPDF.Settings.FontDiscoveryPath = string.Empty;

builder.Services.AddScoped<EmpresaContext>();

builder.Services.AddScoped<ConsultaEstadoSatService>();

builder.Services.AddScoped<ValidacionSatLoteService>();

builder.Services.AddScoped<XmlCfdiParser>();

builder.Services.AddScoped<ExportacionExcelService>();

builder.Services.AddScoped<XmlAzulejerasService>();

// Importación a SINUBE (mismo protocolo que HerramientasSinube; 40 s por petición como el original).
builder.Services.AddHttpClient(
    CFDIManager.Web.Services.Sinube.SinubeService.ClienteHttp,
    cliente => cliente.Timeout = TimeSpan.FromSeconds(40));

builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.SinubeService>();

// Los envíos a SINUBE siguen aunque se cambie de pantalla o se cierre la app.
builder.Services.AddSingleton<CFDIManager.Web.Services.Sinube.EnvioSinubeSegundoPlano>();

// Consultas de solo lectura a la base de SINUBE (getpost) para la conciliación SINUBE vs SAT.
builder.Services.AddHttpClient(
    CFDIManager.Web.Services.Sinube.SinubeDatosService.ClienteHttp,
    cliente => cliente.Timeout = TimeSpan.FromMinutes(3));

builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.SinubeDatosService>();

// Qué falta por subir a SINUBE: Importación a SINUBE y la carga automática de Grupo BH.
builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.RevisionSinubeService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Sinube.GrupoBh.CargaGrupoBhService>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Sinube.GrupoBh.CargaGrupoBhHostedService>();

builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.SatMetadatosService>();

builder.Services.AddScoped<CFDIManager.Web.Services.Sat.RecuperarCanceladosService>();

builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.PendientesSinubeService>();

builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.ConciliacionSinubeService>();

// Contabilidad Electrónica SAT 1.3 (catálogo, balanza, pólizas, auxiliar) con los datos contables de SINUBE.
builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.ContabilidadElectronica.ContabilidadElectronicaService>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Sinube.ContabilidadElectronica.InicioOperacionesContabilidad>();
builder.Services.AddSingleton<CFDIManager.Web.Services.Sinube.ContabilidadElectronica.BandejaEnvioContabilidad>();

// Copias con adenda de las facturas emitidas en SINUBE (Emitidos\Adendas), aparte de la copia del SAT.
builder.Services.AddScoped<CFDIManager.Web.Services.Sinube.AdendasSinubeService>();
builder.Services.AddHostedService<CFDIManager.Web.Services.Sinube.AdendasSinubeHostedService>();

builder.Services.AddScoped<PostgreSqlRepository>(
    serviceProvider => new PostgreSqlRepository(
        CadenaPostgres(serviceProvider.GetRequiredService<IConfiguration>())));

// Usuarios, roles y empresas por usuario: ASP.NET Identity sobre las tablas de PostgreSQL
// (usuarios, roles, usuario_roles, usuario_empresas). Ver Services\Seguridad.
builder.Services
    .AddIdentity<UsuarioDto, RolDto>(opciones =>
    {
        opciones.Password.RequiredLength = 8;
        opciones.Password.RequireNonAlphanumeric = false;
        opciones.Lockout.MaxFailedAccessAttempts = 5;
        opciones.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddUserStore<UsuarioStore>()
    .AddRoleStore<RolStore>()
    .AddClaimsPrincipalFactory<UsuarioClaimsFactory>()
    .AddErrorDescriber<ErroresIdentityEs>();

builder.Services.ConfigureApplicationCookie(opciones =>
{
    opciones.Cookie.Name = "CFDIManager.Sesion";
    opciones.LoginPath = "/cuenta/login";
    opciones.LogoutPath = "/cuenta/logout";
    opciones.AccessDeniedPath = "/cuenta/acceso-denegado";
    // La sesión vence tras Sesion:MinutosInactividad sin usar la app (0 = 10 horas, como antes). El navegador
    // cierra la sesión un poco antes (js/sesion.js) y, mientras hay actividad, la renueva con /cuenta/actividad.
    int minutosInactividad = builder.Configuration.GetValue("Sesion:MinutosInactividad", 30);
    opciones.ExpireTimeSpan = minutosInactividad > 0 ? TimeSpan.FromMinutes(minutosInactividad + 5) : TimeSpan.FromHours(10);
    opciones.SlidingExpiration = true;
});

// Desactivar un usuario o cambiarle el rol/contraseña invalida sus sesiones en minutos.
builder.Services.Configure<SecurityStampValidatorOptions>(
    opciones => opciones.ValidationInterval = TimeSpan.FromMinutes(5));

builder.Services.AddAuthorization(opciones =>
{
    Permisos.Registrar(opciones);
    // Una política por opción del menú: rol + tareas quitadas al usuario (Configuración → Usuarios).
    Tareas.Registrar(opciones);
});

builder.Services.AddMemoryCache();

builder.Services.AddSingleton<TareasUsuarioCache>();

builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, TareaHandler>();
builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, MenuHandler>();

builder.Services.AddCascadingAuthenticationState();

builder.Services.AddScoped<AuthenticationStateProvider, RevalidacionSesionProvider>();

builder.Services.AddScoped<AccesoEmpresasService>();

// Bitácora de movimientos: el circuito pone al usuario en Bitacora.Actual; en las peticiones HTTP, el middleware de abajo.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Microsoft.AspNetCore.Components.Server.Circuits.CircuitHandler, CircuitoBitacora>();

builder.Services.AddScoped<CuentasUsuarioService>();

// Correo SMTP: el del sistema (Herramientas → Correo del sistema) para bienvenidas, contraseñas y cierre de mes, y el de
// cada usuario (Mi correo) para lo que envía; sin cuenta propia, el del sistema.
builder.Services.AddScoped<CFDIManager.Web.Services.Correo.Microsoft365OAuthService>();
builder.Services.AddScoped<CFDIManager.Web.Services.Correo.CorreoService>();

// MudBlazor (layout, menú lateral y componentes nuevos) y el modo claro/oscuro compartido con su tema.
builder.Services.AddMudServices(c =>
{
    // Abajo al centro: a la derecha taparían el panel de herramientas de las vistas.
    c.SnackbarConfiguration.PositionClass = MudBlazor.Defaults.Classes.Position.BottomCenter;
    c.SnackbarConfiguration.PreventDuplicates = true;
    c.SnackbarConfiguration.MaxDisplayedSnackbars = 3;
});
builder.Services.AddScoped<TemaUi>();
builder.Services.AddScoped<CFDIManager.Web.Services.Dialogos>();

builder.Services
    .AddRazorComponents()
    .AddInteractiveServerComponents();

var app = builder.Build();

// Antes que todo lo demás: lo que sigue ya puede registrar movimientos.
try
{
    new PostgreSqlRepository(CadenaPostgres(builder.Configuration)).AsegurarBitacora();
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "No se pudo crear la tabla de la bitácora de movimientos.");
}

Bitacora.Configurar(CadenaPostgres(builder.Configuration),
    ex => app.Logger.LogError(ex, "No se pudo registrar un movimiento en la bitácora."));

try
{
    new PostgreSqlRepository(CadenaPostgres(builder.Configuration)).AsegurarCfdiPropios();
}
catch (Exception ex)
{
    app.Logger.LogError(ex, "No se pudo preparar el aviso de facturas emitidas a la propia empresa.");
}

// Pie de todos los correos: configurable en Herramientas → Correo del sistema.
{
    var repoPie = new PostgreSqlRepository(CadenaPostgres(builder.Configuration));
    CFDIManager.Web.Services.Correo.PlantillaCorreo.LeerPie =
        () => repoPie.ObtenerConfiguracionApp(CFDIManager.Web.Services.Correo.CorreoService.ClavePie);
    CFDIManager.Web.Services.Correo.PlantillaCorreo.LeerFirma =
        () => repoPie.ObtenerConfiguracionApp(CFDIManager.Web.Services.Correo.CorreoService.ClaveFirma);
}

if (ClaveMaestra.Leer(app.Configuration) is null)
    app.Logger.LogWarning(
        "Sin {Variable}: las contraseñas guardadas (CIEC, correo, SINUBE) solo se podrán leer en este equipo.",
        ClaveMaestra.Nombre);

// Rutas de XML guardadas en otro equipo se buscan en la carpeta local (CFDIParser.Services.RutaXmlLocal).
RutaXmlLocal.CarpetaGeneral = app.Services.GetRequiredService<RutaXmlService>().CarpetaGeneral;

// El mismo CFDI puede pertenecer a dos empresas del grupo (emitido en una, recibido
// en la otra): el UUID es único por empresa, no en toda la tabla.
using (IServiceScope scope = app.Services.CreateScope())
{
    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarUuidPorEmpresa();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo ajustar el índice de UUID por empresa.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarDescargaAutomatica();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las columnas de descarga automática del SAT.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarCiec();
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarCsd();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las columnas de la CIEC y del CSD.");
    }

    try
    {
        int movidas = app.Services.GetRequiredService<CFDIManager.Web.Services.Sat.CertificadosEmpresa>()
            .Migrar(scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>(), app.Logger);
        if (movidas > 0)
            app.Logger.LogInformation("e.firma de {Cantidad} empresas pasada a su carpeta por RFC.", movidas);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo pasar la e.firma a las carpetas por RFC.");
    }

    // Solo con clave maestra: cifrarlas con llaves de este equipo impediría usarlas en los demás.
    if (ClaveMaestra.Leer(app.Configuration) is not null)
    {
        try
        {
            PostgreSqlRepository repoFiel = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
            var protectorFiel = app.Services.GetRequiredService<CFDIManager.Web.Services.Sat.FielPasswordProtector>();
            int cifradas = 0;

            foreach (EmpresaDto empresa in repoFiel.ObtenerEmpresas())
            {
                if (repoFiel.ObtenerEmpresaSat(empresa.EmpresaId)?.PasswordKey is { Length: > 0 } password &&
                    !CFDIManager.Web.Services.Sat.ProtectorConPrefijo.EstaCifrada(password))
                {
                    repoFiel.ActualizarPasswordFiel(empresa.EmpresaId, protectorFiel.Cifrar(password)!);
                    cifradas++;
                }
            }

            if (cifradas > 0)
                app.Logger.LogInformation("Contraseña de la e.firma cifrada en {Cantidad} empresas.", cifradas);
        }
        catch (Exception ex)
        {
            app.Logger.LogError(ex, "No se pudieron cifrar las contraseñas de la e.firma.");
        }
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarSinube();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las tablas de Importación a SINUBE.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarDiot();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo crear la tabla del catálogo de proveedores de la DIOT.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarRetenciones();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo crear la tabla de retenciones.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarProyeccionIva();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las tablas de la proyección de IVA.");
    }

    try
    {
        PostgreSqlRepository repoMetadatos = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
        repoMetadatos.AsegurarSatMetadatos();

        // Los CFDI que ya tienen metadatos del SAT toman de ahí su Estado SAT sin consultar uno por uno.
        int conEstado = repoMetadatos.AplicarEstadoSatDeMetadatos();
        if (conEstado > 0)
            app.Logger.LogInformation("Estado SAT tomado de los metadatos del SAT en {Cantidad} CFDI.", conEstado);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las tablas de metadatos del SAT.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarEmpleadosNomina();
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarNominaX();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo crear la tabla del catálogo de trabajadores de nómina.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarUsoSistemas();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudo crear el parámetro de uso de SINUBE y NominaX por empresa.");
    }

    try
    {
        // Después de la proyección de IVA: agrega columnas a cfdi_pagos_doctos.
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarRiesgo();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las tablas de riesgo fiscal.");
    }

    try
    {
        scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>().AsegurarCorreo();
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las tablas de correo.");
    }

    try
    {
        await SeguridadInicial.AsegurarAsync(scope.ServiceProvider, app.Configuration, app.Logger);
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "No se pudieron crear las tablas de usuarios y roles.");
    }
}

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler(
        "/Error",
        createScopeForErrors: true);

    // En Escritorio solo escucha en 127.0.0.1: sin HTTPS.
    if (!ModoApp.Escritorio)
        app.UseHsts();
}

// Fechas y números con la cultura de México (dd/MM/yyyy) en toda la app, sin depender del servidor ni del navegador.
app.UseRequestLocalization(new RequestLocalizationOptions
{
    DefaultRequestCulture = new Microsoft.AspNetCore.Localization.RequestCulture(CulturaMexico),
    SupportedCultures = [CulturaMexico],
    SupportedUICultures = [CulturaMexico]
});

if (!ModoApp.Escritorio)
    app.UseHttpsRedirection();

app.UseAuthentication();

app.UseAuthorization();

app.Use(async (http, siguiente) =>
{
    Bitacora.Actual = BitacoraWeb.Contexto(http.User, BitacoraWeb.Equipo(http));
    await siguiente(http);
});

app.UseAntiforgery();

app.MapStaticAssets();

// [FromForm] obliga a validar el token antiforgery del formulario de "Cerrar sesión".
app.MapPost(
    "/cuenta/logout",
    async ([FromForm] string? returnUrl, [FromForm] string? motivo, HttpContext http, SignInManager<UsuarioDto> signInManager) =>
    {
        if (http.User.Identity?.IsAuthenticated == true)
            Bitacora.Registrar(TipoMovimiento.Sesion, "Sesión", "Salir", motivo == "inactividad" ? "Por inactividad" : "", 0);

        await signInManager.SignOutAsync();
        return Results.LocalRedirect(motivo == "inactividad" ? "/cuenta/login?inactividad=1" : "/cuenta/login");
    });

// Mientras el usuario trabaja, js/sesion.js llama aquí cada pocos minutos para renovar la cookie de sesión
// (en Blazor Server la pantalla no hace peticiones HTTP que la renueven solas).
app.MapGet("/cuenta/actividad", () => Results.NoContent()).RequireAuthorization();

// Todo /api exige sesión; las rutas por empresa además validan que el usuario la tenga asignada.
RouteGroupBuilder api = app.MapGroup("/api").RequireAuthorization();

api.AddEndpointFilter(async (contexto, siguiente) =>
{
    HttpContext http = contexto.HttpContext;

    if (http.Request.RouteValues.TryGetValue("empresaId", out object? valor) &&
        long.TryParse(valor?.ToString(), out long empresaId) &&
        !http.RequestServices.GetRequiredService<AccesoEmpresasService>().PuedeAcceder(http.User, empresaId))
    {
        return Results.Forbid();
    }

    // XML inexistente, CFDI de otra empresa, etc.: mensaje legible en vez de la página de error.
    try
    {
        return await siguiente(contexto);
    }
    catch (InvalidOperationException ex)
    {
        return Results.Text(ex.Message, "text/plain; charset=utf-8", statusCode: StatusCodes.Status404NotFound);
    }
});

// XML y PDF de un CFDI. Las usan las pantallas de consulta, EFOS y Administración de XML;
// ?descargar=1 entrega el archivo como descarga en vez de mostrarlo.
api.MapGet(
    "/empresa/{empresaId:long}/cfdi/{cfdiId:long}/xml",
    (long empresaId, long cfdiId, bool? descargar, AdministracionXmlService admin) =>
    {
        var empresa = new EmpresaDto { EmpresaId = empresaId };
        AdminXmlFilaDto cfdi = admin.Obtener(empresa, cfdiId);
        byte[] contenido = System.Text.Encoding.UTF8.GetBytes(admin.LeerXml(empresa, cfdiId));
        RegistrarCfdi("XML", descargar, cfdi, empresaId);

        return descargar == true
            ? Results.File(contenido, "application/xml", $"{cfdi.Uuid}.xml")
            : Results.File(contenido, "text/plain; charset=utf-8");
    });

api.MapGet(
    "/empresa/{empresaId:long}/cfdi/{cfdiId:long}/pdf",
    (long empresaId, long cfdiId, bool? descargar, AdministracionXmlService admin) =>
    {
        var empresa = new EmpresaDto { EmpresaId = empresaId };
        AdminXmlFilaDto cfdi = admin.Obtener(empresa, cfdiId);

        byte[] pdf = admin.GenerarPdf(empresa, cfdiId);
        RegistrarCfdi("PDF", descargar, cfdi, empresaId);

        return Results.File(
            pdf,
            "application/pdf",
            descargar == true ? $"{cfdi.Uuid}.pdf" : null);
    });

// Reportes PDF del visor de nómina del SAT guardados al traer del SAT (Visor de nóminas, Acumulado Anual Total):
// "detalle-mensual" o "acumulado-anual".
api.MapGet(
    "/empresa/{empresaId:long}/visor-nomina/{ejercicio:int}/{reporte}",
    (long empresaId, int ejercicio, string reporte) =>
    {
        if (CFDIManager.Web.Services.Sat.VisorNominaSat.RutaPdf(empresaId, ejercicio, reporte) is not string ruta)
            return Results.NotFound();

        Bitacora.Registrar(TipoMovimiento.Consulta, "Visor de nómina", "Abrir PDF", $"{reporte} {ejercicio}", empresaId);
        return Results.File(File.ReadAllBytes(ruta), "application/pdf");
    });

// Primera página del PDF como imagen, para la vista previa de Administración de XML.
api.MapGet(
    "/empresa/{empresaId:long}/cfdi/{cfdiId:long}/vista",
    (long empresaId, long cfdiId, AdministracionXmlService admin) =>
        Results.File(admin.GenerarVistaPdf(new EmpresaDto { EmpresaId = empresaId }, cfdiId), "image/png"));

// PDF de una retención (tabla aparte de los CFDI) y su primera página como imagen.
api.MapGet(
    "/empresa/{empresaId:long}/retencion/{retencionId:long}/{tipo:regex(^(pdf|vista)$)}",
    (long empresaId, long retencionId, string tipo, bool? descargar, PostgreSqlRepository repo,
     RetencionesArchivos archivos, RepresentacionRetencionService pdf, HttpContext http) =>
    {
        if (repo.ObtenerRetenciones(empresaId).FirstOrDefault(x => x.RetencionId == retencionId) is not { } r)
            return Results.NotFound();

        string ruta;

        try
        {
            ruta = archivos.Ruta(r.Clasificacion == "EMITIDO" ? r.RfcEmisor : r.RfcReceptor, r);
        }
        catch (FileNotFoundException ex)
        {
            throw new InvalidOperationException(ex.Message);
        }

        if (tipo == "vista")
            return Results.File(pdf.GenerarImagen(ruta), "image/png");

        byte[] contenido = pdf.Generar(ruta);
        Bitacora.Registrar(descargar == true ? TipoMovimiento.Salida : TipoMovimiento.Consulta, "Retenciones",
            $"{(descargar == true ? "Descargar" : "Abrir")} PDF", $"UUID {r.Uuid}", empresaId);

        var disposicion = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue(descargar == true ? "attachment" : "inline");
        disposicion.SetHttpFileName(RepresentacionRetencionService.NombreArchivo(r));
        http.Response.Headers.ContentDisposition = disposicion.ToString();
        return Results.File(contenido, "application/pdf");
    });

// Archivo armado por la pantalla (ZIP de XML o PDF); el token es de un solo uso y del mismo usuario.
api.MapGet(
    "/descargas/{token}",
    (string token, HttpContext http, DescargasTemporales descargas) =>
    {
        if (descargas.Tomar(token, http.User.Identity?.Name ?? "") is not { } d)
        {
            return Results.Text("La descarga ya no está disponible; vuelve a generarla.", "text/plain; charset=utf-8",
                statusCode: StatusCodes.Status404NotFound);
        }

        Bitacora.Registrar(TipoMovimiento.Salida, "Descargas", "Descargar archivo", d.Nombre, 0);

        var archivo = new FileStream(d.Ruta, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 81920,
            d.Borrar ? FileOptions.DeleteOnClose | FileOptions.Asynchronous : FileOptions.Asynchronous);

        return Results.File(archivo, "application/zip", d.Nombre);
    });

// PDF de los archivos SAT de una empresa: cif, opinion-sat, opinion-imss o declaracion-{id}.
api.MapGet(
    "/empresa/{empresaId:long}/archivos-sat/{clave}",
    (long empresaId, string clave, bool? descargar,
     CFDIManager.Web.Services.Cif.ConstanciaFiscalService constancias,
     CFDIManager.Web.Services.Cif.ArchivosSatService archivos, HttpContext http) =>
    {
        string? ruta = clave switch
        {
            "cif" => constancias.RutaPdf(empresaId),
            "opinion-sat" => archivos.RutaOpinion(empresaId, "SAT"),
            "opinion-imss" => archivos.RutaOpinion(empresaId, "IMSS"),
            _ when clave.StartsWith("declaracion-") => archivos.RutaDeclaracion(empresaId, clave["declaracion-".Length..]),
            _ => null
        };

        if (ruta is null)
            return Results.NotFound();

        Bitacora.Registrar(descargar == true ? TipoMovimiento.Salida : TipoMovimiento.Consulta, "Empresas",
            descargar == true ? "Descargar archivo" : "Abrir PDF", Path.GetFileName(ruta), empresaId);

        // Con el nombre del archivo: al guardarlo desde el navegador no queda como "cif.pdf".
        var disposicion = new Microsoft.Net.Http.Headers.ContentDispositionHeaderValue(descargar == true ? "attachment" : "inline");
        disposicion.SetHttpFileName(Path.GetFileName(ruta));
        http.Response.Headers.ContentDisposition = disposicion.ToString();

        return Results.File(File.ReadAllBytes(ruta), "application/pdf");
    });

// PDF guardado de un comunicado o una notificación del Buzón Tributario (comunicados/… o notificaciones/…).
api.MapGet(
    "/empresa/{empresaId:long}/buzon/{carpeta}/{archivo}",
    (long empresaId, string carpeta, string archivo) =>
    {
        if (CFDIManager.Web.Services.Sat.BuzonTributarioSat.RutaPdf(empresaId, carpeta, archivo) is not string ruta)
            return Results.NotFound();

        Bitacora.Registrar(TipoMovimiento.Consulta, "Buzón tributario", "Abrir PDF", $"{carpeta}/{archivo}", empresaId);
        return Results.File(File.ReadAllBytes(ruta), "application/pdf");
    });

api.MapGet(
    "/logos/{rfc}",
    (string rfc, CatalogoLogosService logos) =>
        logos.Leer(rfc) is byte[] imagen
            ? Results.File(imagen, logos.TipoContenido(rfc)!)
            : Results.NotFound());

// Resumen para la CGA Intranet (mismo servidor). Sin cookie de sesión: solo desde este equipo y con la clave
// Intranet:ClaveResumen; si no, 404 como si no existiera. Ver ResumenIntranetService.
app.MapGet(
    "/interno/intranet/resumen",
    (string? correo, HttpContext http, CFDIManager.Web.Services.Intranet.ResumenIntranetService resumen) =>
    {
        if (!resumen.Autorizado(http))
            return Results.NotFound();

        return resumen.Obtener(correo ?? "") is { } datos
            ? Results.Json(datos)
            : Results.Json(new { encontrado = false }, statusCode: StatusCodes.Status404NotFound);
    });

// PDF (opinión SAT o IMSS, o documento del Buzón) o ZIP de e.firma / CSD de una empresa del usuario, para la CGA
// Intranet. Mismas reglas que el resumen. La intranet manda en X-Intranet-Equipo la IP de quien descarga, para que la
// Bitácora muestre su equipo y no "Servidor".
app.MapGet(
    "/interno/intranet/pdf",
    (string? correo, long empresaId, string? clave, string? archivo, HttpContext http,
     CFDIManager.Web.Services.Intranet.ResumenIntranetService resumen) =>
    {
        if (!resumen.Autorizado(http))
            return Results.NotFound();

        if (System.Net.IPAddress.TryParse(http.Request.Headers["X-Intranet-Equipo"].ToString(), out System.Net.IPAddress? ip))
            Bitacora.Actual = BitacoraWeb.Contexto(http.User, (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString());

        if (resumen.ObtenerArchivo(correo ?? "", empresaId, clave ?? "", archivo) is not { } a)
            return Results.NotFound();

        return Results.File(a.Contenido, a.Tipo, a.Nombre);
    });

// Indicadores económicos de Riesgo fiscal (los mismos de la cinta de SharePoint) para la cinta de la CGA Intranet.
// Mismas reglas que el resumen: solo desde este equipo y con la clave.
app.MapGet(
    "/interno/intranet/indicadores",
    (HttpContext http, CFDIManager.Web.Services.Intranet.ResumenIntranetService resumen,
     CFDIManager.Web.Services.Indicadores.IndicadoresEconomicosService indicadores) =>
    {
        if (!resumen.Autorizado(http))
            return Results.NotFound();

        return Results.Json(CFDIManager.Web.Services.Indicadores.IntranetSharePointService.Renglones(indicadores.Leer(), DateTime.Today));
    });

// Serie mensual del INPC para la calculadora de actualización y recargos de la CGA Intranet: el mismo formato que el
// inpc.json que se sube a SharePoint ({ actualizado, inpc: [{ mes: "yyyy-MM", valor }] }). Mismas reglas que el resumen.
app.MapGet(
    "/interno/intranet/inpc",
    (HttpContext http, CFDIManager.Web.Services.Intranet.ResumenIntranetService resumen,
     CFDIManager.Web.Services.Indicadores.IndicadoresEconomicosService indicadores) =>
    {
        if (!resumen.Autorizado(http))
            return Results.NotFound();

        CFDIManager.Web.Services.Indicadores.IndicadoresGuardados datos = indicadores.Leer();
        List<CFDIManager.Web.Services.Indicadores.ValorIndicador> serie =
            datos.Series.GetValueOrDefault(CFDIManager.Web.Services.Indicadores.IndicadoresEconomicosService.Inpc) ?? [];
        return Results.Json(new
        {
            actualizado = datos.Actualizado,
            inpc = serie.OrderBy(v => v.Fecha)
                .Select(v => new { mes = v.Fecha.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture), valor = (double)v.Valor }),
        });
    });

app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

double limiteApagado = app.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<HostOptions>>().Value.ShutdownTimeout.TotalSeconds;
ILogger registroApagado = app.Logger;

try
{
    app.Run();
}
catch (OperationCanceledException) when (app.Lifetime.ApplicationStopping.IsCancellationRequested)
{
    // El apagado pasó del límite (HostOptions.ShutdownTimeout) y el servicio de Windows lanza esta excepción: antes
    // tumbaba el proceso (Application Error en el Visor de eventos). Se sale limpio; MedidorApagado ya anotó qué tardó.
    try
    {
        registroApagado.LogWarning("El apagado pasó de {Segundos} s; se cerró sin esperar lo que faltaba.", limiteApagado);
    }
    catch (ObjectDisposedException)
    {
        // El registro ya se cerró con la app.
    }
}

static void RegistrarCfdi(string formato, bool? descargar, AdminXmlFilaDto cfdi, long empresaId) =>
    Bitacora.Registrar(descargar == true ? TipoMovimiento.Salida : TipoMovimiento.Consulta, "CFDI",
        $"{(descargar == true ? "Descargar" : "Abrir")} {formato}", $"UUID {cfdi.Uuid}", empresaId);

static string CadenaPostgres(IConfiguration configuration) => ConexionPostgres.Cadena(configuration);

