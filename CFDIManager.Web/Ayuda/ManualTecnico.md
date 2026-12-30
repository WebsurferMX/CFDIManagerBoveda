# Manual técnico

Cómo está hecho CFDI Manager, dónde vive cada cosa, cómo se publica y cómo se lleva la bitácora de cambios. Es para
quien mantiene el sistema; solo lo ve el **Administrador**. Arriba están también la
[bitácora de cambios](Historial_CFDIManagerBoveda.md#8-bitácora-de-cambios-desde-el-711) y las guías técnicas, leídas
directamente de la carpeta `Documentacion` del repositorio.

## Componentes

| Proyecto | Qué es |
|---|---|
| `CFDIManager.Web` | La aplicación: Blazor Server en .NET 10, MudBlazor 9 con Bootstrap/Tabler, Identity para usuarios. Pantallas en `Components\Pages`, lógica en `Services` |
| `CFDIParser` | Biblioteca: lector de XML de CFDI (`XmlCfdiParser`), modelos y acceso a PostgreSQL con Npgsql (`PostgreSqlRepository`, repartido en archivos `PostgreSqlRepository.<tema>.cs`) |
| `CFDIManager.Escritorio` | App de Windows: WPF + WebView2 que abre la web de un servidor (modo Servidor) o la corre en la misma PC con PostgreSQL portátil (modo Local). Instalador y actualizaciones con Velopack |

Código en GitHub `WebsurferMX/CFDIManagerBoveda` (rama `main`, **repositorio público**: nunca se suben contraseñas,
`appsettings.Production.json`, Storage ni respaldos). La solución es `CFDIManager.slnx`. Los instaladores y las
actualizaciones de la app de escritorio están, desde la 0.1.20, en el repositorio público aparte
`WebsurferMX/CFDIManager-Descargas`, para poder hacer privado el del código.

Bibliotecas principales: QuestPDF (PDF y la imagen del resumen; licencia Community mientras la facturación anual sea
menor a 1 millón de USD), ClosedXML (Excel), MailKit (correo), PdfPig (lectura de la constancia fiscal), QRCoder,
HtmlAgilityPack, Markdig (manuales).

## Formas de instalación

| Instalación | Cómo corre | Dirección | Datos |
|---|---|---|---|
| **Servidor** | Servicio de Windows `CFDIManager` (SYSTEM, inicio automático) en `C:\CFDIManager` | Puerto 5000, en la red o por Tailscale | Base `cfdi_manager` del PostgreSQL del equipo; Storage en `C:\CFDIManagerDatos\Storage` |
| **Escritorio, modo Servidor** | `CFDIManagerEscritorio.exe` abre la web del servidor en WebView2 | La del servidor (lista en orden; usa la primera que responde) | En el servidor |
| **Escritorio, modo Local** | La app arranca `web\CFDIManager.Web.exe --Modo=Escritorio` y PostgreSQL portátil (`pgsql`) | Web en 127.0.0.1:5180; PostgreSQL en 127.0.0.1:5433 o el siguiente libre | Carpeta de datos elegida en el asistente (por omisión `C:\CFDIManagerDatos`): `PostgreSQL`, `Storage`, `Logs` |

`--Modo=Escritorio` (`Services\ModoApp.cs`) quita HTTPS y HSTS, protege las llaves con DPAPI del equipo y, si la base
no existe, la crea con `Services\Esquema\esquema_inicial.sql`. Como las llaves con DPAPI solo sirven en esa PC, el
respaldo con contraseña las lleva en `llaves.cifradas` y la restauración las vuelve a proteger en la PC destino (ver
[Guía de escritorio](Guia_Escritorio.md)). La carpeta de datos no puede llevar acentos ni ñ; con un usuario de Windows
con acento, `ServidorLocal.CrearClusterAsync` corre `initdb` con `-L` a una copia de `pgsql\share` en ruta sin acentos.

## Base de datos

PostgreSQL, base `cfdi_manager`. Tablas principales:

| Grupo | Tablas |
|---|---|
| Comprobantes | `cfdi` (un renglón por CFDI y empresa), `cfdi_conceptos`, `cfdi_impuestos`, `cfdi_impuestos_globales`, `cfdi_relacionados`, `cfdi_verificados`, `cfdi_importaciones`, `personas_fiscales` (emisores y receptores), `storage_archivos` (índice de la carpeta de XML) |
| Empresas | `empresas`, `empresas_sat` (e.firma, CIEC, descarga automática), `empresa_certificados`, `empresas_sinube` |
| SAT | `sat_solicitudes`, `sat_paquetes`, `sat_descargas`, `sat_metadatos`, `sat_metadatos_periodos`, `sat_cierres`, `efos_sat`, `efos_sat_cargas` |
| Usuarios | `usuarios`, `roles`, `usuario_roles`, `usuario_empresas`, `usuario_tareas_denegadas` |
| Otros | `configuracion_app` (ajustes clave–valor), `configuracion_correo`, `correos_enviados`, `sinube_envios`, `bitacora_movimientos`, `respaldos`, `proteccion_llaves`, `diot_proveedores` (copia del catálogo de proveedores de SINUBE para la DIOT) |

**Cambios a la base sin migraciones destructivas.** Las tablas y columnas nuevas se crean solas al arrancar o al usar
la pantalla, con `CREATE TABLE IF NOT EXISTS` y `ALTER TABLE … ADD COLUMN IF NOT EXISTS` en los métodos
`Asegurar…` del repositorio (por ejemplo `AsegurarTablasAdministracionXml`). Un dato que sale del XML y se agrega
después (como `cfdi.fecha_pago_nomina`) se guarda como `NULL` y se llena leyendo el XML la primera vez que se
necesita. Si cambian las tablas básicas, se regenera `esquema_inicial.sql` con
`pg_dump --schema-only --no-owner --no-privileges` para las instalaciones nuevas del modo Local.

**Periodo de trabajo.** Por empresa, en `configuracion_app` con clave `periodo_trabajo:<empresa_id>` (`yyyy-MM` para
mes fijo, vacío para automático). Lo lee y guarda `PeriodoTrabajoService` (`De(empresaId)` → `PeriodoEmpresa`, caché de
1 minuto). La clave general `periodo_trabajo` de antes se copia a las empresas sin periodo propio al primer uso y queda
vacía.

## Storage

Carpeta de datos de archivos, fuera de la del programa. En el servidor es `C:\CFDIManagerDatos\Storage` y se define por
equipo en Herramientas → Storage (clave `carpeta_storage:<EQUIPO>` en `configuracion_app`).

| Carpeta | Contenido |
|---|---|
| `XML\<RFC>\Emitidos\|Recibidos\AAAA\MM` | Los XML de cada empresa (también `Propios` y `NoIdentificados`) |
| `Adendas` | XML con adenda bajados de SINUBE (fuera de la sincronización) |
| `Certificados\<RFC>` | e.firma (`.cer` y `.key`); el sello digital en la subcarpeta `CSD` (`empresas_sat.csd_*`, contraseña cifrada como la de la e.firma) |
| `Cif`, `CSF`, `ArchivosSat` | Constancias, opiniones de cumplimiento y declaraciones |
| `SatDescargas` | Paquetes de la descarga masiva del SAT |
| `Logos` | Logo por RFC para los PDF |
| `Reportes`, `ZIP`, `Renombrados`, `Azulejeras` | Archivos generados por la app |
| `Llaves` | Llaves de cifrado (si no hay `CFDI_CLAVE_MAESTRA`) |
| `Temporal`, `Diagnostico` | Trabajo temporal |

La base guarda la ruta de cada XML. **Actualizar índice** (y la pasada automática) registra los XML nuevos o
cambiados de la carpeta de la empresa; clasifica emitido o recibido por el RFC de dentro del XML, no por la carpeta.

## Procesos en segundo plano

| Proceso | Cuándo | Qué hace |
|---|---|---|
| Sincronización de Storage (`SincronizacionStorageHostedService`) | 10 s después de arrancar y cada `SincronizacionStorage:Minutos` (10) | Lee las carpetas de XML y registra lo nuevo |
| Descarga automática del SAT (`DescargaAutomaticaSatHostedService`) | Cada 30 min; ventanas en `DescargaAutomaticaSat:Horarios`; cierre de mes los días 1 a `DiasCierre` | Verifica solicitudes, descarga paquetes y pide los periodos que faltan (se pausa en Herramientas) |
| Respaldo (`RespaldoHostedService`) | Lunes a viernes a la hora de Herramientas → Respaldo (servicio y app de escritorio) | ZIP con `respaldo.json`, `pg_dump`, `llaves.cifradas` (si hay contraseña) y Storage; diarios y uno mensual. Restaurar: `RestauracionService` (solo escritorio) |
| Adendas de SINUBE (`AdendasSinubeHostedService`) | Periódico | Baja de SINUBE los XML con adenda |
| Validación SAT (`ValidacionSatSegundoPlano`) | Al pedirla | Valida estado SAT por lotes sin bloquear la pantalla |
| Envíos a SINUBE (`EnvioSinubeSegundoPlano`) | Al importar o subir | Envía clientes, proveedores, sin folio y azulejeras; las pantallas solo se conectan al avance (`Cambio`). Un envío por empresa y lado (clientes / proveedores). Vive en memoria: al apagar el servicio se detiene y no se reanuda solo; lo aceptado ya está en `sinube_envios` |

## Seguridad

- **Usuarios**: ASP.NET Identity. Contraseña de 8+ caracteres con mayúscula, minúscula y número; bloqueo 15 min tras 5
  intentos; la sesión se cierra tras `Sesion:MinutosInactividad` (30).
- **Roles**: Administrador, Supervisor, Contador, Consulta (`Services\Seguridad\Permisos.cs`).
- **Tareas**: cada opción del menú, cada herramienta y cada reporte de Administración de XML es una tarea
  (`Services\Seguridad\Tareas.cs`); el rol es el tope y al usuario se le pueden quitar (`usuario_tareas_denegadas`).
  Las páginas usan la política `Tarea:<clave>`; el Manual técnico, el rol Administrador. El orden de `Tareas.Catalogo`
  es el del menú lateral; `DivisorAntes = true` dibuja una línea antes de la opción (solo si el usuario la ve) y
  `Opciones` la vuelve submenú con el mismo permiso (Administración de XML, DIOT). Una `OpcionMenu` con sus propias
  `Opciones` es un tercer nivel (`NavMenu.Opcion`, grupo abierto si la ruta es de alguno de sus hijos): Administración de
  XML → Nómina → Trabajadores, Visor de nómina y Cierre de mes; `NavMenu.Opcion` es recursivo, así que Trabajadores es un
  grupo más (Descarga y Consulta). La sangría del tercer nivel está en `layout.css`.
  Un **menú contenedor** (`MenuContenedor`, `Tarea.Menu`; hoy solo `Tareas.MenuSat`) agrupa varias tareas, cada una con su
  permiso: se pinta en el lugar de su primera tarea y se ve con la política `Menu:<clave>` (`MenuHandler`: al menos una de sus
  tareas). El logo del SAT es la clase falsa `bi-sat` de `layout.css` (como `bi-buzon`).
- **Facturas a la propia empresa**: `AlertaCfdiPropios` (Resumen) lista los CFDI con `emisor_id = receptor_id`, sin
  traslados ni cancelados, de las empresas del usuario. `cfdi.propio_revisado_por` guarda quién lo revisó (null = se avisa).
- **Bitácora de movimientos**: tabla `bitacora_movimientos`, que la app solo agrega y consulta (sin purga). Todo pasa por
  `Bitacora.Registrar` o `Bitacora.RegistrarAsync` (`CFDIParser\Services\Bitacora.cs`; la segunda envuelve la operación y
  anota también si falla o se cancela). El usuario sale de `Bitacora.Actual` (`AsyncLocal`): lo pone `CircuitoBitacora` en
  cada acción de la pantalla y el middleware de `Program.cs` en las peticiones HTTP; los `Task.Run` lo heredan y, sin él,
  queda como `Sistema (automático)`. Guarda el nombre de usuario y el RFC como texto, sin llaves foráneas. Si no se puede escribir,
  el error va al registro de la app y la operación sigue. Las descargas en base64 usan `JS.DescargarArchivoAsync`
  (`BitacoraWeb.cs`), nunca `descargarArchivoBase64` directo. Al agregar una salida nueva hay que registrarla, sin
  contraseñas ni el cuerpo de los correos.
- **Empresas por usuario**: `usuario_empresas` (el Administrador ve todas).
- **Contraseñas guardadas** (CIEC, e.firma, SMTP, SINUBE): cifradas con Data Protection. Con la variable
  `CFDI_CLAVE_MAESTRA` las llaves van cifradas en `proteccion_llaves` (la misma clave en todos los equipos); sin ella,
  en `Storage\Llaves` con DPAPI (en otro equipo hay que recapturarlas).
- **Secretos del servidor** en `C:\CFDIManager\appsettings.Production.json` (contraseña de PostgreSQL y clave maestra;
  solo SYSTEM y Administradores; no se sobrescribe al actualizar).
- **e.firma en Empresas → General** (`Components\Empresas\ArchivosSatPanel.razor`): el certificado se lee de
  `Storage\Certificados\<RFC>\<RFC>.cer` (`CertificadosEmpresa`) y se pinta como la ventana Certificado de Windows
  (estilos `wc-*`). Se relee al cambiar de empresa y también cuando cambian RFC, `TieneFiel` o la vigencia (alta o
  reemplazo de la e.firma). **Descargar e.firma** (`DescargarFiel`) arma un ZIP con `<RFC>.cer` y `<RFC>.key` (sin la
  contraseña) en `DescargasTemporales.CarpetaTemporal` y lo baja por `GET /api/descargas/{token}`: token de un solo
  uso, del mismo usuario, y el temporal se borra al bajarlo. **Correo** adjunta el mismo ZIP (`ZipFiel`) en
  `EnviarCorreoModal`, sin proponer ni recordar destinatarios. Disponible para todo usuario que ve la empresa.
- **Empresa activa** (`Components\Layout\EmpresaSelector.razor`): al abrir, la lista se desplaza a la empresa activa
  (`wwwroot\js\listas.js`, `mostrarOpcionLista`: mueve solo el `ul`, centrada al abrir y lo justo con ↑ ↓) y la marca
  en amarillo (`li.activa`). En Empresas, `EditarEmpresa` vuelve activa la empresa que se abre (si está activa).

## Configuración

| Clave (`appsettings.json`) | Para qué |
|---|---|
| `ConnectionStrings:PostgreSQL` | Conexión a la base |
| `AppSettings:CarpetaXml` | Carpeta de XML dentro de Storage (`Storage\XML`) |
| `DescargaAutomaticaSat:Horarios`, `VentanaDias`, `DiasCierre` | Descarga automática del SAT |
| `Sesion:MinutosInactividad`, `Sesion:PermitirRecordarme` | Sesión |
| `SincronizacionStorage:Minutos` | Cada cuánto se leen las carpetas de XML |

Variables de entorno: `CFDI_CLAVE_MAESTRA` (servidor). Solo para pruebas de la app de escritorio:
`CFDI_ESCRITORIO_WEB`, `CFDI_ESCRITORIO_PGSQL`, `CFDI_ESCRITORIO_ADMIN_PASSWORD`, `CFDI_ESCRITORIO_ACTUALIZACIONES`.

## Publicación

| Qué | Cómo | Detalle |
|---|---|---|
| Servicio del servidor | `pwsh -File .\herramientas\Actualizar-Servicio.ps1` | Compila, pide UAC, detiene el servicio (si en 60 s no se detiene, cierra su proceso), copia a `C:\CFDIManager` sin tocar configuración ni datos y lo arranca. Espera el resultado leyendo `actualizar.log`, no con `-Wait`. Ver [Publicar el servicio](Guia_Publicacion_Servicio.md) |
| Servidor nuevo | `herramientas\Instalar-Servicio.ps1` | Instalación por primera vez |
| App de escritorio | Subir `VersionPrefix` (y la etiqueta `VersionSuffix`: vacía = estable, `rc.N`, `beta.N`, `alpha.N`) en `Directory.Build.props` y `pwsh -File .\herramientas\Publicar-Escritorio.ps1 -Subir` | GitHub Releases con la etiqueta `escritorio-v<versión>`; las apps instaladas la toman solas. Ver [App de escritorio](Guia_Escritorio.md) |

Para confirmar qué versión corre: menú del usuario → **Acerca de** (versión única de `Directory.Build.props` con su etiqueta de estabilidad, commit y fecha de la web; versión de la app de
escritorio y su modo).

## Herramientas del repositorio

| Script | Para qué |
|---|---|
| `herramientas\Actualizar-Servicio.ps1` | Publicar la web en el servicio |
| `herramientas\Instalar-Servicio.ps1` | Instalar el servicio en un equipo nuevo |
| `herramientas\Publicar-Escritorio.ps1` | Armar el instalador de la app de escritorio y publicarlo (`-Subir`) |
| `herramientas\Diagnostico-Equipo.ps1` | Revisar si un equipo está listo (.NET, PostgreSQL, base, Storage); solo lee |
| `herramientas\Capturas-Manual\Capturas-Manual.ps1` | Volver a tomar las capturas del manual con la empresa de demostración (datos ficticios) |
| `herramientas\Logo\Generar-Logos.ps1` | Generar logos, favicon e íconos desde la imagen original (correr con `powershell`, no `pwsh`) |

## Logo y colores

El original es `CFDIManager.Web\logos\CFDI_Manager.jpg` (fondo blanco). `Generar-Logos.ps1` vuelve el fondo
transparente y genera:

| Archivo | Dónde se usa |
|---|---|
| `wwwroot\img\logo-cfdi-manager.png` | Encabezado del menú lateral (abierto) |
| `wwwroot\img\logo-marca.png` | Menú contraído, login, Cambiar contraseña, Acerca de |
| `wwwroot\favicon.png`, `favicon.ico`, `img\apple-touch-icon.png` | Pestaña del navegador y celulares |
| `Services\Correo\logo-correo.png` | Encabezado de los correos: recurso incrustado que `CorreoService` adjunta en línea (`cid:logo-cfdi-manager`) cuando el HTML lo usa |
| `Services\Correo\Microsoft365OAuthService.cs` | **Conectar con Microsoft 365** (cuentas con MFA, sin contraseña): OAuth 2.0 con el flujo de código de dispositivo de Entra ID (`/devicecode` y `/token` en `login.microsoftonline.com/{tenant}/oauth2/v2.0`, alcance `offline_access https://outlook.office.com/SMTP.Send openid profile email`), porque la app se abre por http://IP y Entra solo acepta redirecciones https. Cliente público, sin secreto; `correo_m365_tenant` y `correo_m365_cliente` en `configuracion_app` (Herramientas → Correo del sistema). `CorreoService.ConectarMicrosoft365` guarda `autenticacion = 'M365'` y el refresh token cifrado (`dp:`) en `oauth_token` de `usuario_correo` o `configuracion_correo`; al enviar, `SaslMechanismOAuth2` con un token de acceso nuevo y el refresh token rotado se guarda solo si no cambió entretanto (`RenovarTokenCorreo`). Guía para el Administrador en el Manual (Registrar la aplicación en Microsoft Entra) |
| `Services\Correo\HtmlCorreo.cs`, `Components\Shared\EditorCorreo.razor`, `wwwroot\js\editor-correo.js` | Clases reutilizables para cualquier correo con formato (tomadas de CFDISender). `EditorCorreo`: editor `contenteditable` (negritas, tamaño, color, alineación, listas, imágenes pegadas o insertadas como data URI; `ImagenConTexto` = logotipo a la izquierda, texto a la derecha; `Pie` = firma de muestra; `ObtenerHtmlAsync` lee el HTML por stream). `HtmlCorreo`: `Sanitizar` (lista blanca de etiquetas y atributos, HtmlAgilityPack), `ATexto`, `DesdeTexto`, `ImagenesEnLinea` (data URI → `cid:`, lo usa `CorreoService` al enviar). Herramientas → Correo del sistema guarda `correo_mensaje_html`, `correo_cc` y `correo_firma_html` en `configuracion_app` y Mi correo los del usuario en `usuario_correo` (vacíos: los del sistema); `Contenido.Firma` lleva la del usuario que envía; `PlantillaCorreo` usa la firma como pie de todos los correos (sin firma, `correo_pie` en texto) y `Contenido.CuerpoHtml` para el mensaje con formato. `EnviarCorreoModal`: `MensajeSugerido` null = el mensaje guardado |
| `CFDIManager.Escritorio\app.ico` | Ejecutable, ventanas, bandeja e instalador (`vpk --icon`); se ve en los equipos al publicar una versión nueva |

Colores de la marca: azul marino `#113859` (menú, barra de los correos, Empresas, Excel de asignaciones) y verdes
`#7cb342` / `#8bc34a` (línea del encabezado del menú y opción activa). El menú y los colores de cada ícono están en
`wwwroot\css\layout.css`; los íconos se colorean por su clase `bi-*` de `Services\Seguridad\Tareas.cs`, así que si
cambia el ícono de una tarea hay que cambiar su línea en el CSS. Tema oscuro: fondo `#151d29` (`app.css`,
`layout.css`, `CfdiConsulta.razor.css` y `TemaUi.cs`).

### Estilo compacto reutilizable

Las piezas comunes de las pantallas viven en `wwwroot\css\tarjetas.css` (global) para no repetirlas en el CSS
aislado de cada página:

| Pieza | Uso |
|---|---|
| `Components\Shared\KpiMini.razor` | Indicador compacto: `Titulo`, `Valor`, `Icono`, `Tono`, `Detalle`, `Ayuda` (tooltip), `IconoContenido` (un logo en lugar del ícono) y `Tamano="mediano"` |
| `.kpis-mini` | Fila de indicadores; `align-items: stretch` deja todos de la misma altura |
| `.kpis-medianos` / `.kpi-mediano` | Tamaño mediano del mismo KPI (mismos tonos `k-*`): ícono de 2.2 rem, valor de 1.2 rem; en el contenedor (`kpis-mini kpis-medianos`) reparte los KPI en toda la fila (`flex: 1 1 170px`). Lo usan los KPI de Empresas |
| `.pestanas-color` / `.pestana-color` | Pestañas con degradado; el color va en `--tab` y la abierta lleva `activa` (o `active`) |
| `.card.tarjeta-color` | Tarjeta de borde fino con línea superior y encabezado en el color de `--tono` |
| `[data-tip]` / `.tips-izquierda` | Tooltip propio (el `title` nativo no sale en botones deshabilitados); arriba o a la izquierda |
| `.seccion-tab`, `.cabecera-tab`, `.separador-tab` | Títulos de sección dentro de una pestaña |
| `.pagina-fichas`, `.encabezado`, `.empresa-chip`, `.chip-*`, `.boton` | Encabezado de una línea, etiquetas y botones compactos |

Los textos de ayuda no van en párrafos en pantalla: van en el `title` de la ⓘ del encabezado o en `data-tip`. El CSS
aislado (`.razor.css`) gana en especificidad a las clases globales; para estilizar un componente hijo usa `::deep`.

## Constancia y opinión del SAT

`Services\Sat\DescargaArchivosSatService.cs` baja la constancia de situación fiscal y la opinión de cumplimiento con
la CIEC guardada de la empresa, por dos caminos:

- **SAT Móvil** (`SatMovilCliente`, sin captcha): API de la app del SAT; botones **Descargar CSF del SAT** y
  **Descargar del SAT** de Empresas → General y **Descargar CSF** de la lista.
- **Portal del SAT con captcha** (`PortalSatDocumentos`, segunda opción cuando el SAT Móvil no responde): botones
  **CSF con captcha** y **Con captcha**; el panel se abre solo si falla el SAT Móvil. Constancia: la aplicación de
  "Reimprime tus acuses del RFC" (la que wwwmat carga en su marco). Entra por
  `rfcampc.siat.sat.gob.mx/app/seg/cont/accesoC?url=/PTSC/IdcSiat/autc/ReimpresionTramite/ConsultaTramite.jsf` (login
  `login.siat.sat.gob.mx`, `id=mat-ptsc-totp`) → `Disparador.jsf` → `ConsultaTramite.jsf?idSessionBit=…` (segundo
  login `rfcampc_PTSC`, que pasa solo con la sesión abierta). El botón **Generar Constancia** es ajax de PrimeFaces:
  se manda la petición parcial (`javax.faces.partial.ajax`, `Faces-Request: partial/ajax`) y luego se abre
  `/PTSC/IdcSiat/IdcGeneraConstancia.jsf`, que entrega el PDF, igual que el `window.open` del navegador. No funcionan:
  accesoC directo a IdcGeneraConstancia.jsf ("NO SE OBTUVIERON TODOS LOS DATOS DE SESION … ECOE3"), ConsultaTramite.jsf
  sin `idSessionBit` ("Faltan datos en la sesión") ni la página de wwwmat (pasa por `/app/seg` y `lanzador.jsf`, que
  rechaza la entrega SAML2 con error.seg.0001). Opinión: `ptsc32d.clouda.sat.gob.mx/?/reporteOpinion32DContribuyente`
  (login `loginda.siat.sat.gob.mx`, `id=ciec`, OAuth). La pantalla de la opinión es una aplicación Angular (single-spa); el PDF se pide como ella, por JSON con la sesión de cookies: `POST Autorizacion/ConsultarEncabezado` (`IdCorrelacion` GUID → `RfcUsuario`, `RfcCorto`) y `POST RespuestaCompleta/ObtenerRespuestaCompletaPdf` (`canal` G, `ip` 127.0.0.1, `tipoConsulta` COMPLETA, `tipoReporte` 32D, `rfc`/`usuario`, `rfcCorto` → `ContenidoBase64`; si falla, `Respuesta.Mensaje`). Diagnóstico: `opinion-4-encabezado.json`, `opinion-5-pdf.json` (sin el base64 completo). El formulario del login (`Ecom_User_ID`, `Ecom_Password`,
  `userCaptcha`) es el mismo de declaraciones; el primer GET al login a veces regresa vacío y se repite. Tras el login
  se envían los formularios automáticos y se busca el PDF: respuesta PDF, base64 `JVBERi0` en la página, iframe, embed
  o liga, o el botón "Generar…/Descargar…" del formulario (JSF). Formularios automáticos: solo en páginas cortas
  (SAML, form_post), nunca los JSF (`javax.faces.ViewState`) ni los que tienen `onsubmit`; antes se siguen los saltos
  por script (`window.location`), también el que una página grande hace antes del `<html>`. Si la aplicación responde
  `Error.jsf` se entra otra vez una vez. Cada paso se guarda en `Storage\Diagnostico\SatDocumentos` (`constancia-*`,
  `opinion-*`, `*-paso-NN.html`) con sus saltos (`*-saltos.txt`: método, URL, estado, Location y cookies enviadas y
  guardadas con una huella corta, nunca el valor).
- **Portal del SAT con e.firma** (`PortalSatDocumentos.DescargarConFielAsync`, botón **SAT** de constancia y opinión
  cuando la empresa tiene e.firma en Accesos SAT; sin e.firma se usa SAT Móvil). Mismo inicio que con captcha hasta el
  login; de ahí se toma la URL del botón e.firma (`$('#buttonFiel')` → `attr('href', …)`; constancia
  `login.siat.sat.gob.mx/nidp/idff/sso?id=fiel…`, opinión `loginda…/nidp/app/login?id=fiel…&target=…`) y se abre la
  pantalla `certform` (sin captcha; no pasa por los formularios automáticos porque solo tiene campos ocultos). Se manda
  `certform` con `token` = Base64(Base64(`tokenuuid|RFC|número de certificado`) + `#` + Base64(firma RSA-SHA1 en
  Base64)) y `fert` = fin de vigencia en UTCTime (`yyMMddHHmmssZ`), como `x509SAT/js/sat/libs.min.js`. Si el SAT
  regresa a `certform`, el motivo viene en `var error = '…'` (Certificado Revocado, Certificado Caduco). Después, la
  misma entrada a la aplicación y la misma descarga que con captcha. Diagnóstico: `*-1-login.html`, `*-1-efirma.html`,
  `*-2-login.html`.

**Descarga masiva** (pestaña **Descarga SAT** de Empresas, `Components\Empresas\DescargaSatPanel.razor`): recorre
las empresas marcadas una por una y llama a `DescargarOpinionAsync` y/o `DescargarConstanciaAsync` (los mismos del
botón SAT: e.firma o SAT Móvil, sin captcha), con `CancellationToken` para **Detener**. Columna Acceso: `FIEL` si
`empresas_sat` tiene `ruta_cer`, `ruta_key` y `password_key`; `CIEC` si solo `sat_password`; sin ninguno no se puede
marcar. El panel se monta al abrir la pestaña y queda oculto (`hidden`) al cambiar a otra, para que la descarga siga;
al terminar avisa a `Empresas.razor` (`Descargado` → `CargarArchivosSat`) para refrescar opiniones, regímenes y KPI.
La casilla **Opinión IMSS** (desmarcada de inicio) agrega `DescargarOpinionImssAsync` al final de cada empresa; el
panel pasa `ConFiel` por empresa y a las de solo CIEC no se les intenta (`IMSS: sin e.firma`, que solo cuenta como
error si no bajó nada más).

**Exportar listas a PDF y Excel** (`ServicesExportacionExportadorTabla.cs`): la pantalla arma una `TablaExportable`
(título, nombre de archivo, `ColumnaExportable` con `TipoColumna` Texto/Numero/Fecha/Sentido/Clave y ancho opcional
en el PDF, renglones como texto tal como se ven, logos opcionales) y `ExportadorTabla.Excel` o `.Pdf` devuelven
contenido y nombre con fecha; se baja con `descargarArchivoBase64`. Excel: encabezado azul, filtros, primera fila fija,
fechas dd/MM/yyyy como fecha. PDF (QuestPDF): carta horizontal, renglones alternados, "Página N de M". QuestPDF 2026.9
no usa fuentes del sistema: solo Lato (la que trae); pedir otra (Courier, Arial) detiene el PDF. Por eso toda
generación va dentro de `FuentesPdf.Generar(() => Document.Create(...).GeneratePdf())` (`ServicesFuentesPdf.cs`): si
QuestPDF avisa de fuentes faltantes, las anota y vuelve a armar el documento; una fuente distinta de Lato se pide con
`.FontFamily(FuentesPdf.Fuente("Arial"))`, que da Lato si ya se sabe que falta. Lo usan `ExportadorTabla`,
`CfdiPdfService`, `RepresentacionImpresaService` (PDF, vista previa y nómina) y `ResumenImagen`. Mismo arreglo que
ACCloud DocumentStudio (`QuestPdfRenderer.WithFontFallback`), que también genera con QuestPDF. Primero en usarla:
Descarga SAT (`DescargaSatPanel.Exportar`) y la lista de Empresas (`Empresas.razor`, `ExportarLista`; la columna
Usuarios solo para el Administrador).

**Botones con degradado** (`wwwrootcss	arjetas.css`, sección "Botón con degradado"): `.boton.principal` (azul),
`.boton.exito` (verde) y `.boton.degradado` con `--b1`/`--b2` propios o tonos hechos (`.teal`, `.violeta`,
`.naranja`, `.rojo`). Las reglas llevan `:is(html, html[data-theme="dark"])` para ganarle a los `.boton` del tema
oscuro. `.boton-cabecera.principal` (Nueva empresa, `Empresas.razor.css`) repite el mismo degradado.

**Listas compactas**: `.lista-empresas.lista-compacta` (`tarjetas.css`, reutilizable; la usa Descarga SAT) baja el
relleno de las celdas y el interlineado. La lista de Empresas (`.companies-table`, `Empresas.razor.css`) lo hace en su
propia hoja: celdas de .2rem, chips más bajos y botones de acción de 1.6rem.

**Listas de empresas** (`Services\VistaEmpresas.cs`): toda lista de empresas busca y ordena con esta clase, para no
repetir la lógica en cada pantalla. Cada lista crea la suya (`new VistaEmpresas(VistaEmpresas.PorNumero)`, con
`Nombre = e => e.NombreParaMostrar` si enseña el nombre corto), enlaza `Vista.Busqueda` al buscador y pinta
`Vista.Aplicar(empresas)`; los encabezados usan `Vista.ClaseBoton(col)`, `Vista.Ordenar(col)` y `Vista.Icono(col)`
(íconos Tabler). La búsqueda acepta uno o varios números de empresa exactos ("42, 78 94"), RFC, nombre corto y razón
social; `tambien` agrega campos propios (usuarios asignados en Empresas) y un orden propio ("usuario") se resuelve en la
pantalla. Los selectores sin orden usan `VistaEmpresas.Buscar(empresas, texto)`. El **#** de las listas es
`EmpresaId`, también en sus PDF/Excel. La usan Empresas, Periodo de trabajo, Descarga SAT, Herramientas → Descarga SAT,
Analizar SINUBE, Resumen de Administración de XML, Usuarios y el selector de empresa del encabezado.

**Listas que llenan la ventana**: un contenedor con `class="alto-ventana"` (y `overflow: auto`) toma como `max-height`
lo que queda desde su posición hasta el fondo de la ventana, menos `data-alto-margen` (24 px por omisión; mínimo
200 px). Lo hace `wwwrootjslistas.js` al cargar, al cambiar el tamaño de la ventana y con un `MutationObserver`
(cambios de Blazor: pestañas, avisos), sin observar `style` para no ciclarse. Lo usan la lista de Empresas
(`.table-container`) y la de Descarga SAT (`.lista-empresas-marco`); el encabezado de la tabla es `sticky`.

**Opinión IMSS** (botón **IMSS** de la ficha, `DescargaArchivosSatService.DescargarOpinionImssAsync` →
`Services\Imss\BuzonImss.cs`): el Buzón IMSS (`buzon.imss.gob.mx/buzonimss`) está detrás de Imperva, que responde 403 a
un cliente HTTP, así que se maneja Chrome sin ventana (o Edge si no hay Chrome) con Microsoft.Playwright. Login: `/login`
carga en el iframe `#formFirmaDigital` el widget de firma del IMSS
(`firmadigitalssl.imss.gob.mx/firmaElectronicaWeb/widget/chfecyn`); se llenan `#inputRFC`, `#inputCertificado`,
`#inputKey` y `#inputPassword` y se pulsa `#botonValidarCert`. El widget valida la llave en el navegador, la página hace
`POST msbuzonimss-seguridad/v1/login` y lleva a `/imss` (sesión en la cookie `JSESSIONID`). Opinión:
`/opinionCumplimiento/consultaMiOpinion`; el botón Descargar envía el formulario vacío `#form_DescargaCartaOp` por un
manejador de jQuery que se enlaza tarde (como servicio el clic no disparaba nada), así que se hace el mismo POST con
`fetch` desde la página: `POST /descargarCartaOpinionCumplimientoTitular` (multipart vacío) responde JSON (`codigo`, `mensaje`, `documento` = PDF en base64,
`nombreDocumento`, `desSentidoOpinion`, `numTrabajadores`, `fecVigencia`). El PDF se guarda con
`ArchivosSatService.CargarOpinion(..., "IMSS", ...)`. Cada descarga es una consulta nueva en el historial del buzón. Con
Edge sin ventana el login se quedó cargando; por eso va Chrome primero. El buzón es lento e inestable (502 de su nginx,
hasta 67 s del login a `/imss`): la página de entrada se reintenta hasta 3 veces (60 s cada una; a veces se queda en "Buzón IMSS…"), la espera del login es de 3 min y un 5xx se informa como "no está respondiendo". Diagnóstico (captura al fallar):
`Storage\Diagnostico\BuzonImss`.

El componente `Components\Sat\CaptchaSat.razor` sirve a los dos portales: sin parámetros usa el de facturas
(`DescargaCiecService`); con `PedirCaptcha` y `Enviar`, cualquier otro. El texto del captcha se pasa a mayúsculas al
teclear (también en Declaraciones).

## Declaraciones del SAT

`Services\Sat\PortalSatDeclaraciones.cs` (vía `DescargaArchivosSatService`) entra con RFC, CIEC guardada y captcha a
tres portales, cada uno con su sesión. En `Components\Empresas\DeclaracionesTab.razor`, el marco interior `dc-pageframe` con
dos `pestana-color` (Mensuales y anual #ea580c, DIOT #7c3aed) cambia `Vista` (`DECLARACIONES` o `DIOT`) y solo se pinta esa sección; el panel
del SAT (`PanelSatHtml`) va en la sección de su portal y usa `EjercicioSat` (el de DIOT o el de declaraciones).

| Portal | Dirección | Consulta | Acuse |
|---|---|---|---|
| `MENSUAL` | `pstcdypisr.clouda.sat.gob.mx` (WS-Federation) | `/Consulta/Consulta?tipoDocumento=3` → `POST /Consulta/Buscar` (`idDeclaracion` 001) | `/Consulta/RecuperarArchivo?…&tipoDocumento=3` |
| `ANUAL` | `anualpf.clouda.sat.gob.mx` (OpenID en `login.mat.sat.gob.mx`; físicas y morales) | `/Consulta/Consulta?tipoDocumento=3` → `POST /Consulta/Buscar?Length=8` (HTML con paneles); con 3 sale el acuse (`contenedoracuse`), con 1 la declaración completa, que solo se usa si 3 no regresa nada | `/GeneraArchivo/GeneraArchivoPdf?…&uriBlob=` |
| `DIOT` | `pstcdi.clouda.sat.gob.mx` (OpenID, `form_post`) | `/Consulta/Consulta/3` → `/Consulta/Catalogo` → `POST /Consulta/Buscar` (`tipoConcepto` 9006) | `/Consulta/RecuperarArchivo?…&periodo=<IdPeriodo>&tipoConcepto=9006` |

- El login es `loginda.siat.sat.gob.mx` (`id=ciec`, campos `Ecom_User_ID`, `Ecom_Password`, `userCaptcha`). Tras el
  login, `SeguirFormulariosAsync` envía los formularios automáticos (WS-Federation con `wresult`, OpenID con `code`);
  si no quedó en el portal se pide `ep?sid=0` (WS-Federation) o el inicio del portal (DIOT).
- `Buscar` recibe `__RequestVerificationToken` y `data` = JSON en Base64 (`tipoDocumento`, `idDeclaracion`,
  `ejercicio`, … y en DIOT `tipoConcepto`); responde `Declaraciones` como texto con el arreglo JSON.
- **No se envía el formulario del token** (`__AjaxAntiForgeryForm`, o uno con solo `__RequestVerificationToken`): es
  de la pantalla, y enviarlo da 404 en `/Consulta/Consulta` y cierra la sesión en el inicio. En una página que ya trae
  token solo se sigue el regreso de WS-Federation.
- El `HttpClient` no sigue solo los redireccionamientos: el manejador `Redirecciones` los sigue como el navegador y
  anota cada salto (método, URL, estado, `Location`).
- `ArchivosSatService.GuardarDescargada` completa lo que el PDF no traiga con los datos del portal; lo bajado como DIOT
  queda DIOT aunque no se lea el texto. Se omiten los números de operación ya guardados (`TieneOperacion`).
- Diagnóstico en `Storage\Diagnostico\SatDeclaraciones`: `<portal>-1-captcha.html`, `-2-login.html`,
  `-3-consulta.html` (`-3b-inicio.html` si falla), `mensual-4-buscar-<año>.json`, `diot-4-buscar-<año>.json`,
  `anual-4-buscar-<año>-doc<3|1>.html`, y para cada uno `<archivo>-saltos.txt` con los saltos HTTP hasta ese paso.
- La comparación de la tarjeta de DIOT es `DiotBovedaService` (ver [DIOT](#diot)); sin CFDI recibidos en el mes
  (`HayXml`) el Excel se deshabilita.

## Trabajadores de nómina

`Components\Pages\Trabajadores.razor` (Descarga: rutas `administracion-xml/trabajadores/descarga` y la anterior
`administracion-xml/trabajadores`), `Components\Pages\TrabajadoresConsulta.razor` (Consulta:
`administracion-xml/trabajadores/consulta`), ambas con la tarea `administracion-xml`, y
`Services\AdministracionXml\EmpleadosNominaService.cs`. El CFDI de nómina 1.2 no trae el Salario Diario (solo
`SalarioBaseCotApor` y `SalarioDiarioIntegrado`); sale del catálogo de trabajadores del sistema de nómina.

- **Origen**: NominaX → Reportes → **Datos Generales del Empleado** → Descargar `DatosGeneralesEmpleados.csv`
  (Windows-1252; si el archivo es UTF-8 válido, por ejemplo guardado desde Excel, se respeta). Las columnas se ubican por
  su encabezado sin acentos: RFC y Salario Diario son obligatorias; además Número, nombre, CURP, NSS, Registro
  Patronal, Empresa, Nombre Departamento, Nombre Puesto, Empleado Activo, Fecha de Ingreso (solo la fecha, sin zona
  horaria), Salario Mensual y Salario Integrado. El nombre se arma "Nombres Paterno Materno", como en el CFDI.
- **Tabla** `nomina_empleados` (`PostgreSqlRepository.EmpleadosNomina.cs`, `AsegurarEmpleadosNomina` al arrancar):
  llave `(rfc_patron, rfc)`, índice `(rfc_patron, curp)`. El RFC del patrón es el de la empresa activa al importar;
  reimportar actualiza y conserva a los que no vienen en el archivo. La columna `datos` (JSONB) guarda todas las
  columnas del reporte (51) por encabezado en mayúsculas y sin acentos (`EmpleadosNominaService.Normalizar`); en el DTO
  es `EmpleadoNominaDto.Datos`. Si viene vacía se conserva la anterior (`COALESCE`); los importados antes de existir
  la columna la tienen nula.
- **Consulta**: ficha de solo lectura de un trabajador (`Lista[Indice]`, orden por número). Primero, anterior,
  siguiente y último; la búsqueda (número, nombre, RFC o CURP) va a la siguiente coincidencia dando la vuelta, y la
  `datalist` con "número · nombre" salta directo. `D(e, columna, respaldo)` lee de `Datos` y, si falta, del campo
  del DTO. Las fechas `yyyy-MM-ddT…` se muestran dd/MM/yyyy. Si algún trabajador no tiene `Datos`, la barra ofrece
  ir a Descarga.
- **Importar** regresa cuántos se importaron, cuántos tienen Salario Diario y cuántos tienen recibos de nómina emitidos
  por la empresa (`ObtenerRfcsTrabajadoresNomina`). La página avisa de los RFC con recibos que no están en el catálogo.
- **Uso**: `EmpleadosNominaService.Resolver` busca por patrón + RFC (después + CURP) en un `CatalogoEmpleadosNomina`;
  si no está, `Calcular` = percepciones `TipoPercepcion = 001` (gravado + exento) entre `NumDiasPagados`, marcado
  `Calculado`. Lo usan `RepresentacionImpresaService` (recibo PDF: "Salario Diario" o "Salario Diario (calculado)") y
  `AdministracionXmlService` para el reporte general (`ReporteGeneral.Entrada.SalarioDiario` → columnas
  `SalarioDiario` y `OrigenSalarioDiario` de la hoja Nomina; un catálogo por RFC emisor por reporte).
- **Descarga desde NominaX** (`NominaXService.cs`, botón **Descargar de NominaX**): repite con `HttpClient` y
  cookies propias el recorrido de los HAR del 10/12: GET `login.nominax.com/login/` → POST `txtUser`/`txtPassword`/
  `btnLogin` con los campos ocultos (incluye `__RequestVerificationToken`; sin captcha ni segundo factor) →
  `ShellDespachos.aspx` → postback asíncrono (`X-MicrosoftAjax: Delta=true`, `RadScriptManager1=conPanel|…`) del
  `btnLigaCliente` del renglón de la empresa → `Shell.aspx` → `Menu` (elemento "Reportes", `0:9` si no se encuentra) →
  renglón "Datos Generales del Empleado" de `gridReportes` (se elige con `pnlCon__gridReportes_ClientState`) y el
  comando `pnlCon_$gridReportes$ctl00$ctl02$ctl00$ctl01` → GET `ReporteExecute.aspx?rwndrnd=` → GET y POST
  `ReporteExportToFile.aspx` (`btnDownload`) → CSV; luego `btnClose`. NominaX guarda el ViewState en el servidor
  (`__VIEWSTATE` vacío). La empresa y el reporte se buscan **por nombre**, nunca por posición; se verifica que
  `hddEmpresa` sea la elegida y que la columna Empresa del CSV coincida (`Importar(..., empresaEsperada)`); si no,
  no se importa nada. Una sesión nueva por descarga. Cuenta en `nominax_cuenta` (una fila; contraseña cifrada con
  `NominaXPasswordProtector`, propósito `CFDIManager.NominaX`) y nombre de cada empresa en `nominax_empresas`
  (`rfc_patron`, `nombre_nominax`), `AsegurarNominaX` al arrancar. Se capturan en **Empresas → Acceso NOMINAX**
  (`Components\Empresas\AccesoNominaxTab.razor`, pestaña `Nominax`, con **Probar acceso** = `ProbarAcceso`: entra,
  cuenta empresas y páginas y dice dónde está la empresa); el botón NominaX de Trabajadores lleva a
  `configuracion/empresas?tab=Nominax`.
  **Búsqueda de la empresa**: el panel solo muestra el nombre (no hay RFC). Nombres a probar (`Nombres`): el capturado
  en `nominax_empresas`; si no hay, el nombre corto y después la razón social. Se comparan con
  `EmpleadosNominaService.SinRegimen` (sin acentos ni signos, cortando desde la palabra S, SA, SAPI, SAB, SC, AC, SAS,
  SPR o SOFOM: "SPACE BAR S DE RL D ECV" = "SPACE BAR"); primero las iguales y, si no hay, las que contienen el nombre.
  **Paginación**: el panel muestra 10 empresas por página (100 en 10 páginas el 10/12) con el paginador numérico de
  Telerik (`rgNumPart`: 1…8 y "…" para el siguiente grupo); `SiguientePagina` sigue el enlace después de
  `rgCurrentPage` hasta que no hay más (respaldo: `rgPageNext`). `TodasLasEmpresas` las lee todas con su página y
  `AbrirEmpresa` avanza hasta esa página en una sesión nueva.
  Las empresas del panel se ubican por cualquier elemento que dispare `…$ctlNN$btnLigaCliente` (índice del renglón
  `(NN-4)/2`; el renglón puede traer numeración, "1.- EMPRESA", y `hddEmpresa` debe ser su final); los reportes por
  los `tr` `pnlCongridReportes_ctl00__N`. Si coinciden varias empresas que solo
  difieren en un sufijo entre corchetes ("EMPRESA" y "EMPRESA [ASIMILADOS]"), se descargan todas (una sesión cada
  una; `hddEmpresa` debe ser exactamente la elegida) y se importan al mismo RFC patrón; si una descarga falla no se
  importa ninguna. Si no se lee la lista de empresas o de reportes, la página se guarda en
  `Storage\Diagnostico\NominaX` (trae datos de la sesión: borrarla después de revisarla).

## Visor de nóminas

`Services\AdministracionXml\VisorNominaService.cs` (+ `.Dashboard.cs` para el Excel) y
`Components\Pages\VisorNominas.razor` (ruta `administracion-xml/nominas`; tarea `administracion-xml`).

- **Lectura**: `Leer(empresa, año)` toma los recibos de nómina emitidos de diciembre anterior a marzo siguiente
  (`ObtenerNominasEmitidas`), lee cada XML (Complemento Nómina 1.2) y se queda con los de `FechaPago` en el año; los
  cancelados en el SAT y los XML ilegibles se cuentan aparte. Caché de 5 minutos por empresa y año (**Recargar** la
  limpia).
- **Clasificación** (`ReciboNomina`): régimen 05 a 11 = asimilados, el resto sueldos. Percepción 003 = PTU; 022, 023 y
  025 = indemnizaciones; 039 y 044 = jubilaciones; 050 = viáticos (siguen contando en sueldos y además se separan);
  `TotalExento` = suma de `ImporteExento` de todas las percepciones. Deducción 002 = ISR; 101 = ISR de ejercicio
  anterior; 071 y 107 = ajustes al subsidio. Otro pago 002 = subsidio, 004 = saldo a favor compensado, 001 =
  reintegro de ISR. Como el visor del SAT (verificado con AAT040526RQ9, enero-noviembre 2026, al centavo): las
  percepciones con clave después de 053 (p. ej. 055 "festivo laborado") no se suman ni gravadas ni exentas
  (`PercepcionesNoConsideradas`), y las deducciones 006 (incapacidad) y 020 (ausencia) son ajustes a sueldos
  (`AjustesPercepciones`, junto con 073 a 100 y 102 a 106).
- **Totales** (`TotalesNomina`): del año, de un mes o de un trabajador. Para la pestaña **Sueldos, salarios y
  asimilados** (como la declaración anual, datos del retenedor): `ImporteSueldos`/`ImporteAsimilados` = `TotalPercepciones` sin las no consideradas y, en sueldos, menos `AjustesPercepciones`
  de los comprobantes por régimen, `ExentoSueldos`/`ExentoAsimilados`, `IsrSueldos`/`IsrAsimilados`,
  `TrabajadoresNomina`/`TrabajadoresAsimilados` (RFC distintos).
- **ISR enterado** (solo lectura): sale del **visor de comprobantes de nómina del patrón** del SAT
  (`ptscdanvisoret.clouda.sat.gob.mx`; login WS-Federation en `loginda.siat.sat.gob.mx`, formulario `id=ciec`, el mismo
  de la opinión). `PortalSatDocumentos.LeerVisorNominaAsync` entra con la CIEC guardada y el captcha, manda la consulta
  global (`POST /Home/ConsultaInformacion`, `TipoConsulta=0`, `Ejercicio`, como ajax) y la respuesta (pantalla
  `Home/Constancia`, guardada en `Storage\Diagnostico\SatDocumentos\visor-4-consulta-<año>.html`) trae los modales
  `#modalSueldosYSalarios` y `#modalAsimiladosSalarios`. `VisorNominaSat` lee esas tablas ubicando las columnas por
  encabezado (la de asimilados no trae nómina exenta). Se guardan los 12 meses de sueldos tal como vienen (en blanco =
  sin entero) en `configuracion_app`, clave `isr_enterado:<empresa_id>:<año>` (`1=importe;2=importe…`). La misma
  consulta reenvía el formulario "Detalle anual" (`/Home/DetalleAnualCFDIParametros`, campos ocultos cifrados por el SAT,
  tal cual) y las dos respuestas se guardan en `Storage\ArchivosSat\<empresa>\VisorNomina\<año>-consulta.html` y
  `-detalle.html` (`VisorNominaSat.Guardar/Cargar`); Acumulado Anual Total muestra de ahí el periodo, RFC y la tabla
  resumen del SAT (si no hay consulta guardada, la de la bóveda). Del detalle, `VisorNominaSat.LeerArbol` arma `Arbol`
  (`NodoVisorNominaSat`): dentro de `#grupoAnual-Retenedor` cada padre es `div.table_header-title-row` (id X) con su
  total en `#monto-X` y sus hijos en `#panel-X` (hojas `div.table_collapsRows-tcell`: concepto, signo, monto; padres
  anidados en `div.table_nested`), y un elemento pertenece al `panel-*` más cercano; también lee trabajadores,
  comprobantes vigentes, cancelados e información considerada. Si hay árbol del SAT, la pestaña lo muestra con
  `DelSat` (importes como texto del SAT) en lugar de `ArbolAcumulado()`. Del detalle se reenvía también el formulario
  "Detalle mensual" (`/Home/DetalleMensualCFDIParametros`). Los tres PDF del SAT: Acumulado anual (vista anual
  acumulada) con `SolicitudAcumuladoAnual` desde la consulta (`descargaAcumuladoAnual({JSON}, ejercicio, ejercicioJson)`
  → `/GeneraArchivo/GenerarConstanciaJSON`, o `GenerarConstancia` si ejercicio < ejercicioJson, con `documento`);
  Detalle anual con `PdfVisorAsync` desde la pantalla del detalle (`descargaAcumuladoAnual({'Campo': 'cifrado', …})` →
  `GenerarAcumuladoAnualGlobal`); Detalle mensual con `SolicitudDetalleMensual` (`DatosReporte` →
  `GenerarDetalleMensual`). Se guardan `<año>-mensual.html`, `<año>-acumulado-anual.pdf`, `<año>-detalle-anual.pdf` y
  `<año>-detalle-mensual.pdf`, servidos por
  `GET /api/empresa/{id}/visor-nomina/{año}/{reporte}` (`VisorNominaSat.RutaPdf`) para los botones entre las tarjetas.
  La pestaña Detalle mensual lee `<año>-mensual.html` con `DetalleMensualSat.Leer` (`VisorNominaSat.DetalleMensual`,
  también al cargar de disco): encabezado en los `div.table_detail-tbody` (RFC/nombre; trabajadores, vigentes,
  cancelados, información considerada), meses del bloque de `div.table_detail-th`, padres `div#titulos-X` con sus hijos
  en `div#panelSeccion-X` y hojas `div.table_detail-tcell` (celdas: ícono, concepto, total, meses; el signo va en
  `div.col-xs-1` dentro de la celda); cada renglón pertenece al `panelSeccion-*` más cercano. Se pinta con `MensualSat`/
  `FilaSat` (secciones contraídas en `MensualContraidos`) y `VisorNominaService.GenerarExcelMensualSat` da el Excel.
  Sin detalle del SAT, o con **Ver el de la bóveda** (`MensualBoveda`), sigue el detalle armado con los recibos.
  `MensualSat(dm, columna)` y `ColumnasSat`: -1 = TOTAL y meses (Detalle mensual), 0 = solo TOTAL (Acumulado anual con
  Todo el año), 1–12 = solo ese mes (Acumulado de <mes>, ubicado por su abreviatura ENE…DIC en `dm.Meses`; si no
  está, `.vn-ms-sin-mes`). La pestaña Acumulado usa `Anual()` → `MensualSat` o `AnualBoveda()`; el selector de mes
  habilita también los meses que trae el SAT (`MesEnSat`). `VisorNominaSat.Actualizado` es la "Última Actualización"
  del visor (dd/MM/yyyy, de la consulta) y se muestra con `ChipActualizado()`. Asimilados
  queda sin enterado y su diferencia es su ISR retenido.
- **Pestañas** (en tonos verdes, como las nóminas en Administración de XML): Sueldos, salarios y asimilados (la
  principal y la que abre; siempre el ejercicio completo: KPI por grupo, información adicional de viáticos y PTU, y
  dos tarjetas con los 12 meses aunque estén en ceros), Acumulado Anual Total (ejercicio completo: tabla resumen y
  árbol `NodoAcum` de `<details>` nativos que se contraen, con Expandir/Contraer todo; ajustes a percepciones =
  deducciones 006, 020, 073 a 100 y 102 a 106 de los recibos de sueldos, ajuste al subsidio causado = 107, al entregado = 071; los
  ajustes exentos y los del ISR no se pueden identificar en el CFDI y salen en cero), Acumulado anual (sigue el mes
  elegido arriba), Detalle mensual y Trabajadores. Al abrir se elige el mes del periodo de trabajo (`MesInicial`).
- **Traer del SAT (interfaz)**: `BotonSat()` abre y cierra `PanelSat()` (captcha `CaptchaSat` con `LogoSat`, que pinta
  `img/logo-sat.png` con la clase global `.logo-sat-boton` de `tarjetas.css` en lugar del ícono). `TraerIsrSat` guarda
  el ISR enterado, recalcula `ReportesSat()` (PDF en disco), cierra el panel (`SatAbierto = false`) y deja el resultado
  en `SatMensaje`, que `PanelSat()` pinta como chip `.vn-chip-sat` con cerrar. Estilos del visor en
  `VisorNominas.razor.css`: botones `.vn-btn-degradado` (variantes `.vn-btn-teal`, `.vn-btn-esmeralda`, `.vn-btn-gris`;
  `.vn-btn-claro` sobre el encabezado verde), KPI `.vn-kpi` con `--k1`/`--k2`, chips del encabezado
  `.vn-anual-ejercicio`, íconos `.vn-icono-pdf` (rojo Adobe) y `.vn-icono-excel` (verde Excel) sobre placa blanca.
- **Acumulado Anual por Patrón** (Trabajadores): `PostgreSqlRepository.ObtenerPatronesNomina(rfcs, año)` da por RFC del
  trabajador los patrones (`PatronNominaDto`: RFC y nombre del emisor, `empresa_id`) con nómina emitida vigente en el
  año en cualquier bóveda (`cfdi` con `personas_fiscales` del receptor y del emisor; año de `fecha_pago_nomina` o, si
  no hay, de `fecha_emision`). `VisorNominaService.Patrones` lo guarda 5 min por empresa y año; la página filtra con
  `AccesoEmpresasService.ObtenerIdsPermitidosAsync` (null = todas) y pone la empresa activa primero. El botón llama a
  `VisorNominaService.RecibosPorPatron` (los recibos del trabajador con ese emisor en `Leer` de la empresa del patrón) y
  `AcumuladoPatron()` pinta el modal con KPI del contribuyente y del retenedor y el árbol `ArbolPatron` (mismo `Nodo`
  del Acumulado Anual Total). `AbrirAcumPatron` corta los recibos
  a `FechaPago.Month <= fin`: `fin` = mes elegido; con "Todo el año", el `MesFinal` de `VisorNominaSat` de la empresa del
  patrón (`Sat` si es la activa, si no `VisorNominaSat.Cargar`), comparado con `NombreMes`; sin datos del SAT, 12. Si la
  búsqueda de Trabajadores no da nadie en el mes, `FueraDelMes` cuenta los del año y ofrece "Ver todo el año".
- **Excel**: hojas Dashboard (fórmulas sobre las tablas `TblRecibos` y `TblTrabajadores` y el renglón de ISR enterado),
  Detalle mensual, Trabajadores y Recibos; el gráfico se agrega con OpenXML (`AgregarGraficoDashboard`).
- **Nómina recibida** (persona física asalariada): `ObtenerNominasRecibidas` (mismo query que las emitidas, con
  `clasificacion = 'RECIBIDO'`; las dos delegan en `ObtenerNominas`) y `VisorNominaService.LeerRecibidos` (mismo
  lector, caché aparte `visor-nomina-recibida:`). `ObtenerAniosNomina` toma los años de emitidos y recibidos. La página
  carga las dos (`Emitida`, `Recibida`); con las dos muestra el selector Emitida (patrón) / Recibida (trabajador)
  (`VerRecibida`, `CambiarVista`); con una sola, esa (`ModoRecibida`). `NominaRecibida()` pinta KPI, **Por patrón**
  (botón Bóveda → `AbrirAcumPatron` con los recibos recibidos cuando el patrón es la propia empresa; botón SAT →
  `AbrirPatronSat`, la consulta por trabajador del visor del SAT del patrón si es empresa de la app y ya se trajo),
  Detalle mensual y recibos (columna Patrón). `Patrones(…, vista)` lleva la vista en la llave de caché.
  Excel: `GenerarExcelRecibida` (hojas Detalle mensual, Por patrón con `TblPatrones` y Recibos con `TblRecibos`); los
  conceptos del detalle mensual salen de `ConceptosMensuales(conTrabajadores)`, compartido con el Excel del patrón.

## DIOT

`Services\Diot\DiotService.cs` y `Components\Pages\Diot.razor` (rutas `diot/proveedores`, `diot/calcular`, `diot/conciliar`,
`diot/txt`; tarea `diot`).

- **Catálogo**: por `SinubeDatosService.ConsultarAsync` (getpost tipo 3, POST paginado, el acceso de Importación a
  SINUBE): `SELECT proveedor, rfcProveedor, razonSocial FROM DbProveedor`, y los catálogos de la empresa
  `SELECT tipoOperacion, descripcion FROM DbTipoOperacion` y `SELECT tipoTerceros, descripcion FROM DbTipoTerceros`
  (las mismas consultas del portal de SINUBE). El tipo de operación y de tercero del proveedor (pestaña Cuentas →
  DIOT) **no está en `DbProveedor`** (SINUBE: "No puede usar el campo '.tipoOperacion' pues no existe en
  'DbProveedor'"): está en la extensión **`DbProveedor_A`**, cuya llave se llama `cliente` y es el número de
  `proveedor`: `SELECT cliente, tipoOperacion, tipoTerceros, numeroIdFiscal, nombreExtranjero, paisResidencia FROM
  DbProveedor_A`. Si hay registros y ninguno cruza con un proveedor, se marca error en vez de guardar todo vacío.
  Los valores son la clave de los catálogos; el código SAT sale de la descripción ("OTROS" → 85, "PROVEEDOR
  NACIONAL" → 04) o, si no se reconoce, de la clave. Se guarda en `diot_proveedores` (código, "clave · descripción" de
  SINUBE y, para extranjeros, `id_fiscal`, `nombre_extranjero`, `pais_residencia`), reemplazando todo el catálogo de la
  empresa. Los datos del extranjero van a los campos 4 a 6 del TXT.
- **Cálculo** (`CalcularAsync`): primero relee el catálogo; si falla, usa `diot_proveedores` y lo avisa. Los
  comprobantes salen de `ObtenerComprobantesDiot` (recibidos no cancelados: I no PPD y E del mes, P emitidos hasta
  3 meses después) y se lee su XML. Pagos con `FechaPago` en el mes: proporción `ImpPagado / Total` del desglose de la
  factura (buscada por UUID en toda la bóveda con `ObtenerRutasRecibidosPorUuid`); si no está, `ImpuestosDR`; si
  tampoco, estimado al 16 %. Montos a pesos con `TipoCambio` o `TipoCambioP / EquivalenciaDR`. PPD sin complemento
  (`PagosPolizasAsync`): movimientos de `DbPolizaDiot` del mes (aplicados al mes y no aplicados con póliza del mes, sin
  canceladas) y sus UUID de `DbPolizaDetComprobantes` del mismo RFC; si el UUID es una factura PPD de la bóveda, no
  entró ya y ningún complemento leído la paga, se suma su desglose × `min(1, monto / (Total × TipoCambio))` y va a
  Revisiones ("PPD sin complemento"). Si SINUBE no responde, el cálculo sigue sin ellas y lo avisa. La conciliación
  lee las pólizas una vez y se las pasa al cálculo. Notas de crédito
  neteadas contra valor e IVA al 16 % del proveedor. Tipo de operación sin catálogo: 02 si la clave principal empieza
  con 1510, 03 con 8011, si no 85. Tipo de tercero sin catálogo: 05 para `XEXX…`, si no 04.
- **Conciliación** (`DiotService.Conciliacion.cs`, ruta `diot/conciliar`): replica lo que carga la pantalla de SINUBE
  Generación de DIOT (`CpsGenerarDIOT`; su botón Cargar datos llama al RPC GWT `getDiotParaDeclaracion`, que no se
  usa). Lee `DbPolizaDiot` por getpost: `SELECT tipoPoliza, mesPoliza, numPoliza, rfcProveedor, aplicado,
  mesAplicacion, actos16, actos11, actos8EstimuloFrontera, actosTasaCero, actosTasaExcento, ivaRetenido,
  ivaNoAcreditable16 FROM DbPolizaDiot WHERE empresa = … AND mesPoliza = AAAAMM` (el mes, o los 12 meses con
  "anteriores") y `… AND mesAplicacion = AAAAMM`. Entran aplicados con `mesAplicacion` del periodo y no aplicados de
  los meses consultados. Descripción y `cancelada` de `DbPoliza` por `tipoPoliza, mesPoliza, numPoliza` (si falla,
  sigue sin descripciones). Cruza por RFC contra `CalcularAsync`: actos 16 % contra `Valor16 − Devoluciones16`,
  tasa 0, exentos contra `Exentos + NoObjeto`, IVA retenido; tolerancia $1. Excel con ClosedXML. Los
  CFDI de cada póliza salen de `SELECT tipoPoliza, mesPoliza, numPoliza, uuid, rfc, monto FROM DbPolizaDetComprobantes`
  (por `mesPoliza`), se ligan al movimiento por póliza y RFC (la póliza liga el mismo UUID en el cargo y el abono:
  se toma el monto mayor, no la suma), y se explican con `ObtenerRecibidosPorUuid` (bóveda,
  cancelados incluidos), con `ObtenerMetadatosRecibidosPorUuid` (`sat_metadatos`, para los que no tienen XML: estatus
  y fecha de cancelación) y con `DiotCalculo.UsoUuid` / `FechasPago` (cómo entró cada UUID y fechas de pago de los
  complementos leídos).
- **TXT**: 54 campos con "|", UTF-8 sin BOM, CRLF, redondeo art. 20 CFF; campos 12 valor 16 %, 13 devoluciones,
  22 IVA acreditable, 48 IVA retenido, 50 exentos, 51 tasa 0 %, 52 no objeto, 54 = `01`. Renglones en cero no van.
- `Services\Cif\DiotBovedaService.cs` es otro cálculo (solo IVA 16 % con `ImpuestosP`) que usa Empresas →
  Declaraciones para comparar contra el acuse; no se usa para el TXT.

## Migración de una instalación propia al servidor

Herramientas → **Migración** (Administrador). Código en `Services\Migracion`. A diferencia de Restaurar (que
reemplaza la base completa con `pg_restore`), el paquete **agrega** empresas a otra base sin reemplazar nada.

**Paquete** `CFDIManager_Migracion_<equipo>_<fecha>.zip` (`ExportacionMigracionService`):

| Entrada | Contenido |
|---|---|
| `migracion.json` | `ManifiestoMigracion`: id del paquete, versión, equipo, Storage de origen, empresas (id, RFC, carpeta de XML, CFDI), usuarios (roles, empresas), filas por tabla, archivos y avisos |
| `tablas/<tabla>.tsv` | Primer renglón con las columnas; después el texto de `COPY … TO STDOUT` (sesión con `DateStyle ISO`, `bytea_output hex`, `extra_float_digits 3`) para que cada tipo viaje con la representación de PostgreSQL |
| `secretos.cifrados` | CIEC (`CFDIManager.Ciec`), contraseña de la e.firma (`CFDIManager.FielPassword`) y de SINUBE (`CFDIManager.Sinube`) descifradas y cifradas con la contraseña del paquete (AES-GCM + PBKDF2, el mismo esquema que `LlavesRespaldo`). En las tablas esas columnas van vacías |
| `archivos/<ruta lógica>` | `E{id}/XML/…` (carpeta de XML de la empresa), `E{id}/{Certificados\|Cif\|ArchivosSat\|BuzonTributario\|SatDescargas}/…` (carpetas por id en Storage), `S/…` (resto de Storage: `Logos\RFC.*`, `Azulejeras\RFC`, archivos que mencione la base). `RutasMigracion` convierte en los dos sentidos |

Tablas, en orden de importación: `empresas`, `empresas_sat`, `empresas_sinube`, `personas_fiscales`, `cfdi` y sus
hijas (`cfdi_conceptos`, `cfdi_impuestos`, `cfdi_impuestos_globales`, `cfdi_relacionados`, `cfdi_pagos_doctos`,
`cfdi_verificados`, `archivos_cfdi`), `sat_metadatos`, `sat_metadatos_periodos`, `sat_cierres`, `sat_descargas`,
`sinube_envios`, `diot_proveedores`, `iva_saldo_inicial`, `storage_archivos`, `correos_enviados`, `configuracion_app`
(solo claves por empresa: `ConfiguracionPorEmpresa.Prefijos`), `usuarios`, `usuario_tareas_denegadas`,
`usuario_empresas` y `usuario_roles` (por nombre de rol). No van: `empresa_certificados`, `sat_solicitudes`,
`sat_paquetes`, `terceros` (sin uso en el código), EFOS, correo SMTP, respaldos ni llaves. Usuarios: los asignados a
alguna empresa del paquete y los administradores. Al **agregar una tabla nueva por empresa** hay que sumarla a
`ExportacionMigracionService.Tablas` y a `ImportacionMigracionService.Corrida`; una clave nueva de `configuracion_app`
con el id de la empresa va en `ConfiguracionPorEmpresa.Prefijos`; una contraseña cifrada nueva, en
`SecretosMigracion.Columnas`.

**Importación** (`ImportacionMigracionService`), en una transacción:

1. **Revisar** (sin cambios): valida la contraseña, compara RFC con `empresas` y UUID con `cfdi`, y nombres de usuario.
2. Empresa con el mismo RFC: **se combina** (no se tocan `empresas`, `empresas_sat`, `empresas_sinube` ni su carpeta
   Certificados). Las demás reciben id nuevo.
3. Ids nuevos reservados con `nextval(pg_get_serial_sequence(…))` antes de cada `COPY`; mapas origen → destino de
   empresa, persona (por RFC; se reutiliza la existente), CFDI, concepto y usuario.
4. Cada tabla: `COPY` a una tabla temporal con solo las columnas comunes a las dos bases y `INSERT … SELECT`
   (`ON CONFLICT DO NOTHING` salvo en empresas, personas, CFDI, conceptos y usuarios). Columnas de ruta (`*ruta*`,
   `xml_path`) a la carpeta de este equipo con el id nuevo; contraseñas cifradas con las llaves de este equipo.
5. Roles: Administrador → **Supervisor** con todas las empresas del paquete (el Administrador ve todas las del
   servidor). Contraseña (`password_hash`) y `security_stamp` se conservan.
6. Archivos extraídos sin reemplazar ninguno; si algo falla se borran los creados y se revierte la transacción.
7. `configuracion_app` `migracion_importada:{id}`: el mismo paquete no se importa dos veces.

Opcional: respaldo de Herramientas antes de importar (tipo "Antes de migración").

## Manuales y documentación

| Documento | Archivo | Se ve en |
|---|---|---|
| Manual de usuario | `CFDIManager.Web\Ayuda\Manual.md` (capturas en `wwwroot\ayuda\img`) | Menú del usuario → Ayuda |
| Registro de cambios (para usuarios) | `CFDIManager.Web\Ayuda\Novedades.md` | Menú del usuario → Registro de cambios |
| Manual técnico | `CFDIManager.Web\Ayuda\ManualTecnico.md` | Menú del usuario → Manual técnico (Administrador) |
| Bitácora y guías técnicas | `Documentacion\*.md` | Botones arriba de esta página |

Los `.md` van incrustados en la web: cualquier cambio se ve después de publicar el servicio.

## Bitácora de cambios

Todo cambio al sistema queda registrado el mismo día. La bitácora es la sección 8 de
[Historial_CFDIManagerBoveda.md](Historial_CFDIManagerBoveda.md#8-bitácora-de-cambios-desde-el-711), en la carpeta
`Documentacion`.

### Qué se registra

- Cambios al código (funciones nuevas, correcciones, cambios de pantalla).
- Cambios a la base de datos (tablas o columnas nuevas).
- Versiones publicadas de la app de escritorio y publicaciones del servicio cuando cambian algo para los usuarios.
- Decisiones que afectan al sistema (por ejemplo, licencias o configuración del servidor).
- Pruebas importantes y su resultado.

### Cómo se registra

1. **Commit** con el cambio y un mensaje en español que diga qué cambia y por qué. Solo se agregan los archivos que se
   cambiaron (nunca carpetas completas: en `Documentacion` hay notas locales que no deben subirse).
2. **El mismo día**, en la sección 8 del Historial, bajo un encabezado `### dd/mm: tema`, un renglón por tema:

   | Tema | Qué se hizo | Commit |
   |---|---|---|
   | Pantalla o área | Qué cambió, por qué y cómo se probó | `abc1234` |

   Lo que todavía no tiene commit se marca *sin commit* y se completa al subirlo.
3. **Commit aparte** del Historial: `Historial: commit abc1234 en la bitácora del dd/mm`.
4. Si el usuario lo nota, una línea en `Novedades.md` (Registro de cambios), en palabras del usuario.
5. Si cambia una pantalla del manual, se actualiza `Manual.md` y, si hace falta, se vuelven a tomar las capturas con
   `Capturas-Manual.ps1`.
6. `git push` y publicar: el servicio con `Actualizar-Servicio.ps1`; la app de escritorio subiendo `VersionPrefix` de `Directory.Build.props` y con
   `Publicar-Escritorio.ps1 -Subir`. Las versiones publicadas también van a la bitácora.

## Diagnóstico

| Dónde | Qué hay |
|---|---|
| Visor de eventos de Windows → Aplicación, origen `CFDIManager.Web` | Errores y avisos de la web (el origen `CFDIManager` son los arranques y paros del servicio). Si un apagado pasa de 5 s, `MedidorApagado` anota cada 5 s qué servicios en segundo plano siguen sin terminar y cuánto tardó en total (límite `HostOptions.ShutdownTimeout` de 25 s, servicios detenidos en paralelo) |
| `{datos}\Logs\web.log`, `postgresql.log`, `initdb.log` | App de escritorio en modo Local |
| `%LocalAppData%\CFDIManagerEscritorio\actualizaciones.log` | Cada búsqueda de actualizaciones de la app de escritorio |
| `%LocalAppData%\CFDIManagerEscritorio\configuracion.json` | Configuración de la app de escritorio por usuario (borrarlo vuelve a mostrar el asistente; los datos no se tocan) |
| `Storage\Diagnostico\SatDeclaraciones`, `SatDocumentos` | Páginas y respuestas de los portales del SAT con captcha (declaraciones, DIOT, constancia, opinión, visor de nómina) del último intento; en declaraciones, `*-saltos.txt` con cada salto HTTP |
| Herramientas → Respaldo, Descarga SAT | Historial de respaldos y estado de la descarga automática por empresa |
| Correo → Últimos envíos | Bitácora de correos enviados |
