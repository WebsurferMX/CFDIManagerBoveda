# CFDIManagerBoveda: historial de implementación

Cómo nació CFDIManagerBoveda y qué se le fue agregando, del 27 de octubre de 2026 en adelante; la [bitácora de cambios](#8-bitácora-de-cambios-desde-el-711) se
actualiza con cada cambio. Reconstruido de las
sesiones de Claude Code de los equipos donde se trabajó (usuario `websu`, **ERNESTO-CGA** y, desde el 31/10,
**CFDIManagerPC-CGA**) y de los commits en GitHub. Fechas y horas en hora local.

Documentos de detalle en esta carpeta:

| Documento | Tema |
|---|---|
| [Proceso_Importacion_XML_SINUBE.md](Proceso_Importacion_XML_SINUBE.md) | Protocolo de HerramientasSinube para subir XML de clientes y proveedores (base de "Importación a SINUBE") y reglas de folios repetidos, series alternas y traslados propios |
| [Guia_Publicacion_Servicio.md](Guia_Publicacion_Servicio.md) | Publicar la app, instalar y actualizar el servicio de Windows |
| [Conciliacion_SINUBE_vs_SAT.md](Conciliacion_SINUBE_vs_SAT.md) | Conciliación SAT / bóveda / SINUBE, descarga de XML faltantes, descarga automática por horarios y cierre de mes |
| [Guia_Escritorio.md](Guia_Escritorio.md) | CFDI Manager Escritorio: publicar versiones (instalador y actualizaciones), instalar, modo Servidor y modo Local |

Dentro de la app: **Manual técnico** (solo Administrador; componentes, base, seguridad, publicación y cómo se lleva esta
bitácora) en CFDIManager.Web\Ayuda\ManualTecnico.md, que también muestra los documentos de esta carpeta; **Manual de
usuario** y **Registro de cambios** en CFDIManager.Web\Ayuda\Manual.md y Novedades.md.

## Resumen

```
CFDIManager (websu)            MiBovedaCFDI (ERNESTO-CGA)
Blazor + PostgreSQL            Razor Pages + EF, base mi_boveda_cfdi
cfdi_manager                   réplica web de MiAdminXML
        \                              /
         \  29/10: clon de CFDIManager + piezas de la Administración de XML de MiBovedaCFDI
          \                          /
           CFDIManagerBoveda  (base cfdi_manager, XML en CFDIManager.Web\Storage\XML)
                     |
           30/10: se trae al equipo websu (CFDIManagerBoveda.rar)
                     |
           31/10: se copia con git a CFDIManagerPC-CGA, servidor (servicio de Windows, GitHub)
```

- **CFDIManager** es la app original (Blazor Server .NET 10, PostgreSQL `cfdi_manager`, proyecto `CFDIParser`).
  Sigue en `Desktop\CFDIManager` con su git; no se tocó después de la unión.
- **MiBovedaCFDI** (ERNESTO-CGA) es la versión web de la Administración de XML de MiAdminXML, con descarga SAT y
  reportes. Quedó como app anterior; ya no se le hacen cambios.
- **CFDIManagerBoveda** es la app principal: un clon de CFDIManager al que se le llevó lo que solo tenía MiBovedaCFDI.

## 1. Antecedentes en CFDIManager (equipo websu, 27 y 28/10)

Sesiones en `.claude\projects\c--Users-websu-rea` y `c--Users-websu-Desktop-CFDIManager`. Todo quedó en commits del
git de `Desktop\CFDIManager` y en su `CLAUDE.md`.

| Fecha | Cambio | Commit |
|---|---|---|
| 27/10 | Réplica propia de MiAdminXML (la original está protegida, no se descompiló) y su pantalla de Administración de XML | — |
| 27/10 | Descarga masiva del SAT integrada en **Descargas SAT** de CFDIManager | `4c6c044` |
| 27/10 | **Administración de XML** como opción del menú, leyendo de PostgreSQL y de `Storage\XML\<RFC>\Emitidos\|Recibidos\año\mes` | `4c6c044` |
| 27/10 | `CFDIParser` integrado al mismo repositorio | `4c6c044` |
| 27/10 | Advertencias de compilación corregidas | `0705c2c` |
| 27/10 | **EFOS/EDOS** funcional con el listado 69-B completo y los XML de Storage | `88d2a8d` |
| 27/10 | **Storage como fuente de verdad**: `SincronizacionStorageHostedService` indexa la carpeta al arrancar y cada 10 min; CFDI entre empresas del grupo se registran en ambas | `bf5ee04` |
| 27/10 | `CLAUDE.md` con decisiones de diseño y pendientes | `785acb8` |
| 28/10 | Modo oscuro en todas las pantallas (`herramientas\modo_oscuro.js` genera la sección oscura de cada `.razor.css`) | `8bf218a` |
| 28/10 | Validación de la e.firma al guardar en Empresas (RFC, no CSD, vigencia, contraseña, `.key` ↔ `.cer`); caso FIEL de CARNAVAL en TRADE MARKET 57 | `922e37d` |

## 2. MiBovedaCFDI (ERNESTO-CGA, 28/10)

Sesiones en `.claude\projects\c--Users-Ernesto-Hern-ndez-Desktop-MiBovedaCFDI`.

- Front de Administración de XML igual a la ventana de MiAdminXML: filtros que se aplican solos, selección con
  Ctrl/Shift, panel Básica / Plus-Pro, totales por tipo.
- **Descarga SAT** con e.firma, portada del proyecto de Node: mensajes al SAT idénticos byte a byte a los de la
  librería de Node.
- **Exportar a Excel "General"** con el formato de `AZU010730A22 Emitidas AGO 2026.xlsx` y dashboard de ventas por
  cliente (skill `dashboard-ventas-cfdi-compacto`): hojas Dashboard, Resumen Clientes, Factura, NCredito, Nómina,
  Pago y Traslado. Un renglón por UUID.
- **Valida Estado SAT** con barra de avance por tipo, 3 consultas a la vez, cada celda pintada al llegar su respuesta.
  Valida todo el filtro, no solo la página.
- Pestaña Todos, conteo por tipo, paginado de 200 en el servidor.
- Pantalla **Empresas** con FIEL y descarga continua (`SatSincronizador`).
- Se unificaron datos: importación de `cfdi_manager` a `mi_boveda_cfdi` (5 empresas, 8,482 CFDI) y **una sola ruta XML
  general** para todas las empresas (`<ruta>\<RFC>`), sin ruta por empresa.

## 3. La unión: nace CFDIManagerBoveda (ERNESTO-CGA, 29/10)

Sesión `880cc7bc` (proyecto MiBovedaCFDI). Petición: clonar CFDIManager y cambiar su Administración de XML por la de
MiBovedaCFDI, actualizando las rutas del otro equipo.

**Decisión:** una comparación detallada mostró que la Administración de XML de CFDIManager ya era casi una adaptación a
Blazor de la de MiBovedaCFDI. En lugar de reescribirla se **llevó solo lo que le faltaba** y se conservó lo que
CFDIManager hacía mejor (PDF con logo, acumulado de meses real, panel de relacionados, importar carpeta, filtro y
totales por estado SAT).

Lo que se llevó de MiBovedaCFDI a CFDIManagerBoveda:

1. **Excel General** con dashboard (`Services\AdministracionXml\ReporteGeneral.cs`).
2. **Valida Estado SAT** de todo el filtro, 3 a la vez, con avance por tipo y botón Cancelar.
3. **Selección y navegación:** casilla del encabezado = todo el filtro, Ctrl/Shift, paginador de 200 de lo más
   reciente a lo más antiguo, pestañas Todos / Facturas / Pagos / Nómina 1.1 / Nómina 1.2.
4. **Detalles:** pestaña Complemento, filtros Duplicados y PPD, "Guardar a Excel" sin sobrescribir (agrega "(2)"),
   columnas visibles recordadas.

Datos y configuración:

- **Base:** `cfdi_manager` (se eligió sobre `mi_boveda_cfdi`). Contraseña en la variable de entorno
  `CFDI_POSTGRES_PASSWORD`; si no existe, en user secrets (`CFDIManagerBoveda-Web`).
- **Ruta XML general:** `AppSettings:CarpetaXml` en `appsettings.json`; `RutaXmlService` arma `<ruta>\<RFC>`. En
  Empresas la ruta ya no se edita. Primero apuntó a `onefactureXMLs\MiBoveda`; el mismo día se corrigió a
  **`Storage\XML`** (relativa a `CFDIManager.Web`), que es la ubicación correcta.
- Se reescribieron en la base las rutas `C:\Users\websu\...` del otro equipo.
- Se dieron de alta AAL090714841, ODI120704BW1 y ODI191122390 (8 empresas en total).

## 4. Primeras mejoras en CFDIManagerBoveda (ERNESTO-CGA, 29/10)

Sesión `cf5d9688`.

| Tema | Qué se hizo |
|---|---|
| Descarga automática SAT | Empresas → Acceso SAT: "Descargar automáticamente", Emitidos, Recibidos, Metadatos, "Descargar desde". `DescargaAutomaticaSatHostedService` pide los meses faltantes, una solicitud por mes. Columnas nuevas en `empresas_sat`. |
| Switch en la barra superior | `DescargaSatSwitch.razor` junto al selector de empresa, con "Descargar ahora" y estado del último ciclo. |
| Vista previa | El recuadro del comprobante se partió: datos, XML y PDF lado a lado; doble clic abre el XML o el PDF. |
| Base limpia | Se vaciaron las tablas de CFDI para empezar con descargas limpias del SAT (empresas, e.firma y EFOS se conservaron). |
| Descargas SAT | Corrección del select Emitidos/Recibidos; resultado "N descargados: nuevos / ya existían"; botones **Cancelar** y **Eliminar** solicitud. |
| Actualizar índice | `ActualizarIndice.razor` en la barra superior; al abrir Administración de XML la base se iguala con la carpeta. |
| Tema | `CambiarTema.razor` (claro/oscuro, recordado por navegador); grises en modo claro. |
| Iconos | Bootstrap Icons 1.11.3 local (`wwwroot\lib\bootstrap-icons`) en herramientas y barra superior. |
| Orden por columna | Clic en el encabezado ordena en PostgreSQL sobre todo el filtro (▲ ▼ y orden normal). |
| CIEC | Empresas guarda la CIEC cifrada (`Storage\Llaves`) y la valida; Descargas SAT tiene pestañas **Con e.firma** / **Con CIEC** (`PortalSatCiec.cs`, `DescargaCiec.razor`). |
| Datos fiscales | Pestaña que lee la Constancia de Situación Fiscal en PDF (regímenes, actividades, obligaciones, domicilio). |

## 5. SINUBE, reportes y Empresas (ERNESTO-CGA, 29 y 30/10)

Sesión `dd64d403`.

- **Exportación a SINUBE** (menú): análisis con REA de `C:\HerramientasSinube` (documentado en
  [Proceso_Importacion_XML_SINUBE.md](Proceso_Importacion_XML_SINUBE.md)). Pestañas Importar facturas de Clientes,
  de Proveedores, **de Clientes sin folio** (foliadores de SINUBE) y Herramientas (acceso, ambiente, nombres de XML,
  historial de envíos). Lee de `Storage\XML` por periodo; no mueve archivos a `procesados`/`errores`.
- **Menú:** iconos alineados y más grandes; se quitó Respaldos.
- **CIEC:** dos correcciones del portal del SAT (radio de búsqueda por fechas y un `</div>` suelto que ocultaba las
  filas); diagnóstico en `Storage\Diagnostico\SatCiec\`; barra de avance.
- **Administración de XML:** filtros y resumen en tarjetas separadas, totalizador más visible con `$`, pestañas del
  grid con el color de su tipo, pestañas Notas de crédito y Traslados.
- **Orden fijo de comprobantes en toda la app:** Facturas, Nómina 1.1, Nómina 1.2, Notas de crédito, Traslados,
  Pagos. Colores: facturas azul, nómina verde, notas de crédito rojo, traslados ámbar, pagos morado.
- **Reporte 80-20 (Pareto)** con dashboard para clientes (emitidos) y proveedores (recibidos), clases A/B/C
  (`Services\AdministracionXml\Reporte8020.cs`).
- **Empresas** al estilo onefacture: columnas Regímenes y Opinión; un solo marco con páginas Empresas, General,
  Datos fiscales, Accesos SAT y Declaraciones; se quitó la columna Ruta XML de la lista.
- **Descargas de documentos del SAT:** Opinión de cumplimiento y Constancia (CSF/CIF) con la CIEC sin captcha (API de
  SAT Móvil, `SatMovilCliente.cs`); declaraciones mensuales (desde 2025) y anual con captcha
  (`PortalSatDeclaraciones.cs`). Opinión IMSS se carga en PDF. Archivos en `Storage\ArchivosSat\<empresa>\`.

El 30/10 el proyecto se empaquetó (`CFDIManagerBoveda.rar`) y se trajo al equipo websu.

## 6. En el equipo websu (30 y 31/10)

Sesión `de4c4db4` de `.claude\projects\c--Users-websu-Desktop-CFDIManagerBoveda`.

| Tema | Qué se hizo |
|---|---|
| Usuarios y seguridad | Login con ASP.NET Identity sobre PostgreSQL (stores propios). Roles Administrador, Supervisor, Contador y Consulta. Empresas asignadas por usuario. Bloqueo tras 5 intentos, cambio de contraseña obligatorio, revalidación de sesión. Pantalla **Usuarios** con eliminar y restablecer contraseña. |
| Tareas por usuario | Cada opción del menú es una tarea (`Services\Seguridad\Tareas.cs`); se le pueden quitar a un Supervisor, Contador o Consulta y desaparece del menú y de la URL. |
| Correo | **Configuración de correo** (SMTP con contraseña cifrada), correo de bienvenida y de restablecimiento, bitácora `correos_enviados`, envío de reportes por correo desde Administración de XML y Exportaciones. |
| Administración de XML | Rediseño con Bootstrap 5.3 (la 6 sigue en alfa). Si el XML no está en la ruta guardada (rutas de otro equipo), se busca en la carpeta local (`RutaXmlLocal`). Filtro por **Día**. |
| Conciliación SINUBE | Análisis con REA del protocolo de SINUBE; conciliación de 3 vías SAT / bóveda / SINUBE para proveedores y clientes; descarga de XML faltantes. Ver [Conciliacion_SINUBE_vs_SAT.md](Conciliacion_SINUBE_vs_SAT.md). |
| XML al cierre del mes | Descarga automática por horarios (07:00 y 21:00) con ventana de 3 días y **cierre de mes** (días 1 a 3) con historial en Descargas SAT y aviso por correo. |
| Fechas | Todas en dd/mm/aaaa (componente `FechaInput`), cultura es-MX; los filtros inician el día 1 del mes en curso. |

Tablas nuevas de esta etapa: `usuarios`, `roles`, `usuario_roles`, `usuario_empresas`, `usuario_tareas_denegadas`,
`configuracion_correo`, `correos_enviados`, `sat_metadatos`, `sat_metadatos_periodos`, `sat_cierres`. Todas se crean
solas al arrancar.

El 31/10 el proyecto se copió con su git a **CFDIManagerPC-CGA** (usuario de Windows `CFDI Manager`), que queda como
servidor. Desde ahí se sigue en GitHub (`WebsurferMX/CFDIManagerBoveda`, rama `main`).

## 7. Servidor CFDIManagerPC-CGA (31/10 al 7/11)

### 31/10: servicio de Windows y cifrado

| Tema | Qué se hizo | Commit |
|---|---|---|
| Usuarios | Catálogo arriba y formulario en tres columnas | `f4e0b0f` |
| Estado SAT | Estado SAT desde metadatos, columna Última validación; Empresas ordenadas y tarjetas con profundidad | `0b4e1fc` |
| Validación y sesión | Validación SAT en segundo plano por empresa (sigue aunque se cambie de pantalla). Cierre de sesión tras 30 min sin uso con aviso un minuto antes; "Recordarme" apagado por omisión. Icono de la pestaña | `7f0c5fe` |
| Vista previa | PDF como imagen PNG generada del XML; recuadro **Relacionados** en ambas direcciones ("Sustituido por") | `ebd026f` |
| PDF | Se quita "PDFs masivos"; lo reemplaza Descargar PDF (ZIP) | `9d91de2` |
| Equipo nuevo | Script de diagnóstico: .NET, PostgreSQL, base, Storage y rutas de XML, con el SQL para corregirlas | `57dec70` |
| Servicio de Windows | Servicio `CFDIManager` en `C:\CFDIManager`, puerto 5000, instalador `herramientas\Instalar-Servicio.ps1` (Firewall, contraseña de PostgreSQL y clave maestra en `appsettings.Production.json`) | `5362251` |
| e.firma | En `Storage\Certificados\{RFC}\{RFC}.cer/.key` (se mueven solas al arrancar); contraseña cifrada con prefijo `dp:` | `5362251`, `0a2d01b` |
| Llaves de cifrado | Tabla `proteccion_llaves`, cifrada con `CFDI_CLAVE_MAESTRA`: se leen en cualquier equipo con la misma clave | `5362251` |
| Empresas | Columna CIEC con verificación por SAT Móvil; corrige el alta (error 42P08) | `5362251` |

### 1/11: Herramientas, SAT y XML Azulejeras

| Tema | Qué se hizo | Commit |
|---|---|---|
| Descargas SAT | Eliminar varias solicitudes o todas (los CFDI importados se conservan). Índice `cfdi (empresa_id, UPPER(uuid))`: el arranque bajó de 40 s a 0.06 s; con 40 s el servicio no alcanzaba a iniciar | `dd3748d` |
| Herramientas (solo Administrador) | **Periodo de trabajo** (automático o mes fijo) con el que abren las pantallas. **Re-sincronizar con la bóveda** por empresa, en segundo plano: rehace los datos desde el XML, importa los que falten y retira los que ya no están | `447c580` |
| Declaraciones SAT | Vuelve a obtener el captcha (mensual y anual) tras el cambio del login del SAT | `08fb72d` |
| Descarga masiva | El rechazo 5002 ("solicitudes agotadas") se reintenta con la fecha inicial de 1 a 10 segundos antes | `dfbd0b4` |
| Descarga automática | Interruptor general de pausa y tabla por empresa para encenderla o apagarla | `b202ec1` |
| Empresa activa | Selector con buscador por RFC, nombre o razón social; teclas ↑ ↓ Enter Esc | `b202ec1` |
| Administración de XML | Filtro **Relacionados** (los dos lados). Asistente **Renombrar XML's** (campos, orden, separador, ejemplo en vivo) que descarga un ZIP; los originales no se tocan | `b7c7739`, `8e45e07`, `5300e48` |
| Carpeta Storage | Se define por equipo en Herramientas (o `AppSettings:CarpetaStorage`); valida, copia los datos y aplica al reiniciar | `5300e48` |
| XML Azulejeras (Clientes) | Analizar emitidos por serie y tipo, generar las series a público general (la nómina nunca), **Revisar en SINUBE** y subir solo lo pendiente; anticipos en tanda aparte. Corrige que solo se leían 25 emitidos | `c3ddb0d`, `fa1e67f` |
| Respaldo | Lunes a viernes, `pg_dump` + Storage en ZIP a la carpeta elegida (p. ej. OneDrive); conserva N diarios y el último día hábil del mes en Mensuales | `c3ddb0d` |
| SINUBE | "Exportación a SINUBE" pasa a **Importación a SINUBE**; botón Revisar en SINUBE para clientes y proveedores e "Importar N" solo con los pendientes | `c3ddb0d`, `d515efd` |
| Empresas | Columna Usuarios (solo Administrador), orden y búsqueda por usuario; reporte Excel "Empresas asignadas por usuario" | `d515efd`, `0e01aa3` |

### 1 y 2/11: Resumen fiscal y diseño

| Tema | Qué se hizo | Commit |
|---|---|---|
| Resumen fiscal | Tarjeta **Impuestos**: IVA trasladado/acreditable, IVA retenido e ISR retenido de emitidos y recibidos, por flujo (facturas PUE − notas de crédito + complementos de pago) | `d193559` |
| Previo de IVA | IVA cobrado (trasladado − retenido por clientes) − IVA acreditable = **IVA por pagar** o **saldo a favor**; aparte, retenciones de IVA por enterar | `d193559` |
| Base de datos | Columnas `pago_iva_trasladado`, `pago_iva_retenido`, `pago_isr_retenido` en `cfdi`, leídas del nodo Totales del complemento de pagos la primera vez que se consulta el periodo; la re-sincronización las limpia | `d193559` |
| Letra | **Segoe UI** en toda la app (variables de Bootstrap y Tabler en `app.css`) | `01d98f9` |
| Administración de XML | Totales como **KPI** siempre abajo en una fila, cada uno del ancho de su contenido. Nómina 1.1 (tarjeta y pestaña) solo si el filtro trae alguna. Detalle de hasta 3 partidas con scroll. Rejilla más ligera; Estado SAT y Tipo como pastillas de color; la última validación pasa al tooltip de Estado SAT | `6f8e227`, `01d98f9` |
| Selector de empresa | La lista muestra los nombres completos | `6f8e227` |
| Recarga | F5, reconexión fallida o URL escrita regresan siempre al **Resumen** | `759051d` |

Tablas y columnas nuevas de esta etapa: `proteccion_llaves`, `configuracion_app` y las columnas `pago_*` de `cfdi`.
Se crean solas al arrancar.

### 2/11 (noche): cancelados, descarga cada 3 horas y series alternas

| Tema | Qué se hizo | Commit |
|---|---|---|
| Herramientas | Pestañas; **Recuperar cancelados** dentro de Herramientas, de ingresos (clientes) y egresos | `4ff733a`, `518f632` |
| Descarga automática | Cada 3 horas (07:00, 10:00, 13:00, 16:00, 19:00, 22:00) | `d7f8324` |
| Importación a SINUBE | Nómina aparte (no se sube) y revisión al terminar; **series alternas** con reintento cuando el folio ya existe, primero en pagos y luego en facturas y notas de clientes ("+R" agrega a la serie: NC- → NC-R); confirmar los que SINUBE dice que ya existen | `812cc10`, `837ec87`, `ce47edb`, `4cf846a`, `c22b735` |
| Empresas | Pestaña **Analizar**: barrido de XML pendientes de SINUBE por empresa (clientes y proveedores) | `bf7674f`, `4f3cc16` |
| XML Azulejeras | ASN conserva la serie y pone CLIENTE MOSTRADOR | `9518012` |

### 3/11: reportes con dashboard, DIOT, visor de nóminas y Resumen

| Tema | Qué se hizo | Commit |
|---|---|---|
| SINUBE | Los pagos de clientes se leen de `DbRecepcionPagosXML` (serie con la que se subieron) en Analizar, Revisión, Importación y Conciliación | `2672965` |
| Reportes de Administración de XML | Cada reporte con su propio dashboard leído de su hoja como tabla: agrupado por receptor (ventas) y por emisor (cuentas por pagar) con esquema y "Total …"; **por mes** (solo con varios meses) con tendencia; **Conceptos** con resumen por clave SAT; **Uso CFDI**, **Método de pago** y **Tipo** con tabla, resumen y dashboard | `574351f`, `61c06b7`, `1f3e6ba`, `79ea0b0`, `dc7433c` |
| DIOT | Acuses de DIOT en Declaraciones (tarjeta propia, formato nuevo y anterior, sin duplicados); comparación del IVA pagado del acuse contra la bóveda con Excel por proveedor | `d3373d2`, `7f147b3` |
| Visor de nóminas | Submenú de Administración de XML (Todos / Visor de nóminas): acumulado anual o del mes, detalle mensual, trabajadores, ISR enterado capturable, subsidio neto (causado − ajustes) y Excel con dashboard | `fd07944`, `b041fc7`, `e1777a6`, `4506d81`, `63f2477` |
| Storage | Fuera de la carpeta del programa: `C:\CFDIManagerDatos\Storage` (rutas de la base actualizadas). QuestPDF sin carpeta de descubrimiento de fuentes: con más de 100,000 archivos bloqueaba los PDF | `a3cbc6a`, `43e8b3b`, `7713c2c` |
| Navegación | Empresas abre con la empresa activa; Declaraciones y Cierre de mes con el periodo de trabajo; **Forzar ventana ahora** de la descarga SAT; barra superior fija | `746c212`, `eeb3b33`, `98c3bdb` |
| Administración de XML | Un solo grupo Herramientas; abre en Todos; avisos de éxito que se ocultan solos; **Relacionados** como pestaña que abre su tarjeta; **Buscar en todo el año** si la búsqueda no encuentra nada en el mes; "Bóveda en red" pasa a **Dirección de datos** | `f104eaf`, `ebb7e82`, `5ffdbc2`, `f3286a9` |
| Resumen | Pestañas **Resumen** y **Proyección de IVA** (IVA cobrado − acreditable + retenciones = total estimado a pagar); KPI en grafito con franja e icono del color del tipo, versión clara y oscura | `87763aa` … `7ebef2e` |
| Empresas → Analizar | Selector de empresas a analizar (búsqueda, todas o ninguna) | `c4117e2`, `88bacdc` |

### 4/11: pagos, imagen del resumen, revisión en SINUBE y Azulejeras

| Tema | Qué se hizo | Commit |
|---|---|---|
| Pagos en los reportes | **Resumen Pagos** (un renglón por pago) y **Detalle Pagos** (uno por factura pagada, agrupado por pago con su "Total pago" y el monto solo en el primer renglón), en el reporte general y en Exportaciones. Textos de más de 32,767 caracteres se recortan (tronaba Exportaciones) | `9b74f13`, `292da30` |
| Imagen del resumen | Herramienta que genera un PNG con los totales de emitidos y recibidos del periodo: solo un lado o ambos, tema claro u oscuro | `74c42bf` … `ad0c3c1` |
| Revisar en SINUBE | Desglose por tipo (facturas, notas, nómina, pagos, traslados). Aviso y botón **Quitar marca** para los marcados como "ya en SINUBE" que SINUBE no tiene con su UUID (folio repetido); ya no cuentan como subidos | `aabe21c`, `400f0d1`, `1bcb061` |
| Traslados propios | Emisor = receptor = la empresa: se suben a SINUBE como cliente **y** proveedor (casilla Traslado en proveedores) y se ven en emitidos y recibidos | `2bbb187`, `2b8e1b1` |
| XML Azulejeras | Series alternas propias (comodín `*` = última letra: 72AA → 72AAA, 76EE → 76EEE). Convierte también la serie de las facturas a clientes con RFC (sin cambiar su nombre). Regla de la 50E de Azulejera BM (conserva la serie). Ya no descarga ZIP | `4b6d91e`, `c4e93ef`, `1ad08c4` |

### 5 al 7/11: CIEC, proveedores, correo y Enviar CFDI

| Tema | Qué se hizo | Commit |
|---|---|---|
| Descarga con CIEC | Muestra el motivo de cada error (lo que contestó el portal o la importación) y reintenta una vez. El SAT no entrega por e.firma XML de más de 6 años: para esos meses se usa la CIEC | `9294389` |
| Importación a SINUBE | Series alternas también para **proveedores** cuando el folio ya existe (solo después de Revisar en SINUBE) | `8f35a73` |
| Correo | Pie editable en Configuración → Correo; tarjeta fluida hasta 760 px; Enviar por correo lleva dentro la **imagen del resumen** con las tarjetas KPI de la pantalla | `e316f56`, `4daf8bb`, `125725f` |
| PDF | Representación impresa con el **formato de SINUBE** (Serie-Folio, impuestos por concepto, importe con letra, sellos y QR); logo del Catálogo de logos, importable desde la dirección o el HTML del formato de SINUBE | `2d81a08` |
| **Enviar CFDI** | Herramienta de Administración de XML: PDF y XML de los marcados (o el activo), un correo por contraparte. Propone el correo del catálogo de clientes de SINUBE (`DbCliente`, con su nombre comercial para el PDF) más los correos adicionales recordados por RFC (lo que quede al enviar se guarda; vacío los borra); CC recordado por empresa y copia para quien envía | `2d81a08`, `725dc0e` |

Versiones etiquetadas en GitHub: **v0.1.0** (imagen del resumen con KPI) y **v0.2.0** (Enviar CFDI), ambas del 7/11.

## 8. Bitácora de cambios (desde el 7/11)

Desde aquí cada cambio se anota el mismo día en que se hace, con su commit. Lo que todavía no tiene commit se marca
*sin commit* y se completa al subirlo. El procedimiento completo está en el Manual técnico (en la app: menú del usuario →
Manual técnico; archivo `CFDIManager.Web\Ayuda\ManualTecnico.md`, sección "Bitácora de cambios").

### 7/11 (tarde): PDF con el formato de SINUBE

| Tema | Qué se hizo | Commit |
|---|---|---|
| Enviar CFDI | PDF con el formato de impresión vigente de SINUBE (`DbReporte`) convertido con Edge; selector de formato de factura y de pago recordado por empresa; variables del reporteador desde el XML y direcciones del cliente (`DbClienteDireccion`) y de la empresa (`DbMatrizSucursal`) | `dbebc1e` |
| PDF formato SINUBE | El navegador prueba variantes (sin sandbox para LocalSystem, Edge y Chrome), recuerda la que funciona y registra el error de cada intento | `2195f01` |

### 9/11: adendas, portapapeles y sesión

| Tema | Qué se hizo | Commit |
|---|---|---|
| Adendas de SINUBE | Tarea que baja el XML con adenda (`DbFactura.tieneAddenda` + `DbFacturaXml`) a `Emitidos\Adendas\AAAA\MM\UUID.xml` sin tocar la copia del SAT (fuera de la sincronización de Storage); Enviar CFDI adjunta ese XML cuando existe | `55694c6` |
| Portapapeles | Copiar sin congelar la pantalla: alternativa `execCommand` para `http://IP` (el portapapeles moderno solo existe en HTTPS/localhost), en la contraseña temporal y en el resultado de Importación a SINUBE | `370458d` |
| Sesión | Botón **Salir** a la vista; al reabrir el navegador la sesión se cierra (latido en `localStorage`; sin latido en 3 minutos se cierra la sesión restaurada) | `5ad50b3` |

### 10/11: MudBlazor, permisos por herramienta y SINUBE manda

| Tema | Qué se hizo | Commit |
|---|---|---|
| MudBlazor 9.12 | Layout con menú lateral que se contrae a iconos (recordado en el navegador), barra superior y tema sincronizado con el modo claro/oscuro; su CSS va antes de Bootstrap y no se carga en el login | `6bf4afe` |
| Administración de XML | Pasada a componentes MudBlazor (filtros, búsqueda, tabla, paginador, detalle, herramientas, diálogos, avisos); año, mes, día y herramientas con renglones propios en lugar de `MudListItem`; Buscar por, Nvo. reporte de y Filtrar con ancho fijo | `5d50eb1`, `376439b`, `4581e87` |
| Permisos | Cada herramienta de Administración de XML (`Tareas.HerramientasXml`) y cada reporte de "Nvo. reporte de" (`Tareas.ReportesXml`) se asigna por usuario en Configuración → Usuarios (bloques con Todas/Ninguna). El rol **Consulta** entra a Administración de XML sin Importar XML, XML externos, Renombrar, Catálogo de logos, Valida Estado SAT ni Enviar CFDI | `403a263`, `0c1a232` |
| SINUBE manda sobre la bitácora | Facturas y notas de crédito de clientes subidas por la app que SINUBE ya no tiene por UUID cuentan como **Borrados en SINUBE** y vuelven a quedar por subir (Importación a SINUBE, XML Azulejeras, Empresas → Analizar). Pagos y proveedores siguen la bitácora. XML Azulejeras con casilla "Reenviar los que SINUBE ya aceptó" | `59303f0` |
| XML Azulejeras | ASN (regla general `*`) incluye también a los clientes con RFC de la serie; toda la serie del periodo (sin nómina) se revisa y sube desde esa pantalla | `b36471f` |

### 17/11: rango de fechas en la imagen del resumen

| Tema | Qué se hizo | Commit |
|---|---|---|
| Imagen del resumen | Con un mes incompleto (días seguidos elegidos o el mes en curso) pone el rango "De : 01/11/2026-17/11/2026" en lugar del nombre del mes | `da7f5f5` |

### 24/11: imagen para correo/WhatsApp, arranque del servicio y correo con los dos reportes

| Tema | Qué se hizo | Commit |
|---|---|---|
| Imagen del resumen | Botones **Copiar para correo** y **Copiar para WhatsApp** además de Descargar. PNG al doble de resolución (≈ 1920 px, con su DPI en el archivo) para que no se vea borroso; se pega a ≈ 960 px. Por `http://IP` el navegador no deja copiar: se muestra la imagen para copiarla con clic derecho | `7f04c30` |
| Enviar por correo | Adjunta el reporte de **Emitidos y el de Recibidos** del periodo (el del otro lado sin pestaña ni búsqueda; el agrupado por contraparte cambia a emisor/receptor; no se adjunta si ese lado no tiene comprobantes). Con renglones marcados, solo el del lado actual. En el diálogo se puede quitar cualquier adjunto | `7f04c30` |
| SINUBE | Series alternas con "Obtener serie/folio del atributo Folio": también se cambia el prefijo del Folio (FAC139 → FACC139), porque SINUBE ignora el atributo Serie | `7f04c30` |
| Servicio | Al encender el equipo espera hasta ~3 min a PostgreSQL antes de decidir la carpeta de datos (antes caía en silencio a `Storage` junto a la app y los datos quedaban repartidos) | `7f04c30` |
| Enviar por correo (submenú) | El botón abre en el panel un submenú en árbol: **Emitidos**, **Recibidos**, **Emitidos y Recibidos**; cada uno adjunta solo esos reportes (el lado de la pantalla con su pestaña, búsqueda y marcados; el otro con el periodo, y no se adjunta si no tiene comprobantes). En el diálogo la ✕ ya aparece en todos los adjuntos (antes desaparecía al quedar uno) y los archivos llevan ícono de hoja con distintivo (Excel, PDF, XML, ZIP) | `5583a7e` |
| Diálogos (Modal) | Los diálogos de Bootstrap quedaban debajo de la barra superior de MudBlazor (z-index 1300) y se les cortaba el encabezado; ahora van encima | `5583a7e` |

### 26/11: CFDI Manager Escritorio, fases F0 y F1

Plan aprobado (modo Servidor y modo Local con Storage propio de la PC): https://claude.ai/artifact/Ech9cQ3pfXz39eoFahY6SA

| Tema | Qué se hizo | Commit |
|---|---|---|
| Modo Escritorio (web) | `--Modo=Escritorio` (`Services\ModoApp.cs`): sin HTTPS ni HSTS, llaves DPAPI del equipo (no del usuario) y Storage de omisión `C:\CFDIManagerDatos\Storage`. Sin ese argumento el servicio funciona igual que antes | `63f1178` |
| Base nueva | `Services\Esquema\EsquemaInicial.cs` crea la base si no existe y le aplica `esquema_inicial.sql` (las 35 tablas de `cfdi_manager`, solo estructura) cuando no existe la tabla `cfdi`. Solo en modo Escritorio. Probado con una base que no existía: 35 tablas y administrador inicial | `63f1178` |
| Puente con la app | `wwwroot\js\escritorio.js`: dentro de la app, copiar texto e imagen del resumen lo hace Windows (también por `http://IP`). "Localizar en carpeta", conectada a otro equipo, baja el XML a la carpeta local de la PC (misma estructura RFC\Emitidos\AAAA\MM) y lo selecciona en el Explorador. En el navegador todo sigue igual | `63f1178` |
| App de escritorio | Proyecto nuevo `CFDIManager.Escritorio` (WPF + WebView2, `CFDIManagerEscritorio.exe`), modo Servidor: lista de servidores en orden (red, Tailscale) y usa el primero que responde; "Guardar como" de Windows en todas las descargas con la última carpeta recordada; ícono en la bandeja con avisos; ligas a otros sitios en el navegador; una sola instancia; iniciar con Windows. Configuración en `%LocalAppData%\CFDIManagerEscritorio` | `63f1178` |

### 26/11: CFDI Manager Escritorio, fase F2 (modo Local)

| Tema | Qué se hizo | Commit |
|---|---|---|
| Instalación propia | El asistente de la app ya ofrece "Instalación propia en esta PC": carpeta de datos (por omisión `C:\CFDIManagerDatos`; si en el equipo está el servicio `CFDIManager`, esa carpeta no se permite) y usuario administrador con las reglas de contraseña de la web. El cliente empieza de cero dando de alta sus empresas | `b17ab59` |
| Servidor local | `ServidorLocal.cs`: la primera vez crea la base con el PostgreSQL portátil (`pgsql`, `initdb` en UTF8 con `Spanish_Mexico.1252` como el servidor, contraseña aleatoria cifrada con DPAPI del equipo en `escritorio.json`); arranca PostgreSQL en 127.0.0.1 (puerto 5433 o el siguiente libre) y la web con `--Modo=Escritorio` en 127.0.0.1:5180, con Storage en `{datos}\Storage`, `pg_dump` del paquete para el respaldo y sin `CFDI_CLAVE_MAESTRA`. Logs en `{datos}\Logs` (web.log en UTF-8) | `b17ab59` |
| Ciclo de vida | Cerrar la ventana la deja en la bandeja y la descarga del SAT sigue; "Salir" pide confirmación y detiene la web y PostgreSQL; al iniciar con Windows arranca el servidor sin abrir la ventana; al apagar o cerrar sesión se detiene. Un Job Object termina la web si la app se cierra de golpe; PostgreSQL se reutiliza al volver a abrirla | `b17ab59` |
| Publicación | `herramientas\Publicar-Escritorio.ps1` arma `publish\Escritorio` con la app, `web` y `pgsql` (copiado del PostgreSQL instalado). Probado desde cero en una carpeta temporal: base, esquema y administrador en 14 s, inicio de sesión y menú completo; segundo arranque en 2 s | `b17ab59` |

### 26/11: CFDI Manager Escritorio, fase F3 (instalador y actualizaciones)

| Tema | Qué se hizo | Commit |
|---|---|---|
| Instalador | Velopack (`vpk`, herramienta local en `dotnet-tools.json`): `CFDIManager.Escritorio-win-Setup.exe` de 68 MB, sin .NET dentro; si faltan, el Setup instala .NET 10 (Desktop y ASP.NET Core), WebView2 y Visual C++ 2015-2022. Instala por usuario en `%LocalAppData%\CFDIManager.Escritorio` sin pedir administrador, con acceso directo en escritorio y menú Inicio | `7458098` |
| Paquete más chico | App y web publicadas solo para Windows x64 y PostgreSQL recortado (sin `.lib`, wxWidgets ni traducciones salvo español): de 291 a 145 MB sin comprimir | `7458098` |
| Actualizaciones | `Actualizaciones.cs`: revisa GitHub Releases al iniciar y cada 6 h, baja la nueva versión y la instala al salir o desde la bandeja ("Instalar la versión… y reiniciar"). Antes de actualizar o desinstalar se detiene PostgreSQL (su carpeta se reemplaza); al desinstalar se quita el inicio con Windows y **se conserva la carpeta de datos**. `Publicar-Escritorio.ps1 -Subir` publica la versión con la etiqueta `escritorio-v<versión>` | `7458098` |
| Prueba | Setup silencioso en esta PC (4 s), modo Local desde la carpeta instalada (base y administrador en 11 s, inicio de sesión), desinstalación con la app y PostgreSQL corriendo: PostgreSQL detenido, programa y acceso directo borrados, datos conservados | `7458098` |
| Guía | [Guia_Escritorio.md](Guia_Escritorio.md): publicar versiones, instalar y cómo funciona cada modo | `7458098` |

### 26/11: CFDI Manager Escritorio, fase F4 (pruebas y versiones 0.1.0 a 0.1.4)

| Tema | Qué se hizo | Commit |
|---|---|---|
| Actualización probada | 0.1.0 instalada en modo Local con PostgreSQL corriendo; bajó la 0.1.1 (paquete delta de 0.5 MB: 5 de 1,338 archivos), al salir se detuvo PostgreSQL y se instaló; la 0.1.1 arrancó en 3 s sobre los mismos datos y entró con el administrador de la 0.1.0. Para probar sin GitHub: variable `CFDI_ESCRITORIO_ACTUALIZACIONES` con la carpeta `publish\Releases` | `2d2b5f3` |
| PCs limpias | No hay Windows Sandbox ni otra PC limpia en el servidor (activarlo requiere reiniciar). Lista de 14 pruebas para Windows 10 y 11 en [Guia_Escritorio.md](Guia_Escritorio.md#pruebas-en-una-pc-limpia-f4) | `2d2b5f3` |
| Publicar sin token | `Publicar-Escritorio.ps1 -Subir` usa el acceso de `git push` del equipo si no hay `GITHUB_TOKEN` | `5fe6231` |
| Primera versión publicada | GitHub Releases `escritorio-v0.1.0`: Setup (68 MB), paquete completo y `releases.win.json`, descargables sin iniciar sesión. Instalador: https://github.com/WebsurferMX/CFDIManagerBoveda/releases/download/escritorio-v0.1.0/CFDIManager.Escritorio-win-Setup.exe | — |
| Versión ya publicada | `-Subir` revisa en GitHub antes de compilar: si la versión ya existe, se detiene y pide subir `<Version>` | `e949acc` |
| 0.1.1 no se publicaba | En `publish\Releases` quedaban los paquetes 0.1.1 de la prueba de actualización y Velopack no armaba la 0.1.1 real. Ahora el script vacía esa carpeta en cada corrida y baja de GitHub solo lo publicado (delta 0.1.0 → 0.1.1 de 0.5 MB). `<Version>` pasa a 0.1.1 | `029a80f` |
| 0.1.1 publicada | GitHub Releases `escritorio-v0.1.1` con Setup, paquete completo y delta (0.5 MB); `releases.win.json` la anuncia, así que las apps con 0.1.0 la toman (prueba 13 de la guía) | — |
| Buscar actualizaciones | En la prueba no apareció la 0.1.1: cerrar la ventana deja la app en la bandeja y reabrirla no vuelve a revisar (la revisión del arranque fue antes de publicar; la siguiente, 6 horas después). Nuevo "Buscar actualizaciones" en la bandeja con el resultado en un aviso, y cada revisión (o su error) en `%LocalAppData%\CFDIManagerEscritorio\actualizaciones.log`. Sale en la 0.1.2 | `f0df62c` |
| F4: pruebas en otra PC | Laptop con Windows 11 Home Single Language, instalada desde GitHub. Las 14 pruebas de la [guía](Guia_Escritorio.md#pruebas-en-una-pc-limpia-f4) correctas: 1 Setup (instaló .NET, WebView2 y Visual C++); 2–4 asistente en modo Local, alta de empresa con e.firma y CIEC, descarga SAT; 5–7 Administración de XML con "Guardar como", Localizar en carpeta, imagen del resumen para correo y WhatsApp; 8–11 correo, respaldo, bandeja e inicio con Windows, Salir sin procesos restantes; 12 modo Servidor por la red local (menú según tareas, Localizar en carpeta baja el XML; Tailscale sin probar: solo 1 o 2 PC se conectarán); 13 actualización 0.1.0 → 0.1.1 → 0.1.2 desde GitHub; 14 desinstalar y reinstalar (datos conservados). Cerrar sesión desde el menú de usuario no pide confirmación (no detiene nada; igual que en el servidor). **F4 terminada** | — |
| Versión 0.1.2 | "Buscar actualizaciones" en la bandeja; armada sin publicar: delta 0.1.1 → 0.1.2 de 9 archivos; después publicada en GitHub Releases (`escritorio-v0.1.2`) | `4400485` |
| Configuración | "Carpeta local" pasa a "Carpeta para localizar XML": solo la usa Localizar en carpeta en modo Servidor; los datos siguen en el servidor | `8e1b356` |
| Licencia de QuestPDF | Revisada en questpdf.com: cuenta la facturación del dueño del programa, no la de cada cliente ("Your customers and end users do not need their own QuestPDF licenses"); Community gratis bajo 1 millón USD anuales. Hoy no hay facturación: se queda en Community. Si se rebasa: Professional 1,999 USD, con 90 días desde el cierre del año fiscal | — |
| Versión 0.1.3 | Editor "NickSoft Inc" en lugar de "WebsurferMX": `--packAuthors` del script (Panel de Control → Desinstalar un programa) y `<Company>`, `<Authors>` y `<Copyright>` del exe. Publicada | `ab3128f` |
| Versión 0.1.4 (zoom) | En la laptop (1366 × 768 al 100 %) el Resumen cortaba importes: la app aleja la vista sola según el ancho de la pantalla (ancho ÷ 1600, en pasos de 5 %, entre 70 % y 100 %: 1366 → 85 %, 1280 → 80 %) y recuerda el zoom del usuario (Ctrl + rueda o Ctrl +/-; `Zoom` en configuracion.json); también trae lo que usa **Acerca de**. Publicada (`escritorio-v0.1.4`) | `97a11e8` |

| **App de escritorio terminada** | Se da por terminada con la 0.1.4: fases F0 a F4 completas y 14 de 14 pruebas correctas; la laptop de pruebas se actualizó sola a la 0.1.4 (Acerca de lo confirma). Quedan como opcionales para cuando haya más clientes (en Pendientes conocidos): firma de código, prueba en Windows 10 y Tailscale. Al instalarla a un cliente en modo Local se deja configurado el respaldo fuera de la PC | — |

### 26/11: menú de usuario, manuales y correcciones de pantalla

| Tema | Qué se hizo | Commit |
|---|---|---|
| Acerca de | Menú de usuario al estilo ACCloud (nombre, correo o usuario y rol en azul) con **Acerca de**: versión de la app de escritorio y su modo, commit y fecha de la compilación de la web, nombre del equipo, © NickSoft Inc. La app responde el pedido `informacion` del puente (0.1.4; las anteriores muestran "anterior a 0.1.4"). El avatar se veía ovalado en la laptop (el botón flex lo encogía): `flex: 0 0 34px` y `aspect-ratio: 1`. Probado con CDP a 1366 de ancho | `00ddcb0` |
| Menú de usuario completo | Ayuda, Contraseña, Idioma: Español (deshabilitado), Registro de cambios, Acerca de y Cerrar sesión, con íconos de color. Se quita el botón **Salir** de la barra (hacía lo mismo que Cerrar sesión y en la app de escritorio se confundía con Salir de la bandeja) | `5e1ef25` |
| Manual de usuario y Registro de cambios | Markdown en `CFDIManager.Web\Ayuda` (recursos incrustados) mostrado con Markdig 1.6.0 en `/ayuda` y `/novedades`, con índice lateral. Primera parte del manual: instalación, primer arranque, inicio de sesión, alta de empresa, descargas SAT, usuarios, correo, respaldo, ícono de la bandeja y problemas frecuentes | `5e1ef25` |
| Manual: uso diario con capturas | Pantalla principal, Resumen y Proyección de IVA, CFDI de ingresos y egresos, Administración de XML, Visor de nóminas, Importaciones, Exportaciones, EFOS / EDOS, SINUBE y XML Azulejeras. 11 capturas (1.9 MB) en `wwwroot\ayuda\img` con la empresa de prueba del SAT EKU9003173C9 y 98 CFDI ficticios (el repositorio es público: nunca datos de clientes) | `2e952ce` |
| Resumen | Los importes de las tarjetas se cortaban en laptops y en los mosaicos chicos: la letra se ajusta al ancho de la tarjeta (container query) y al número de caracteres del importe; en mosaicos angostos se quita el ícono. Probado con importes de 14 caracteres a 1100 px | `0057d8e` |
| Visor de nóminas | La ficha del trabajador quedaba detrás del menú lateral y la barra superior: z-index 1500 (el layout usa 1400), también en Acerca de | `b455192` |
| Importaciones | El título era blanco fijo y no se veía en el tema claro; ahora usa el color del tema | `c04dfc0` |
| Capturas del manual | `herramientas\Capturas-Manual\Capturas-Manual.ps1` regenera las 11 capturas sin intervención: compila, genera 98 CFDI ficticios de los últimos tres meses (`generar-demo.mjs`), arranca la app en modo Local con datos nuevos y el PostgreSQL del equipo, `capturas.mjs` da de alta la empresa, indexa y fotografía por CDP; repone la configuración y borra lo temporal. La carpeta de datos se muestra como `C:\CFDIManagerDatos` | `6acae8b` |
| Administración de XML | Columna **Fecha de pago** solo en las pestañas de nómina, entre Fecha emisión y Fecha timbrado (FechaPago del complemento de nómina). Se guarda en `cfdi.fecha_pago_nomina` (ALTER TABLE en `AsegurarTablasAdministracionXml`), se lee del XML la primera vez que se abre una pestaña de nómina, se puede ordenar y la re-sincronización la vuelve a leer | `39947f4` |
| Manual técnico | Página `/manual-tecnico` (solo Administrador, menú del usuario → Manual técnico) con `CFDIManager.Web\Ayuda\ManualTecnico.md`: componentes, instalaciones, base de datos, Storage, procesos en segundo plano, seguridad, configuración, publicación, herramientas, manuales, **procedimiento de la bitácora** y diagnóstico. Muestra también los `Documentacion\*.md` (esta bitácora y las guías), incrustados tal cual para editarlos en un solo lugar; las ligas entre documentos y a secciones funcionan dentro de la app. La bitácora del 26/11 se reorganizó por temas; la guía de escritorio quedó al día (versiones 0.1.0 a 0.1.4, editor, bandeja, publicar sin token) | `2ecd0dd` |

### 30/11: logo nuevo

| Tema | Qué se hizo | Commit |
|---|---|---|
| Logo e ícono | Logo nuevo (carpeta con `</>` y sello verde) a partir de `CFDIManager.Web\logos\CFDI_Manager.jpg`: fondo blanco a transparente, recorte de la marca y del logo completo en `wwwroot\img` (`logo-marca.png`, `logo-cfdi-manager.png`, `apple-touch-icon.png`), `favicon.png`/`favicon.ico` nuevos y `CFDIManager.Escritorio\app.ico` de 16 a 256 px (ventana, ejecutable, bandeja). Reemplaza la caja fuerte del menú lateral (sobre placa blanca, porque el azul marino no se ve en el menú oscuro), del login y de Cambiar contraseña, y se agrega en Acerca de | `6cb006c` |
| Logo en los correos | El encabezado de la plantilla (`PlantillaCorreo`) lleva el símbolo sobre placa blanca antes de "CFDI Manager", como imagen en línea `cid:logo-cfdi-manager`. El PNG de 96 px (`Services\Correo\logo-correo.png`, 13 KB) va incrustado en el ensamblado y `CorreoService` lo adjunta solo cuando el HTML lo usa: aplica a bienvenidas, contraseñas, reportes, cierre de mes, envío de CFDI y la prueba de correo | `6cb006c` |
| Colores del logo | En el menú azul rey el logo se perdía. El encabezado del menú es ahora una franja blanca con el logo completo (solo el símbolo con el menú contraído) y una línea verde `#7cb342`; el menú, la barra de los correos y el fondo del login usan el azul marino del logo (`#113859`) y la opción activa lleva una marca verde `#8bc34a` a la izquierda. Empresas (marcos, pestañas y bordes de Acceso SAT, Archivos SAT y Datos fiscales) y el encabezado del Excel de asignaciones pasan del azul rey al mismo azul marino | `dfb56cd` |
| Íconos del menú en color | Cada ícono del menú lateral tiene su color (tonos claros que se leen sobre el azul marino; ingresos verde, egresos rojo, XML ámbar, SINUBE morado, EFOS naranja, etc.); el texto sigue en blanco. Van en `layout.css` por la clase `bi-*` de cada tarea de `Tareas.cs` | `fbb4a29` |
| Menú en tema oscuro | En el tema oscuro el menú brillaba junto al contenido casi negro: degradado del mismo azul marino más apagado (`#102a43` → `#08182a`) y la franja del logo en blanco suave (`#e4eaf0`) con la línea verde más oscura. El fondo del contenido pasa de casi negro (`#09111f`) a un azul grisáceo más suave (`#151d29`) en `app.css`, `layout.css`, `CfdiConsulta.razor.css` y la paleta de MudBlazor | `fbb4a29` |
| Manuales | Manual de usuario: el logo y los íconos de color del menú, el ícono de la bandeja y un problema frecuente nuevo (sigue el logo anterior: Ctrl+F5 o cerrar sesión de Windows). Registro de cambios: 30 de noviembre (imagen nueva, ícono de la 0.1.5, tema oscuro). Manual técnico: sección **Logo y colores** y el script nuevo `herramientas\Logo\Generar-Logos.ps1` (antes solo estaba en un temporal; regenera todos los logos e íconos, y el del correo sale ahora del original). Guía de escritorio: versión 0.1.5. Las 11 capturas del manual se volvieron a tomar con `Capturas-Manual.ps1` | `a7a6605` |
| SAT Móvil caído | Al verificar la CIEC el SAT respondía 503: la dirección `sm-sat-movilzuul-…cnh.cloudb.sat.gob.mx` mostraba la página "Application is not available" de OpenShift (falla del SAT; también sin credenciales y desde el servidor). `SatMovilCliente` muestra ahora "El SAT Móvil no está disponible en este momento. Es una falla del SAT, no de la CIEC" con respuestas 5xx, sin conexión o sin respuesta a tiempo, al verificar la CIEC y al bajar opinión o constancia; la CIEC no se registra como incorrecta | `a7a6605` |
| App de escritorio 0.1.6 y 0.1.7 | La 0.1.6 (publicada a las 12:20) lleva los colores del logo. La 0.1.7 lleva todo lo del 30/11 en commit (manuales, capturas, script de logos) y el aviso del SAT Móvil | `a7a6605` |
| CIEC: lista contra Accesos SAT | En Accesos SAT, **Validar contraseña** entra al portal del SAT con captcha (`DescargaCiecService`, funcionaba) y el botón de la columna CIEC de la lista usa SAT Móvil sin captcha (caído). Con SAT Móvil caído el aviso de la lista sugiere validar con captcha en Accesos SAT; al volver a la pestaña Empresas se recalcula la columna CIEC (antes seguía en "Sin verificar" aunque ya se hubiera validado con captcha). La 0.1.7 se publicó a las 14:37, antes de este commit: va en la **0.1.8** (publicada a las 15:07) | `ce12483` |
| Nómina recibida en SINUBE | En Importación a SINUBE → Proveedores, un recibo de nómina recibido (PESC730913PB7 como trabajador) salía como "Tipo no marcado" porque Nómina no tiene casilla. Ahora se trata igual que en clientes: tarjeta **Nómina (no se sube)**, "no se sube" en el desglose y estatus `NOMINA` al importar (`ExportacionSinube.razor`, `SinubeService`) | `807a3be` |
| Resumen General | Herramienta nueva de Administración de XML (tarea `xml-resumen-general`, se asigna en Configuración → Usuarios). Ventana para elegir las empresas (las permitidas al usuario, todas marcadas al abrir, con búsqueda y Todas/Ninguna) y Excel con una hoja por empresa elegida, nombre de la hoja = RFC, con el formato de la hoja Resumen de Exportaciones (Ingresos, Nómina, Egresos, Traslados, Pagos: cantidad, subtotal, total): tabla de CFDI EMITIDOS y abajo la de CFDI RECIBIDOS en la misma hoja. Toma el periodo y "Filtrar" de la pantalla (no Emitidos/Recibidos: van los dos); no la pestaña, la búsqueda ni los marcados. Consulta `ObtenerResumenPorTipoAdministracionXml` (agrupada, sin leer XML); `Services\AdministracionXml\ResumenGeneral.cs`. Comprobado con AAL090714841 noviembre: mismos totales que la pantalla | `807a3be` (0.1.9) |

### 01/12: PDF de nómina

| Tema | Qué se hizo | Commit |
|---|---|---|
| Representación impresa de nómina | Plantilla nueva para los CFDI tipo N tomada del recibo de ejemplo (`67506_2026-Semana-48.pdf`, ADMINISTRACIONES HUEHUETOCA): patrón con logo, RFC y registro patronal, folio en recuadro; franja "COMPROBANTE DE NOMINA"; trabajador (número, nombre, RFC, IMSS, departamento, puesto, contrato, CURP, C.P., régimen, jornada) y a la derecha periodo de pago, fecha de pago, días pagados, periodicidad, tipo de nómina, fecha de ingreso, SBC y SDI; percepciones (con los otros pagos, como el subsidio) y deducciones lado a lado con la clave del patrón, totales, total pagado e importe con letra; sellos, cadena original, QR y datos del timbre. `Services\AdministracionXml\RepresentacionNominaPdf.cs`; `RepresentacionImpresaService` la usa sola cuando recibe la ruta del XML y el comprobante es N con complemento de nómina. Aplica a Generar PDF, la vista previa, Descargar PDF (ZIP) y Enviar CFDI. Probado con un recibo de AAT040526RQ9: una página, totales cuadran | `e8e79e1` |
| Empresas asignable a todos los perfiles | La tarea **Empresas** (Configuración) pasa de Administrador y Supervisor a todos los roles, así que en Configuración → Usuarios aparece el grupo Configuración con Empresas para Contador y Consulta. Quien no es Administrador sigue viendo y editando solo sus empresas asignadas y sin alta. Contador y Consulta la reciben desmarcada (`Tareas.DenegadasPorOmision`); para los que ya existían, `AsegurarSeguridad` la marca como quitada una sola vez (clave `migracion:tarea_empresas` en `configuracion_app`): en el servidor, Carlos y Claudia (Contador). Probada la migración en una transacción revertida | `e8e79e1` |
| Alta de empresas sin ser Administrador | Quien tiene la tarea Empresas puede dar de alta (antes solo el Administrador) y editar sus empresas. La empresa nueva se le asigna (`AsignarEmpresaAUsuario`, `usuario_empresas`) y queda como empresa activa; el selector del encabezado vuelve a leer la lista en cada cambio de empresa y el aviso "sin empresas" se quita. En un alta el RFC se revisa contra la base en cuanto tiene 12 o 13 caracteres válidos: si ya existe, aviso bajo el campo y **Registrar empresa** deshabilitado (si es de sus empresas, que la busque en la lista; si no, que pida al Administrador que se la asigne). En la app de escritorio en modo Servidor la revisión es contra la base del servidor (la web corre ahí); en modo Local, contra su propia base. **Empresas por usuario** y la columna Usuarios siguen solo para el Administrador. Corregido de paso: tras un alta el mensaje decía "Los cambios se guardaron" | `e8e79e1` |
| App de escritorio 0.1.10 | Lleva el PDF de nómina y el alta de empresas sin ser Administrador. Publicada en GitHub Releases (`escritorio-v0.1.10`); servicio del servidor publicado con los mismos cambios | `daeca6b` |
| Periodo de trabajo por empresa | Sale de Herramientas (se quita la pestaña) y pasa a **Empresas → General**: Automático (mes en curso) o Mes fijo, por empresa; se guarda con "Guardar cambios" en `configuracion_app` con clave `periodo_trabajo:{empresa_id}`. `PeriodoTrabajoService.De(empresaId)` regresa un `PeriodoEmpresa` (Inicio, Fin, Anio, Mes, MesFijo). Todas las pantallas que abrían en el periodo toman el de la empresa activa y, al cambiar de empresa en el encabezado, se mueven a su periodo (Resumen, Emitidos/Recibidos, Administración de XML, Descargas SAT, Descarga con CIEC, Cierre de mes, Exportaciones, Exportación y Conciliación SINUBE, XML Azulejeras, Visor de nóminas, Recuperar cancelados, Declaraciones); Analizar (varias empresas) propone el de la empresa activa. Migración: si había mes fijo general (`periodo_trabajo`), al primer uso se copia a las empresas sin periodo propio y la clave general se vacía. Servicio del servidor publicado | `f663682` |
| Periodo de trabajo: no dejaba elegir Mes fijo | El select usaba `<option value="@true">`: Blazor lo pinta como atributo booleano (`value=""`) y no se podía leer como bool. Ahora usa `auto`/`fijo`. Servicio publicado | `809c8d2` |
| Periodo de trabajo masivo en Herramientas | Regresa la pestaña **Periodo de trabajo** a Herramientas (primera pestaña): lista de empresas activas con casilla, búsqueda, marcar/desmarcar las visibles y columna con el periodo actual de cada una (Automático o el mes fijo). Arriba se elige Automático o Mes fijo (mes y año, propone el mes anterior) y **Aplicar a N empresas** lo guarda en todas las marcadas (con confirmación). Empresas → General conserva su campo para una sola empresa. Servicio publicado | `d5406fc` |
| Periodo de trabajo: color por mes | En la lista de Herramientas → Periodo de trabajo la cápsula del mes fijo tiene un color propio por mes (enero azul, febrero violeta, marzo rosa, abril rojo, mayo naranja, junio amarillo, julio lima, agosto verde, septiembre verde azulado, octubre cian, noviembre índigo, diciembre café). Servicio publicado | `bff217d` |
| Manuales: periodo de trabajo | `Manual.md`: sección nueva **Periodo de trabajo** (por empresa, en Empresas → General o masivo en Herramientas, colores por mes) y el campo en General; `Novedades.md`: entrada del 1/12; `ManualTecnico.md`: clave `periodo_trabajo:<empresa_id>`, `PeriodoTrabajoService` y la migración de la clave general. Servicio publicado | `ac951a0` |
| Apagado del servicio: se caía al detenerlo | Causa (Visor de eventos, 8:23 y 8:43 p. m.): el apagado pasaba de los 30 s de `HostOptions.ShutdownTimeout` y `WindowsServiceLifetime.StopAsync` lanzaba `OperationCanceledException` sin atrapar: el proceso se caía (Application Error 1000) y el servicio quedaba en StopPending ese rato. Coincidió las dos veces con una pasada de la descarga automática del SAT en curso; no se pudo confirmar qué parte tardaba porque el servicio solo registra avisos y errores. Cambios: `ShutdownTimeout` 25 s y `ServicesStopConcurrently`; `app.Run()` atrapa esa excepción y sale limpio; `Services\MedidorApagado.cs` (`IHostedLifecycleService`) anota en el Visor de eventos, si el apagado pasa de 5 s, cada 5 s qué `BackgroundService` sigue sin terminar (o que falta la web) y el total. `Actualizar-Servicio.ps1`: ya no usa `Start-Process -Wait` (con el pwsh de herramienta de .NET regresaba antes de que terminara la ventana de administrador y el servicio quedaba detenido) sino que espera la línea final de `actualizar.log`; detiene con `-NoWait` y, si en 60 s no se detiene, cierra su proceso y sigue. Manual técnico y guía de publicación actualizados. Publicado: el servicio se detuvo en 1 s | `66ccdfe` |

### 02/12: descarga SAT con fecha final futura

| Tema | Qué se hizo | Commit |
|---|---|---|
| Descargas SAT: fecha final futura | Pedir el año en curso completo (01/01–31/12) lo rechazaba el SAT con "301 XML Mal Formado… Fecha final invalida": el Web Service no acepta una `FechaFinal` posterior al momento de la solicitud (no limita el rango). `SatDescargaService.CrearSolicitudAsync` recorta la fecha final a hace un minuto si es futura y lo anota en el mensaje de la solicitud. Aplica a la pantalla, la descarga automática y los metadatos. Servicio publicado | `9e52238` |

### 02/12: reporte anual en Administración de XML

| Tema | Qué se hizo | Commit |
|---|---|---|
| Reporte anual | Opción nueva **Reporte anual (análisis por mes y anual)** en "Nvo. reporte de" (tarea `xml-rep-anual`, ruta `anual`; se ve solo con un año elegido). Toma todo el año del lado de la pantalla (emitidos o recibidos) con la búsqueda, sin meses, días, pestaña, filtro ni renglones marcados (también al adjuntarlo en Enviar por correo). `ReporteGeneral.Anual.cs`: hojas **Resumen Anual** (10 KPIs: facturado, NC, neto, promedio mensual, IVA neto, mejor y peor mes, 2º vs 1º semestre, clientes/proveedores, cancelados; gráfico de columnas facturado/NC/neto con línea de neto acumulado; análisis por tipo de CFDI; por trimestre; top 10 contrapartes), **Análisis Mensual** (enero a diciembre: facturas, NC, neto, % del año, vs. mes anterior, acumulado, base, IVA, retenciones, pagos, nómina, traslados, cancelados; total, promedio, máximo y mínimo), **Mensual por Cliente/Proveedor** (neto por mes, con mapa de calor) y **Detalle** (`TblAnual`, de la que leen las fórmulas). Importes en MXN con el tipo de cambio del CFDI; cancelados aparte. Probado con datos sintéticos: validación OpenXML sin errores y recalculado en Excel sin errores. Servicio publicado | `199a21d` |

### 02/12: Empresas, periodo de trabajo y pestañas de color

| Tema | Qué se hizo | Commit |
|---|---|---|
| Periodo de trabajo en Empresas | El panel de Herramientas → Periodo de trabajo pasó a `Components\Herramientas\PeriodoTrabajoPanel.razor` y se usa en las dos pantallas: Herramientas (empresas activas) y una pestaña nueva **Periodo de trabajo** en Empresas (las empresas que el usuario ve). Si cambia el de la empresa abierta, General lo muestra al momento | `b8db285` |
| Empresas: lista | Pestañas con color propio (icono, borde y fondo de la activa). La fila ya no abre la empresa: se modifica con clic en el RFC o en la razón social. La cápsula de Opinión (lista y cabecera) abre el PDF de la última opinión SAT en otra pestaña. Servicio publicado (el primer intento se cortó con el servicio detenido; se volvió a correr `Actualizar-Servicio.ps1`) | `b8db285` |
| Empresas: CSF y botones de acciones | Dos acciones nuevas: **Consultar CSF** (abre el PDF guardado; apagado si no hay) y **Descargar CSF** (con CIEC baja la vigente del SAT, la guarda y actualiza regímenes; sin CIEC entrega la guardada; el PDF se descarga con `descargarArchivoBase64`). Los botones de Acciones ya no son un grupo con contorno: van separados, con degradado de color (editar azul, e.firma verde, CSF violeta y verde azulado, desactivar rojo, activar verde), sombra y efecto al pasar el mouse; mismos iconos. Servicio publicado | `4ea13ee` |

### 02/12: menú reordenado y DIOT

| Tema | Qué se hizo | Commit |
|---|---|---|
| Orden del menú | Resumen, CFDI de ingresos, CFDI de egresos · Administración de XML, Descargas SAT · Importaciones, Exportaciones, Importación a SINUBE, Conciliación SINUBE, XML Azulejeras · EFOS / EDOS, DIOT, Empresas, Usuarios, Correo, Herramientas. Cada "·" es una línea divisoria tenue (`Tarea.DivisorAntes`, `hr.menu-divisor` en `layout.css`); va dentro del permiso de la opción que la lleva | `12f4ab2` |
| DIOT | Tarea nueva `diot` (Administrador, Supervisor, Contador) con submenú **Catálogo de proveedores** (`diot/proveedores`), **Calcular DIOT** (`diot/calcular`) y **Generar TXT** (`diot/txt`). `Pages\Diot.razor` atiende las tres rutas; por ahora solo el encabezado, el contenido falta. Servicio publicado | `12f4ab2` |
| DIOT: catálogo, cálculo y TXT | Integrado el prototipo DiotGenerator (`CatalogoSinube.cs` + `Program.cs`) en `Services\Diot\DiotService.cs`. **Catálogo**: `SELECT * FROM DbProveedor` por el getpost que ya usa la app (`SinubeDatosService.ConsultarAsync`: POST paginado, no el GET con `dat` Base64 del prototipo); busca los campos `rfcProveedor`, `tipoOperacion`, `tipoTerceros` (o el único que contenga "operacion"/"tercero"); si no están, el error lista los nombres de campo que trajo SINUBE. Normaliza a códigos SAT (tercero 04/05/15; operación 02/03/06/07/08/85/87, también desde texto) y guarda copia en `diot_proveedores` con el valor original. **Cálculo**: lee el catálogo en vivo antes de cada cálculo (si falla, usa la copia y lo avisa); recibidos de la bóveda leyendo su XML: PUE y notas de crédito por fecha de emisión, complementos con FechaPago en el mes (emitidos hasta 3 meses después). Cada documento pagado: proporcional a lo pagado con el desglose de la factura (se busca por UUID en toda la bóveda); si no está, `ImpuestosDR` del complemento; si tampoco, estimado al 16 %. Tasa 0, exento (sin IVA trasladado), no objeto (ObjetoImp 01), IVA retenido, tipo de cambio; notas de crédito neteadas contra el valor (como SINUBE). Revisiones: proveedor sin catálogo, pago de factura no PPD, devolución mayor al valor, extranjero, otra tasa. **TXT**: 54 campos, UTF-8 sin BOM, CRLF, redondeo art. 20 CFF, `DIOT_<RFC>_<AAAAMM>.txt`. Probado con BTM141125TA7 octubre 2026: 144 renglones, ~17 s; IVA 4.235 M contra 4.251 M de `DiotBovedaService` (diferencias explicadas: notas mayores al valor, un pago de factura PUE que el control cuenta doble, y prorrateo de pagos parciales contra `ImpuestosDR`). Manual de usuario (sección DIOT), Novedades y Manual técnico (sección DIOT, tareas y divisores) actualizados. Servicio publicado | `a22a10c` |
| DIOT: lectura del catálogo | Con `SELECT *` SINUBE regresó solo los campos del primer proveedor (sin `tipoOperacion` ni `tipoTerceros`) y el catálogo daba error. Revisado el código público del portal de SINUBE (permutación GWT de `sinube.app/sifec`): el proveedor guarda la **clave** de los catálogos de la empresa `DbTipoOperacion` y `DbTipoTerceros`, que el portal lee con `SELECT tipoOperacion, descripcion FROM DbTipoOperacion` y `SELECT tipoTerceros, descripcion FROM DbTipoTerceros`. Ahora se piden los campos por nombre y el código SAT sale de la descripción ("OTROS" → 85, "PROVEEDOR NACIONAL" → 04) o de la clave. Conversión probada con las descripciones de SINUBE. Manual técnico actualizado. Servicio publicado | `4a3f407` |
| DIOT: dónde está el tipo del proveedor | SINUBE respondió "No puede usar el campo '.tipoOperacion' pues no existe en 'DbProveedor'": la pestaña Cuentas → DIOT no está en `DbProveedor` (el portal arma el proveedor en el servidor, `SerProveedor`). Ahora se lee `proveedor, rfcProveedor, razonSocial` de `DbProveedor` y el tipo de operación y de tercero se buscan por número de proveedor en `DbProveedorSucursal`, `DbProveedorBlob` o `DbProveedor_A` (la primera que los tenga; gana la sucursal configurada). Si ninguna, el error lista los campos de cada una para ubicarlos. Sin probar contra SINUBE (no hay acceso desde la sesión). Servicio publicado | `5993a5d` |
| DIOT: `DbProveedor_A` | El diagnóstico mostró que la pestaña Cuentas → DIOT del proveedor está en `DbProveedor_A` (llave `cliente` = número de proveedor), con `tipoOperacion`, `tipoTerceros` y los datos del extranjero (`numeroIdFiscal`, `nombreExtranjero`, `paisResidencia`). Consulta directa a esa entidad (se quitó la búsqueda en varias); si nada cruza con los proveedores, error en vez de catálogo vacío. Columnas nuevas `id_fiscal`, `nombre_extranjero`, `pais_residencia` en `diot_proveedores`; van a los campos 4 a 6 del TXT para tercero 05. Manuales actualizados. Servicio publicado | `116beec` |
| DIOT: prueba en producción | Probado por el usuario: **Actualizar de SINUBE** llenó el catálogo desde `DbProveedor_A` y **Calcular DIOT** usó los tipos de SINUBE (sin "Proveedor sin catálogo"). Solo quedaron 2 revisiones "Devolución pendiente" (notas de crédito mayores que el valor del mes del proveedor), pendiente definir con el contador si el sobrante va al campo 13 | — |
| DIOT: conciliación con SINUBE | Analizada en el código público del portal de SINUBE la pantalla Contabilidad → Declaraciones → DIOT → Generación de DIOT (`CpsGenerarDIOT`): Ejercicio, Periodo, "Incluir movimientos anteriores no aplicados", Cargar datos (RPC GWT `getDiotParaDeclaracion`), Aplicar, Guardar datos (`guardaPeriodoDIOT`), Cambiar de proveedor, Cheque no cobrado, y el grid de `DbPolizaDiot` (aplicado, mesAplicacion, mesPoliza, RFC, póliza, actos 16/11/8 %, tasa 0, exentos, IVA retenido, IVA no acreditable). Opción nueva **DIOT → Conciliar con SINUBE** (`diot/conciliar`, `DiotService.Conciliacion.cs`): lee `DbPolizaDiot` por getpost (por `mesPoliza` y por `mesAplicacion`), descripciones y canceladas de `DbPoliza`, y cruza por RFC contra el cálculo de CFDI (actos 16 % neto de notas, tasa 0, exentos + no objeto, IVA retenido; tolerancia $1). Estados Cuadra / Diferencia / Solo SINUBE / Solo CFDI, detalle de pólizas por proveedor y Excel (resumen + pólizas). No modifica nada en SINUBE. Sin probar contra SINUBE (no hay acceso desde la sesión). Manuales actualizados. Servicio publicado | `74b4006` |
| DIOT: conciliación más compacta | Probada por el usuario con AAL090714841 octubre 2026 (75 proveedores, 52 cuadran, 182 movimientos, todos sin aplicar en SINUBE). Tabla compactada: tasa 0, exentos e IVA retenido pasan a una columna **Otras dif.** con insignias solo de lo que no cuadra; el proveedor se recorta con su nombre completo al pasar el mouse; al abrir el renglón, cuadro SINUBE contra CFDI por concepto. Manual actualizado. Servicio publicado | `784a2b7` |
| DIOT: causa por CFDI de la póliza | Probada con Unipromtex octubre 2026: SINUBE 3,997,740 contra CFDI 3,003,173 (39 de 232 cuadran; las 8 filas de la TRAN 132, sin aplicar, quedan fuera por cancelada; Coquis Textiles 940 mil solo en SINUBE). Ahora cada movimiento trae los CFDI de su póliza (`DbPolizaDetComprobantes`: uuid, rfc, monto, por póliza y RFC) y una causa: entra al mes, XML no está en la bóveda, PPD sin complemento de pago, PPD pagada en otro mes (con la fecha), PUE de otro mes, CFDI cancelado. `ObtenerRecibidosPorUuid` en el repositorio; `DiotCalculo.UsoUuid` y `FechasPago` registran cómo entró cada UUID. Las dos causas principales se ven bajo el proveedor; hoja **CFDI de pólizas** en el Excel. Sin probar contra SINUBE. Manuales actualizados. Servicio publicado | `47be2ea` |

### 03/12: DIOT con pólizas de pago, escritorio 0.1.14 y respaldo

| Tema | Qué se hizo | Commit |
|---|---|---|
| DIOT: PPD sin complemento por póliza | Decidido con el contador (opción b): hay proveedores que no emiten el complemento de pago y el contador registra el pago con la póliza. Revisado en la bóveda: Unipromtex tiene 52 complementos recibidos en octubre, ninguno de Coquis Textiles (CTE2204049B3, 10 facturas PPD sin complemento). Ahora `CalcularAsync` lee los movimientos de `DbPolizaDiot` del mes (aplicados al mes y no aplicados con póliza del mes, sin canceladas) y sus UUID de `DbPolizaDetComprobantes` del mismo RFC (`PagosPolizasAsync`); una factura PPD de la bóveda que no entró y que ningún complemento leído paga se suma proporcional a `min(1, monto / total en pesos)`, se marca en Revisiones ("PPD sin complemento") y en la conciliación sale como "Entra al mes". La conciliación lee las pólizas una vez y se las pasa al cálculo. Calcular DIOT muestra cuántas entraron así. Sin probar contra SINUBE (falta confirmar que `monto` es lo pagado). Manuales y Novedades actualizados. Servicio sin publicar | `93d8b44` |
| DIOT: notas ilegibles en la conciliación | Reportado por el usuario con captura: al abrir un proveedor, las notas del cálculo (p. ej. "Pago de factura que no está en la bóveda…") y los encabezados del comparativo casi no se veían en modo oscuro. La fila abierta usaba `table-light` (fondo claro fijo) con texto `text-body-secondary` del tema oscuro; ahora usa `--bs-table-bg: var(--bs-tertiary-bg)` y sigue el tema. Corregido también el espacio en "· Catálogo" del resumen de Calcular DIOT. Servicio sin publicar | `7650e39` |
| DIOT: UUID completo y cancelados sin XML | Pedido por el usuario con captura (dos CFDI de pólizas "XML no está en la bóveda" con el UUID recortado). La conciliación muestra el UUID completo (seleccionable) y el monto bajo Actos 16 %. Para los UUID sin XML se consultan los metadatos del SAT (`ObtenerMetadatosRecibidosPorUuid`, `sat_metadatos`): cancelado → causa **Cancelado (sin XML)** en rojo con la fecha de cancelación (el SAT no entrega el XML de un cancelado; hay que quitarlo de la póliza en SINUBE); vigente → emisor, fecha y monto para descargarlo; sin metadatos → descargar los metadatos de su mes. Los dos UUID de la captura (6D92984A…, 82CF4C47…) no están ni en la bóveda ni en los metadatos: de Unipromtex solo hay metadatos de oct y nov 2026. Manuales y Novedades actualizados. Servicio sin publicar | `875a91c` |
| DIOT: monto de la póliza al doble | El usuario descargó septiembre (faltaban 478 XML de recibidos) y aparecieron los dos UUID de la captura: 6D92984A… y 82CF4C47…, facturas PUE de STE9204077W5 del 25 y 29/09/2026 por 1,180.06 y 963.41. La conciliación mostraba 2,360.12 y 1,926.82: `DbPolizaDetComprobantes` liga el mismo UUID en dos renglones de la póliza (cargo y abono) y se sumaban. Ahora se toma el mayor por póliza; también corrige la proporción de las PPD sin complemento que entran por póliza. Esos dos CFDI quedan como "PUE de otro mes": cuentan en septiembre y la póliza de SINUBE los pone en octubre. Servicio sin publicar | `d192e1c` |
| Escritorio: instalación con usuario con acento | Reportado por el usuario al instalar en una PC: "No se pudo crear la base de datos … FATAL: secuencia de bytes no válida para codificación UTF8: 0xe1 0x6e 0x64" ("ánd" en Windows-1252, p. ej. Hernández). La app vive en `C:\Users\<usuario>\AppData\Local\…\pgsql` y `initdb` mete la ruta de `share` en un `COPY` (`sql_features.txt`) que PostgreSQL lee como UTF-8. Reproducido aquí copiando PostgreSQL 18 a una carpeta `Hernández\pgsql`: sin `-L` falla igual; con `-L` a una copia de `share` en ruta ASCII crea la base y el servidor arranca desde la ruta con acento. Ahora `CrearClusterAsync` copia `share` a `{CarpetaDatos}\pgsql-share` si la ruta tiene acentos, pasa `-L` y la borra al terminar; el archivo de contraseña de initdb va a la carpeta de datos. Configuración rechaza una carpeta de datos con acentos o ñ. Publicada en la versión 0.1.14 | `b3e6a82` |
| Escritorio 0.1.14 publicada | Con `Publicar-Escritorio.ps1 -Version 0.1.14 -Subir`: instalador de 71 MB y release `escritorio-v0.1.14` en GitHub (Setup, Portable, full y delta). Incluye la creación de la base con usuario de Windows con acento | `610e216` |
| Escritorio: respaldo y restauración | Pedido por el usuario: respaldar la información de una PC y restaurarla al instalar en otra, dentro de Herramientas. **Respaldo**: el ZIP lleva `respaldo.json` (`ManifiestoRespaldo`: versión, equipo, fecha, carpeta de Storage, modo, llaves) y, si hay **Contraseña del respaldo** (Herramientas → Respaldo, guardada con Data Protection por equipo), `llaves.cifradas`: las llaves de Data Protection descifradas con su propio descifrador (DPAPI o clave maestra) y cifradas con AES-GCM y PBKDF2-SHA256 (600 000 iteraciones) — `LlavesRespaldo.cs`. Sin ellas, en otra PC no se leen CIEC, SINUBE, correo ni la e.firma (DPAPI del equipo). El respaldo diario (`RespaldoHostedService`) ahora también corre en la app de escritorio. **Restaurar** (`RestauracionService`, solo `ModoApp.Escritorio` y rol Administrador): busca ZIP en la carpeta, Diarios y Mensuales; valida la contraseña antes de tocar nada; `pg_restore` a `cfdi_manager_restaurando`; cambia el inicio de las rutas absolutas (columnas de texto `%ruta%` y `xml_path`, sin distinguir mayúsculas y solo en límite de carpeta) de la carpeta de Storage de origen (del manifiesto o deducida de `cfdi.ruta_xml`) a la de esta PC; aparta el Storage actual en `Storage_antes_de_restaurar_…`; extrae Storage (sin Temporal); borra la base actual (`WITH (FORCE)`) y renombra la restaurada; quita las llaves de la otra PC e importa las del respaldo protegidas con lo de esta PC. Si falla antes del cambio de base, regresa Storage y borra la temporal. Al terminar, `cfdiEscritorio.reiniciar()` → `Puente` "reiniciar" → `MainWindow.ReiniciarLocal` reinicia la web. Probado con dos programas de prueba contra un PostgreSQL 18 aislado (puerto 5498): 18 comprobaciones (contraseña mala no toca nada, rutas, prefijo parecido `StorageX` sin cambio, Temporal no se extrae, Storage apartado, llaves) y una ida y vuelta Respaldar ahora en "PC A" → Restaurar en "PC B" con otra carpeta de datos, que lee la CIEC cifrada en A. Sin probar en la app de escritorio real (reinicio por el puente). Manual, Manual técnico, Novedades y Guía de escritorio (prueba 15) actualizados | `29b6223` |
| Manuales y guías al día | Pedido por el usuario. **Guía de escritorio**: versiones 0.1.10 a 0.1.15 (0.1.11 a 0.1.13 se publicaron sin commit de versión; su contenido salió de los commits entre publicaciones), carpeta de datos sin acentos y copia de `share` para `initdb`, restaurar otra PC al instalar. **Manual**: carpeta de datos sin acentos y liga a Restaurar desde la instalación propia. **Manual técnico**: llaves DPAPI y respaldo, `initdb -L`, monto mayor por UUID en la póliza. **Novedades**: monto de la póliza, notas en tema oscuro, usuario con acento. **Historial**: sección 03/12 con las filas de hoy (estaban bajo 02/12), Dónde está cada cosa (versiones hasta 0.1.15, llaves, respaldo y restauración) y Pendientes (DIOT, prueba 15 de la 0.1.15). Capturas del manual sin regenerar | `444a7f1` |
| Escritorio 0.1.15 publicada | Publicada por el usuario en GitHub Releases (`escritorio-v0.1.15`). Trae el respaldo con contraseña y Restaurar en Herramientas → Respaldo, y el respaldo diario en la app. Falta la prueba 15 de la Guía de escritorio | `3f693ca` |
| Constancia y opinión con captcha | Pedido por el usuario: el SAT Móvil lleva muchos días sin funcionar ("El SAT Móvil no está disponible en este momento…"). Segunda opción por el portal del SAT con CIEC y captcha: `PortalSatDocumentos` (constancia por `rfcampc.siat.sat.gob.mx/app/seg/cont/accesoC?url=/PTSC/IdcSiat/IdcGeneraConstancia.jsf`, login `login.siat` `id=mat-ptsc-totp`; opinión por `ptsc32d.clouda.sat.gob.mx/?/reporteOpinion32DContribuyente`, login `loginda.siat` `id=ciec` con OAuth). Revisado sin sesión: los dos llegan al formulario de CIEC (`Ecom_User_ID`, `Ecom_Password`, `userCaptcha`) y el captcha se obtiene (el primer GET al login de la constancia regresa vacío: se repite). Lo de después del login (buscar el PDF: respuesta PDF, base64, iframe/liga o botón "Generar…") **no está probado**: deja cada paso en `Storage\Diagnostico\SatDocumentos`. En Empresas → General → Archivos SAT: botones **CSF con captcha** y **Con captcha**; el panel se abre solo si falla el SAT Móvil. `CaptchaSat` acepta `PedirCaptcha`/`Enviar` para otros portales. El captcha se convierte a mayúsculas al teclear (CaptchaSat y Declaraciones). Manual, Manual técnico y Novedades actualizados. Servicio sin publicar | `f89b9b6` |

### 04/12: Importación a SINUBE con columna Bóveda

| Tema | Qué se hizo | Commit |
|---|---|---|
| SINUBE: columna Bóveda en el desglose | Pedido por el usuario con captura: el desglose por tipo de "Revisar en SINUBE" (clientes y proveedores) trae una columna **Bóveda** antes de XML con los CFDI de la base del mismo mes (`ContarBovedaPorTipo`: emitidos o recibidos por `tipo_cfdi` y `fecha_emision`). se resalta si no cuadra con los XML de la carpeta; un tipo que solo está en la bóveda también sale. Servicio publicado | `1160768` |
| Administración XML: KPI de los marcados | Pedido por el usuario con captura: al marcar CFDI, las tarjetas de totales por tipo (Facturas, Nómina, Notas de crédito, Traslados, Pagos, Archivos XML) suman solo los marcados (`TotalesKpi`: `ObtenerTotalesAdministracionXml` con `Ids`, guardado mientras no cambien las marcas); sin marcas o con "todo el filtro", los del filtro. Con marcados las tarjetas llevan contorno punteado y el título dice "(marcados)". Vigente / Cancelado del pie siguen siendo del filtro. Servicio publicado | `9a40f9a` |
| Administración XML: Vigente y Cancelado de los marcados | Pedido por el usuario: los chips Vigente y Cancelado del pie también suman solo los marcados (usan `TotalesKpi`); sin marcas o con "todo el filtro", los del filtro. Servicio publicado (por el usuario) | `b248af1` |
| Cierre de mes como opción del menú | Pedido por el usuario con captura del submenú: la tarjeta Cierre de mes sale de Descargas SAT y pasa a su propia página, **Administración de XML → Cierre de mes** (`administracion-xml/cierre-mes`, `CierreMes.razor` con `CierreMesPanel`), debajo de Visor de nóminas. Pide el permiso de Descargas SAT: `OpcionMenu` acepta `Tarea` y el menú solo muestra la opción a quien la tiene. Icono `bi-calendar-check` en fucsia (#e879f9); los títulos de Cierre de mes y Descarga XML SAT llevan su icono con el color del menú. Conciliacion_SINUBE_vs_SAT.md actualizado. Servicio publicado | `37b79d7` |
| Cierre de mes: tarjetas y lista | Pedido por el usuario con captura de la página nueva. `CierreMesPanel`: barra con Año, Mes, Ejecutar cierre y el horario automático en tooltip (sin el título y el párrafo repetidos); tarjetas de color del cierre del mes elegido o, si no tiene, del más reciente (Emitidos SAT azul, Recibidos SAT verde, XML descargados cian, Cancelados sin XML ámbar, Pendientes rojo si hay y gris si no) con su estado y cuándo; historial ordenado por periodo descendente (antes por ejecución: 202012 salía al final), periodo como "Noviembre 2026", encabezados en una línea, números tabulares, estado con icono, columna Origen (automático / manual) y clic en un renglón para elegir ese mes. Estilos en `CierreMesPanel.razor.css`. Servicio publicado | `37b79d7` |
| Descarga XML SAT: tarjetas de color en 3D | Pedido por el usuario con captura (pestaña Con e.firma). Cada tarjeta lleva su tono (e.firma ámbar, Nueva solicitud azul, Solicitudes cian, CFDI en el SAT morado): degradado desde la esquina, borde izquierdo del color, sombra en capas teñida y se levanta al pasar el mouse; encabezado con icono en círculo (la tarjeta de la e.firma ahora tiene título). El párrafo de ayuda de Nueva solicitud pasa al tooltip de un icono. Solicitudes muestra cuántas hay por estado (descargadas, terminadas, en proceso, error); tablas con encabezado en mayúsculas pequeñas en una línea y números tabulares. Estilos en `SatDescargas.razor.css`. La pestaña Con CIEC no cambia. Servicio publicado | `37c631c` |
| Descarga XML SAT: pestaña Con CIEC en 3D | Pedido por el usuario con captura: la pestaña Con CIEC con el mismo estilo que e.firma. Los estilos pasan de `SatDescargas.razor.css` a `wwwroot/css/tarjetas.css` (global, en `App.razor`; los tonos solo dentro de `.tarjeta-3d`). `DescargaCiec`: Iniciar sesión en ámbar con el RFC en pastilla, Consulta en el portal en azul y resultados en cian, encabezados con icono; los párrafos de ayuda pasan al tooltip de un icono. Servicio publicado | `fe23797` |
| Descarga XML SAT: colores del portal del SAT y logo | Pedido por el usuario con captura del portal del SAT. Las tarjetas de las dos pestañas usan la paleta del portal: guinda #9D2449 (e.firma / Iniciar sesión), vino #611232 (Nueva solicitud / Consulta), dorado #BC955C (Solicitudes / resultados) y verde #235B4E (CFDI en el SAT); botón primario guinda, Probar certificados dorado y pestaña activa con línea guinda (`.portal-sat` en `tarjetas.css`). Logo del SAT (`wwwroot/img/logo-sat.png`, recortado de la captura del usuario, 126×36) sobre placa blanca en la primera tarjeta de cada pestaña. Servicio publicado | `1a99fc0` |
| Cierre de mes en 3D | Pedido por el usuario: la barra de periodo (fucsia, el color de su icono en el menú; `tono-fucsia` en `tarjetas.css`) y el historial (azul, con encabezado "Historial" e icono) usan `tarjeta-3d`; las tarjetas de números llevan la misma sombra en capas, se levantan al pasar el mouse y el icono va en círculo con relieve. Servicio publicado (con a7b0b2f) | `439caef` |
| Proyección de IVA: cancelados, arrastre, pendientes PPD | Pedido por el usuario con una lista de 5 puntos (cobranza real, pagos con CFDI, retenciones, arrastre del saldo a favor, salida de efectivo el 17 del mes siguiente); los puntos 1 a 3 ya se cumplían. **Error corregido**: los impuestos del resumen incluían CFDI cancelados (la DIOT no); ahora `ConsultarImpuestos` excluye `estado_sat ILIKE 'cancel%'` en facturas y complementos. `ConsultarImpuestos` sirve al periodo y por mes. **Arrastre**: `ObtenerProyeccionIva` da el IVA de enero a la fecha final; el saldo a favor pasa de mes a mes desde el **saldo a favor al 1 de enero** (tabla `iva_saldo_inicial` por empresa y año, lo captura el usuario). La tarjeta del periodo resta el saldo a favor anterior y muestra la fecha límite (17 del mes siguiente, lunes si cae en fin de semana). **Pendientes**: tabla `cfdi_pagos_doctos` (IdDocumento, ImpPagado, ImpSaldoInsoluto de cada complemento, leída del XML la primera vez, columna `cfdi.pago_doctos_leidos`; la resincronización la borra). Saldo de cada PPD de los últimos 12 meses = total − ImpPagado − notas de crédito relacionadas 01/03/07, a la fecha final; IVA proporcional al saldo, en MXN con el tipo de cambio de la factura. Probado con las empresas 1 y 24 (primera lectura de XML de 12 s; después 0.1 a 0.4 s). 48 complementos emitidos y 27 recibidos de la empresa 1 no tienen XML en disco. Manual y Novedades actualizados. Servicio publicado | `a7b0b2f` |
| Empresas: vista compacta y lista profesional | Pedido por el usuario con captura. Encabezado en una línea ("Empresas" con el número de empresas en pastilla, sin el párrafo de ayuda) y botones de 34 px (Nueva empresa en azul marino). Se quita la cabecera "Catálogo / Empresas registradas": las pestañas y, a la derecha, la búsqueda con icono (con "N de M" al filtrar) o la empresa abierta (nombre, ID y opinión) van en una sola barra (`pf-barra`). Lista: filas más bajas, encabezado gris claro, resalte al pasar el mouse y barra azul a la izquierda en la empresa abierta; FIEL y Vence en una columna **e.firma** (fecha de vencimiento en verde, ámbar a 60 días o menos, "Vencida" en rojo); chips propios (`chip-success/warning/danger/info/secondary`) para e.firma y CIEC (textos cortos: Correcta, Incorrecta, Ilegible, Sin verificar, Sin capturar); usuarios con avatar de inicial; estado con punto de color; empresas inactivas atenuadas; acciones como botones de contorno con el icono de color (antes degradados 3D). Claro y oscuro. Servicio publicado | `687146e` |
| Empresas: pestañas con fichas | Pedido por el usuario con captura de General ("aplica lo mismo a las otras tarjetas"; "si es necesario crea una clase"). Componente nuevo `Components/Empresas/Ficha.razor` (Titulo, Icono, Color, Ayuda en tooltip, `Extra` a la derecha de la cabecera, SinPadding) y clases globales en `tarjetas.css` dentro de `.empresas-page` (`ficha*`, `fichas-2`, `campos`/`campo c3–c12` de 34 px, `datos`, `renglones`, `boton`, `opciones`). **General**: ficha Datos generales en rejilla (RFC, razón social, nombre corto, ruta XML de solo lectura, periodo) con Activa en la cabecera; ayudas en tooltip. **Archivos SAT**: cuatro fichas (Certificados digitales, Constancia, Opiniones SAT/IMSS en renglones, Declaraciones con conteo). **Datos fiscales**: constancia con botón en la cabecera, datos en dos columnas y regímenes, actividades y obligaciones en fichas plegables de renglones. **Accesos SAT**: fichas CIEC, e.firma, Descarga automática (interruptor en la cabecera, ayudas en tooltip) y Funcionalidades (interruptores). **Declaraciones**: mismo aspecto por CSS. Guardar/Cancelar compactos. Periodo de trabajo y Analizar sin cambio. Servicio publicado | `687146e` |
| Empresas: acciones con color | Pedido por el usuario con captura (tema oscuro): los botones de acciones habían quedado de contorno; vuelven a su color con degradado (editar azul, estado SAT verde, CSF morado, descargar CSF verde azulado, desactivar rojo) en el tamaño compacto de 1.85 rem, con brillo al pasar el mouse. Servicio publicado | `64a1f42` |
| Importación a SINUBE compacta; Herramientas SINUBE en Empresas | Pedido por el usuario con captura. **Importación a SINUBE**: encabezado en una línea con la empresa activa → su destino en SINUBE (chip que liga a la configuración; sin la tarjeta "Empresa activa" ni el párrafo de ayuda); tres pestañas de color (Facturas de clientes azul, Facturas de proveedores verde azulado, Clientes sin folio violeta; `Pestanas` con `--tab`); el panel lleva arriba el color de la pestaña, campos de 34 px y botones compactos. **Herramientas** sale de la página y pasa a **Empresas → Herramientas SINUBE** (`Components/Empresas/HerramientasSinubeTab.razor`, con `Ficha`): acceso a SINUBE, series alternas de clientes y proveedores, nombre de los XML (criterio en lista), ZIP renombrado, Guardar / Probar acceso e historial de envíos, de la empresa abierta (antes de la activa). Va fuera del formulario de la empresa y oculta su Guardar. `configuracion/empresas?tab=Sinube` abre la pestaña con la empresa activa; lo usan el aviso "Falta configurar" de la importación y las ligas de Conciliación SINUBE, DIOT y XML Azulejeras. Manual y Novedades actualizados. Servicio publicado | `64a1f42` |
| Empresas para todos; Herramientas SINUBE con su permiso | Pedido por el usuario: "Empresas ya debe de quedar para todos, si no cómo van a gestionar sus empresas". La tarea `empresas` pasa a **fija** (como Resumen: todos los roles la tienen y ya no se puede quitar en Configuración → Usuarios). La pestaña **Herramientas SINUBE** solo aparece (y solo se abre con `?tab=Sinube`) para quien tiene el permiso de Importación a SINUBE (`Tarea:exportacion-sinube`, revisado con `IAuthorizationService` al abrir Empresas). Servicio publicado | `64a1f42` |
| Conciliación SINUBE compacta y logo de SINUBE | Pedido por el usuario con el logo de SINUBE. **Conciliación SINUBE vs SAT**: encabezado en una línea (el párrafo pasa al tooltip de un icono) con la empresa activa y el logo; Proveedores (verde azulado) y Clientes (azul) pasan de botones a pestañas de color (`Pestanas`); el panel del periodo lleva arriba el color de la pestaña, etiquetas en mayúsculas pequeñas, controles y botones de 34 px; tarjetas con borde fino, encabezado de la tabla gris claro en mayúsculas; mensaje vacío corto. **Logo**: `wwwroot/img/logo-sinube.png` (recortado del que pegó el usuario, 160×56) en `.logo-sinube` (`tarjetas.css`, placa blanca) en los encabezados de Importación y Conciliación. Servicio publicado | `463e3f1` |
| CFDI emitidos y recibidos compactos | Pedido por el usuario: "aplica el mismo criterio a CFDI ingresos y egresos". `CfdiConsultaBase` (usada por `cfdi/emitidos` y `cfdi/recibidos`): encabezado en una línea (eyebrow "CFDI de ingresos/egresos", título con tooltip de uso, chip de la empresa activa; sin la descripción suelta); color de acento por página (`ColorAcento`: emitidos azul #2563eb, recibidos verde azulado #0d9488) en la franja superior del panel de filtros y del detalle; filtros con etiquetas en mayúsculas pequeñas, controles de 34 px (también la fecha, con `::deep`) y Consultar en azul marino; totalizadores más bajos (icono de 2 rem, importe 1.02 rem); tarjetas con borde fino; tabla con encabezado gris claro en mayúsculas, renglones y botones de acción de 28 px; cabecera y pie de la tabla más bajos. Claro y oscuro. Servicio publicado | `785bff0` |
| CFDI emitidos y recibidos: renglones compactos y acciones con color | Pedido por el usuario con captura (tema oscuro). La fecha de la última validación SAT deja de ir debajo del chip y queda solo en su tooltip ("Última validación: fecha · origen"); se quita `TextoValidacion`. Renglones más bajos (padding .2 rem, chip de estado de 1.35 rem). Clase global nueva en `tarjetas.css` para botones de acción con degradado, reutilizable en cualquier tabla: `.botones-accion` + `.btn-accion` con `accion-blue/red/green/yellow/orange/violet/teal/secondary` (o `--a1/--a2` propios), 1.7 rem. En la tabla: XML azul, PDF rojo y validar SAT con el color del estado (verde vigente, rojo cancelado, amarillo no encontrado). Servicio publicado | `785bff0` |
| CFDI emitidos y recibidos: UUID completo | Pedido por el usuario con captura: la columna UUID muestra el UUID completo (antes abreviado "D8807970…1630" con el completo en tooltip) en monoespaciada de .74 rem; se quita `AbreviarUuid`. Servicio publicado | `785bff0` |
| Descarga SAT compacta con fichas | Pedido por el usuario: "ahora aplicamos a descargas SAT". Las clases de fichas de `tarjetas.css` (`ficha*`, `campos`/`campo`, `boton`, `datos`, `renglones`…) pasan de `.empresas-page` a `:is(.empresas-page, .pagina-fichas)` para usarlas en otras pantallas, y se agregan en `.pagina-fichas`: encabezado de una línea (`encabezado`, `eyebrow`, `empresa-chip`), pestañas de color (`pestanas`/`pestana` con `--tab`), chips (`chip-success/warning/danger/info/secondary`), `boton.exito`, `boton.chico`, `campo.c2`, tabla compacta `tabla-ficha` (encabezado gris claro fijo, `uuid`, `num`, `sub`), `tabla-scroll`, `vacio`, `pie-tabla`, y ajuste de `FechaInput` dentro de un campo (34 px, selector nativo oculto). **Descarga XML SAT** (`SatDescargas.razor`): encabezado con la empresa activa y el logo del SAT; pestañas e.firma (guinda) y CIEC (dorado); fichas **e.firma de la empresa** (Probar certificados / conexión en la cabecera, resultado en chips en vez de la línea de ✅/❌; sin los campos de solo lectura Empresa y RFC), **Nueva solicitud** (seis campos en una línea, ayuda en tooltip), **Solicitudes** (conteos por estado en chips, Verificar cada minuto y botones en la cabecera; estado en chip; acciones como botones de color `btn-accion`: verificar, descargar, ver CFDI, cancelar y eliminar) y **CFDI en el SAT** (metadatos, con conteos en chips, filtro y descarga en la cabecera). **Con CIEC** (`DescargaCiec.razor`): mismas fichas para iniciar sesión, consulta y resultados. Servicio publicado | `785bff0` |
| Descarga SAT: resultado de Probar conexión en chip | Pedido por el usuario con captura: el resultado de **Probar conexión SAT** ya no sale en el aviso general azul sino como chip en la ficha e.firma, a la derecha del renglón de chips (bajo el botón): verde "Conexión SAT correcta · token hasta las HH:mm:ss" o rojo "Sin conexión con el SAT: …" (texto completo en tooltip; `ConexionOk`/`ConexionTexto`, clase `chip-conexion`). El chip gris sin prueba dice "Certificados sin probar". Servicio publicado | `785bff0` |
| Descarga SAT: los chips de e.firma se conservan | Reportado por el usuario: después de Probar certificados y Probar conexión, al salir y regresar a la pantalla desaparecían los chips (el componente se vuelve a crear). Las últimas pruebas de cada empresa (`PruebasEfirma`: estado de certificados y resultado de la conexión) se guardan en un diccionario estático por `EmpresaId` mientras corre el servicio y se restauran al abrir la pantalla y al cambiar de empresa (antes el chip de conexión se quedaba con la empresa anterior). Servicio publicado | `785bff0` |
| Descarga SAT: ícono de Consultar SAT | Pedido por el usuario con captura: el botón **Consultar SAT** usaba el mismo ícono de avión de papel (`bi-send-fill`) que **Importación a SINUBE** en el menú; ahora usa la lupa (`bi-search`), como Buscar en el SAT de la pestaña CIEC. Servicio publicado | `9cfd752` |
| Administración de XML con aspecto de fichas (reversible) | Pedido por el usuario: "podemos aplicar a Administración de XML, pero a reserva de regresarlo como está". Todo va detrás de un interruptor: `EstiloFichas` en `AdministracionXml.razor` (en `false` regresa el aspecto anterior) pone la clase `estilo-fichas` en `.admin-xml`, y todas las reglas nuevas están en un bloque al final de `AdministracionXml.razor.css` que cuelga de esa clase (borrarlo también regresa). Cambios: encabezado de una línea (título 1.35 rem con tooltip de uso del ratón y chip de la empresa activa); tarjetas (filtros, vista previa, rejilla, detalle, relacionados, herramientas) con borde fino #d6e0ea, esquinas de .6 rem y sin sombra; mes/año elegido en azul marino; pestañas de tipo con franja superior de su color y fondo claro en la activa (antes rellenas) y contador del color del tipo; encabezado de la tabla gris claro, sin la línea gruesa de arriba, renglón elegido azul claro; cabeceras del detalle y de relacionados claras; totales por tipo sin sombra y degradado más suave; "Herramientas" como cabecera de ficha. Claro y oscuro. Servicio publicado | `9cfd752` |

### 05/12: Administración de XML, pestañas con color

| Tema | Qué se hizo | Commit |
|---|---|---|
| Administración de XML: pestañas de tipo con color tenue | Pedido por el usuario con captura (tema oscuro): "colorea las tarjetas tenue que se note más el color". Con `estilo-fichas`, cada pestaña de tipo (Todos, Facturas, Nómina, Notas de crédito, Traslados, Pagos) lleva un fondo tenue de su color (10 %; 16 % en oscuro), texto de su tono y franja superior del color al 45 %; la activa sube a 22 % (38 % en oscuro) con franja completa y borde del tono. Sigue siendo reversible con `EstiloFichas = false`. Servicio publicado | `9cfd752` |
| Visor de nóminas con fichas y mes actual | Pedido por el usuario con captura: "ahora aplica al Visor de nóminas, también modifica el calendario que inicie con el mes actual no con todo el año". **Mes inicial** (`MesInicial`): al abrir o cambiar de ejercicio, el selector Mes queda en el mes del periodo de trabajo de la empresa; si ese mes no tiene recibos, en el último anterior que sí; en un ejercicio pasado, en su último mes con recibos (Recargar conserva el mes elegido). **Aspecto**: raíz con `pagina-fichas`; encabezado de una línea (eyebrow, título con tooltip, chip de la empresa activa); barra de filtros compacta con etiquetas en mayúsculas pequeñas, conteos en chips y botones `boton` / `boton exito` (Excel); pestañas de color (Acumulado anual azul, Detalle mensual verde azulado, Trabajadores violeta); tarjetas con borde fino y sin sombra, cabeceras claras; tablas con encabezado gris claro en mayúsculas, renglones bajos y totales en azul tenue (antes blancos en el tema oscuro). Manual actualizado. Servicio publicado | `f13b574` |
| DIOT con fichas | Pedido por el usuario: "ahora aplica a DIOT". Las cuatro vistas de `Diot.razor` (Catálogo de proveedores, Calcular DIOT, Conciliar con SINUBE, Generar TXT) con `pagina-fichas` y CSS aislado nuevo `Diot.razor.css`: encabezado de una línea (eyebrow DIOT, título con tooltip propio de cada vista, chip de la empresa activa y logo de SINUBE en Catálogo y Conciliar); color por vista (`ColorVista`: catálogo verde azulado, calcular azul, conciliar cian, TXT violeta) en el eyebrow, la franja de la barra de filtros y los KPI; barra con etiquetas en mayúsculas pequeñas, controles de 34 px y botones `boton principal` / `boton` / `boton exito` (Exportar a Excel); KPI con ícono en cuadro de color y degradado tenue; tarjetas de borde fino sin sombra; tablas con encabezado gris claro en mayúsculas y renglones bajos; estado de la conciliación en chips (Cuadra verde, Diferencia rojo, Solo SINUBE/CFDI ámbar) y filtro por estado en azul marino. Claro y oscuro. Servicio publicado | `8f27fc7` |
| XML Azulejeras con fichas | Pedido por el usuario: "ahora aplica a Conciliación de XML Azulejeras". `XmlAzulejeras.razor` con `pagina-fichas` (color naranja #c2410c): encabezado de una línea (eyebrow SINUBE, título con tooltip, chip de la empresa activa y logo de SINUBE) en lugar del encabezado grande y la tarjeta "Empresa activa"; barra del periodo con franja de color, Desde → Hasta con etiquetas en mayúsculas pequeñas y controles de 34 px, y Restablecer / Analizar / **Generar XML Azulejeras** como botones compactos (el último en azul marino); avisos con alertas normales; tarjetas de análisis, importación a SINUBE, bitácora y XML modificados con borde fino y sin sombra; botones Revisar en SINUBE, Subir, Detener y Marcar como `boton`; estatus de la bitácora y resultado de los XML en chips; tablas con encabezado gris claro en mayúsculas y total en azul tenue. `XmlAzulejeras.razor.css` reescrito (se quitan reglas repetidas y sin uso). Claro y oscuro. Servicio publicado | `f963bfb` |
| XML Azulejeras: KPI de color, compactos y en 3D | Pedido por el usuario con captura: "podemos darle color a los kpis hacerlos más compactos y aplicar 3d". `Tarjeta` recibe un tono (`k-indigo/azul/cian/teal/verde/ambar/rojo/gris` en la clase de `TarjetaTotal`; el componente compartido no cambia): Leídos/Generados/Procesados índigo, Modificados y Con cambio azul, Sin cambio ámbar, Importe total verde azulado, Errores rojo (verde en 0), Subidos verde, Ya existían / Ya en SINUBE cian, Descartados y Borrados ámbar, Por subir ámbar (verde en 0). En `XmlAzulejeras.razor.css`: degradado del tono, borde izquierdo de 4 px, sombra del color con brillo arriba y se levanta al pasar el mouse; ícono en círculo del tono con relieve; menos alto (padding .3 rem, ícono 1.65 rem, valor .92 rem). Claro y oscuro. Servicio publicado | `f963bfb` |
| XML Azulejeras: KPI en una línea y chips como KPI compactos (`KpiMini`) | Pedido por el usuario con captura: "más compactos, prueba si caben en una sola línea, los chips también los puedes convertir a kpis compactos como los de Administración XML, genera una clase de esos chips para poder reutilizarla". Los siete totales del resultado van en una sola `kpis-fila` (antes dos renglones), más bajos (ícono 1.4 rem, valor .84 rem, mínimo 7 rem) y con nombres sin repetir (Importe con cambio / Importe sin cambio). **Componente nuevo `Components/Shared/KpiMini.razor`** (Titulo, Valor, Icono, Tono, Ayuda) con clases globales en `tarjetas.css`: `.kpis-mini` (grupo en línea), `.kpi-mini` (degradado del tono, borde izquierdo de 3 px, sombra y brillo), `.kpi-mini-ic` (círculo con relieve), `.kpi-mini-titulo`, `.kpi-mini-valor`, y tonos globales `k-indigo/azul/cian/teal/verde/ambar/rojo/violeta/gris` (variable `--k`, también los usan los totales de la página). Reemplaza las pastillas de Análisis del periodo (Emitidos, Series, Se modificarán, Importe a modificar), "XML generados" y el conteo de XML modificados. Claro y oscuro. Servicio publicado | `f963bfb` |
| KPI 3D reutilizables en Importación a SINUBE; KpiMini con más color | Pedido por el usuario con captura: "aplica a Importación a SINUBE los KPI compactos, y a los de arriba dales color degradado y aplica también a los kpis de revisar SINUBE". El relieve de color de los totales pasa de `XmlAzulejeras.razor.css` a la clase global **`.kpis-3d`** (`tarjetas.css`): se agrega al contenedor y toma el tono de cada `TarjetaTotal`. `TarjetaTotal` recibe el parámetro opcional **`Tono`** (si falta, sale de su `Color`: primary azul, success verde, info cian, warning ámbar, danger rojo, el resto gris) y pone la clase `k-<tono>`. **Importación a SINUBE**: `kpis-3d` en los totales del envío y en los de Revisar en SINUBE (XML del periodo índigo, Enviados antes violeta, Nómina verde azulado; los demás por su color), ancho mínimo de 7 rem para que quepan en una línea. **XML Azulejeras**: usa `Tono` y `kpis-3d`. **`KpiMini`**: degradado más intenso del tono (30 % → 8 %; 40 % → 12 % en oscuro). Servicio publicado | `c809c1b` |
| Importación a SINUBE: KPI mini y desglose con color en 3D | Pedido por el usuario con captura: "hazlos mini, se ven demasiado grandes, y la tabla de abajo aplícale color y formato 3D que se mire más profesional". Los totales de Revisar en SINUBE y del envío pasan de `TarjetaTotal` estirada a **`KpiMini`** en `.kpis-mini` (tamaño de su contenido, en una línea): XML del periodo índigo, Ya en SINUBE cian, Enviados antes violeta, Nómina verde azulado, Por subir ámbar (verde en 0), Insertados verde, Ya existían cian, IEPS ámbar, Errores / Folio ocupado rojo, el resto gris. **Desglose por tipo** (`desglose-tabla`): marco con relieve (borde, sombra y brillo), encabezado con degradado del color de cada columna (Bóveda índigo, XML gris, Ya en SINUBE cian, Por subir ámbar) y línea inferior del tono, tipo con punto azul, Ya en SINUBE y Por subir en pastillas del tono con brillo (Por subir verde en 0; "no se sube" gris), Bóveda en ámbar cuando no coincide con los XML, y renglón **Total** nuevo cuando hay más de un tipo. Claro y oscuro. Servicio publicado | `c809c1b` |
| KpiMini sin color: corrección en la clase | Reportado por el usuario con captura: los KPI mini de Importación a SINUBE (y los de XML Azulejeras) salían grises. Causa: `.kpi-mini` declaraba `--k: #64748b` y, al estar después de las clases `k-*` en `tarjetas.css` con la misma especificidad, tapaba el tono de cada KPI. El gris por omisión pasa a `.kpi-mini:not([class*="k-"])`, así cada KPI toma el color de su clase. Servicio publicado | `c2c5953` |
| XML Azulejeras: KPI de SINUBE compactos | Pedido por el usuario con captura (tema oscuro): los totales de la revisión en SINUBE (Generados, Ya en SINUBE, Borrados, Ya existe sin confirmar, Por subir) y los del envío (Subidos, Ya existían, Descartados, Procesados) seguían como tarjetas anchas; pasan a `KpiMini` en `.kpis-mini` (helper `Mini`). `KpiMini` recibe el parámetro opcional **`Detalle`** (texto chico bajo el valor, clase global `.kpi-mini-detalle`, y en el tooltip), para "21 anticipos con código genérico", "Subidos antes; se vuelven a subir" y el desglose de descartados. Los siete totales del resultado siguen en `kpis-3d`. Servicio publicado | `977ffba` |
| Importación de XML: KPI compactos | Pedido por el usuario: "ahora aplica a Importación de XML los KPI compactos". En `Importaciones.razor` los seis recuadros grandes (`metricas-grid`: Correctos, Emitidos, Recibidos, Actualizados, No identificados, Errores) pasan a `KpiMini` en `.kpis-mini`, con ícono y tono propio (verde, azul, verde azulado, cian, ámbar y rojo; Errores gris en 0), y el conteo "N procesado(s)" de Detalle de importación pasa a un `KpiMini` Procesados (índigo). Servicio publicado | `ca761a3` |
| EFOS / EDOS con aspecto de fichas | `EFOS.razor` (+ `EFOS.razor.css` nuevo): encabezado de una línea (eyebrow "Artículo 69-B CFF", ⓘ con el criterio del análisis como tooltip en lugar de la tarjeta de texto al pie, chip de empresa); tarjetas de Lista 69-B y XML de la empresa con borde fino y franja roja, situaciones y estado de sincronización como chips, botones compactos (Descargar del SAT principal, Cargar CSV, Sincronizar ahora); los 4 KPI y las 4 tarjetas por situación pasan a `KpiMini` con color (semáforo con ícono y tono según riesgo); tablas con encabezado gris claro en mayúsculas, situación como chip y botones de acción de color (Ver CFDI, XML, PDF); estado SAT del detalle como chip. Servicio publicado | `76d1f59` |
| Resumen fiscal: los cancelados ya no suman | Reportado por el usuario: "por qué no se reflejan los cancelados". `ObtenerDashboard` (`PostgreSqlRepository.cs`) sumaba todos los CFDI sin ver el estado SAT (los impuestos sí los excluían): en AAL090714841 del 1 al 5 dic 2026 una factura emitida cancelada de $1,233.00 entraba en Facturas (298 CFDI) y en la facturación neta. Ahora la consulta excluye `estado_sat` 'cancel%' y una consulta aparte (`LeerCanceladosDashboard`) cuenta los cancelados emitidos/recibidos y su importe (`DashboardDto.Cancelados*`); en `Home.razor` el KPI "CFDI del periodo" agrega "· N cancelado(s) ($importe)" cuando hay. Los recibidos en estado PENDIENTE (sin validar) siguen contando. Servicio publicado | `399d174` |
| Resumen fiscal: facturación y compras reales | Pedido por el usuario: "poner un kpi junto a facturación neta que muestre la facturación real, eso cuando haya cancelados; si no, solo mostrar una sola tarjeta; lo mismo para compras netas". `LeerCanceladosDashboard` calcula además el neto cancelado (facturas − notas de crédito) emitido y recibido (`DashboardDto.NetoCancelados*`). En `Home.razor`, si hay emitidos cancelados se muestran dos tarjetas: "Facturación neta" (gris, incluye los cancelados, con "Incluye N cancelado(s) · $") y "Facturación real" (azul, sin cancelados); igual "Compras netas" / "Compras reales" (teal) para recibidos. Sin cancelados queda una sola tarjeta como antes. Las columnas pasan a `col-xl` para que quepan 4, 5 o 6 tarjetas en la fila; "Ventas − compras" usa los valores reales. Servicio publicado | `7c7dc7b` |
| Resumen fiscal: neta y real invertidas | Corrección del usuario ("sí es al revés"): con cancelados, "Facturación neta" (azul, primera) es la cifra sin cancelados y "Facturación real" (gris, junto a ella) la que incluye los cancelados con "Incluye N cancelado(s) · $"; igual "Compras netas" (teal, sin cancelados) y "Compras reales" (gris, con cancelados). "Ventas − compras" vuelve a decir "Facturación neta menos compras netas". `Home.razor`. Servicio publicado | `7c7dc7b` |
| Resumen fiscal: solo se invierten los importes | Corrección del usuario ("solo invierte los importes"): se dejan títulos, orden y colores de la versión anterior y se intercambian las cifras: "Facturación neta" (azul, primera) muestra el importe con cancelados y "Incluye N cancelado(s) · $"; "Facturación real" (gris) el importe sin cancelados. Igual "Compras netas" (teal, con cancelados) y "Compras reales" (gris, sin cancelados). "Ventas − compras" sigue sin cancelados y, cuando hay, dice "Facturación real menos compras reales". `Home.razor`. Servicio publicado | `7c7dc7b` |
| Resumen fiscal: detalle de la neta con notas de crédito | El usuario confirmó la versión de importes invertidos y pidió que la neta también reste las notas de crédito. El importe ya las restaba (AAL090714841, 1-5 dic: $2,441,070.59 de facturas con la cancelada − $298,157.00 de notas = $2,142,913.59); se aclara el detalle: "Facturas menos notas de crédito · incluye N cancelado(s) ($)" en Facturación neta y "Facturas recibidas menos notas de crédito · incluye …" en Compras netas. `Home.razor`. Servicio publicado | `7c7dc7b` |
| Resumen fiscal: importes de neta/real definitivos | Corrección del usuario ("otra vez los importes al revés" y luego los textos exactos): con cancelados, "Facturación neta" (azul) muestra el importe sin cancelados con el detalle "Incluye N cancelado(s) ($)", y "Facturación real" (gris) el importe con cancelados con el detalle "Facturas menos notas de crédito, sin cancelados" (textos dictados por el usuario); igual Compras netas / Compras reales. "Ventas − compras" = neta menos compras netas, sin cancelados. Además se corrige un defecto de las ediciones anteriores: se había perdido el `else` del bloque de compras, por lo que con recibidos cancelados "Compras netas" habría salido dos veces. `Home.razor`. Servicio publicado | `7c7dc7b` |

## Dónde está cada cosa

| Qué | Dónde |
|---|---|
| Código | GitHub `WebsurferMX/CFDIManagerBoveda`, rama `main`; en el servidor, `Desktop\CFDIManagerBoveda` (`CFDIManager.Web` + `CFDIParser` + `CFDIManager.Escritorio`) |
| App de escritorio | `CFDIManager.Escritorio`; configuración por usuario en `%LocalAppData%\CFDIManagerEscritorio\configuracion.json`; copias locales de XML en `Documentos\CFDI Manager\XML` |
| App publicada | Servicio de Windows `CFDIManager` en `C:\CFDIManager`, puerto 5000. La contraseña de PostgreSQL y la clave maestra están en `C:\CFDIManager\appsettings.Production.json` (no se sobrescribe al actualizar) |
| Acceso remoto | Tailscale (cuenta WebsurferMX): `http://100.104.146.61:5000`; el cliente debe estar en la misma red de Tailscale |
| App original | `Desktop\CFDIManager`, con git y `CLAUDE.md` (hasta el 28/10) |
| Versiones | Etiquetas de git `v0.1.0` y `v0.2.0` (GitHub); app de escritorio en GitHub Releases `escritorio-v0.1.0` a `escritorio-v0.1.15` (qué trae cada una en la [Guía de escritorio](Guia_Escritorio.md#versiones-publicadas)) |
| Manuales | `CFDIManager.Web\Ayuda`: `Manual.md` (usuario, capturas en `wwwroot\ayuda\img`, se regeneran con `herramientas\Capturas-Manual`), `Novedades.md` (registro de cambios para usuarios), `ManualTecnico.md` |
| Datos (Storage) | `C:\CFDIManagerDatos\Storage`, fuera de la carpeta del programa; se define por equipo en Herramientas (`carpeta_storage:<EQUIPO>`) |
| XML | `Storage\XML\<RFC>\Emitidos\|Recibidos\AAAA\MM` |
| Logos del PDF | `Storage\Logos\<RFC>.png\|.jpg` (Catálogo de logos de Administración de XML) |
| Ajustes en `configuracion_app` | `correo_pie` (pie de los correos), `correo_cfdi:<empresa>:<RFC>` (correos adicionales de Enviar CFDI por RFC), `correo_cfdi_cc:<empresa>` (CC de Enviar CFDI), `isr_enterado:<empresa>:<año>` (visor de nóminas) |
| Llaves de cifrado (CIEC, SMTP, SINUBE) | Tabla `proteccion_llaves`, cifradas con `CFDI_CLAVE_MAESTRA` (debe ser la misma en todos los equipos). Sin ella se usa `Storage\Llaves` con DPAPI y en otro equipo hay que volver a capturar las contraseñas. En la app de escritorio, el respaldo con contraseña las lleva en `llaves.cifradas` para restaurarlas en otra PC |
| e.firma | `Storage\Certificados\{RFC}\{RFC}.cer/.key` |
| Respaldo y restauración | `Services\Respaldo\RespaldoService.cs` (ZIP con `respaldo.json`, `cfdi_manager.backup`, `llaves.cifradas` y Storage), `LlavesRespaldo.cs`, `RestauracionService.cs` (solo escritorio); pantalla Herramientas → Respaldo; historial en la tabla `respaldos` |
| DIOT | `Services\Diot\DiotService.cs`, `Pages\Diot.razor`; catálogo de proveedores de SINUBE copiado en la tabla `diot_proveedores`. Prototipo original: DiotGenerator (`CatalogoSinube.cs` + `Program.cs`) |
| Sesiones de Claude Code | `websu`: `C:\Users\websu\.claude\projects\`; ERNESTO-CGA: `C:\Users\Ernesto Hernández\.claude\projects\` (copia en `Desktop\projects.rar`); servidor: `C:\Users\CFDI Manager\.claude\projects\` |

## Pendientes conocidos

- Captcha de la CIEC y de declaraciones: hoy se escribe a mano.
- Constancia y opinión con captcha (03/12): probar con una empresa real; si no baja el PDF, revisar
  `Storage\Diagnostico\SatDocumentos` (`constancia-3-aplicacion.html`, `opinion-3-aplicacion.html`) y ajustar
  `PortalSatDocumentos`.
- Cierre de mes: cuando el SAT solo no ha terminado la solicitud, mostrar "Pendiente del SAT" y no "Error" (hoy manda
  correo de error); avisar antes de pedir por e.firma XML de más de 6 años (el SAT los rechaza).
- Enviar CFDI: el formato SINUBE no muestra el detalle del complemento de pagos (la nómina ya sale con su recibo); revisar cómo llegan los
  correos en Outlook de escritorio.
- SINUBE: la consulta de `DbEmpresa` regresa una contraseña en texto plano (campo `pwd`); no se usa ni se guarda.
- DIOT: decidir los botones de SINUBE en Calcular DIOT (Aplicar, Guardar datos, Exportar a Excel, Cambiar de proveedor,
  Cheque no cobrado) y la "Devolución pendiente" con el contador; confirmar con una PPD pagada en parcialidades que el
  `monto` de `DbPolizaDetComprobantes` es lo pagado.
- App de escritorio 0.1.15: hacer la prueba 15 de la Guía de escritorio (respaldo con contraseña en una PC y
  Restaurar en otra), que incluye el reinicio de la web por el puente; solo se probó con programas de prueba.
- Migrar a Bootstrap 6 cuando salga estable.
- App de escritorio (opcional, terminada el 26/11): firma de código para quitar el aviso de SmartScreen (Azure Trusted
  Signing, ≈ 10 USD al mes) cuando haya más clientes; probar en Windows 10 si algún cliente lo usa; probar el cambio
  a Tailscale cuando un equipo entre desde fuera de la oficina.
- De `CLAUDE.md` de CFDIManager: limpiar servicios sin uso (`CfdiPdfService`, `ImportacionXmlService`) y revisar el
  estado de pago PPD. (La licencia de QuestPDF se revisó el 26/11: Community mientras no se facture 1 millón USD al año.)
