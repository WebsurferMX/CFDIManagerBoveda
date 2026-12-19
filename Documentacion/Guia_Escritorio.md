# Guía: CFDI Manager Escritorio

App de Windows (`CFDIManager.Escritorio`, WPF + WebView2) que se usa de dos formas:

| Modo | Para quién | Datos |
|---|---|---|
| **Conectar a un servidor** | Equipos de la oficina | Los del servidor (`http://<IP>:5000` o Tailscale). En la PC solo quedan las copias de XML de "Localizar en carpeta" (en la "Carpeta para localizar XML" de la configuración; por omisión `Documentos\CFDI Manager\XML`) |
| **Instalación propia en esta PC** | Clientes | Propios de la PC en la carpeta de datos (por omisión `C:\CFDIManagerDatos`): `Storage`, `PostgreSQL` y `Logs` |

Plan y decisiones: https://claude.ai/artifact/5Bqjxfgbw5pP3DztupzRjU

## Publicar una versión

1. Sube `VersionPrefix` en `Directory.Build.props` (raíz del repositorio; p. ej. `0.2.0`) y haz commit. Es la versión
   única de CFDI Manager: la usan la web (servicio) y la app de escritorio, y se ve en **Acerca de**. Las apps
   instaladas solo se actualizan a un número mayor.

   **Etiqueta de estabilidad** (`VersionSuffix`):

   | `VersionSuffix` | Etiqueta | Uso | Versión | En pantalla |
   |---|---|---|---|---|
   | (vacío) | **Estable** | Versión para todos | `0.2.0` | 0.2.0 |
   | `rc.1` | **Candidata** | Lista para salir, en prueba final | `0.2.0-rc.1` | 0.2.0rc1 |
   | `beta.1` | **Beta** | Completa, en prueba con usuarios | `0.2.0-beta.1` | 0.2.0b1 |
   | `alpha.1` | **Alfa** | En desarrollo, puede faltar o fallar algo | `0.2.0-alpha.1` | 0.2.0a1 |

   Con etiqueta, `-Subir` la publica como **pre-release** en GitHub y las apps instaladas no la toman: solo se
   actualizan a versiones estables. Para probar una pre-release se instala con su `Setup.exe`. Orden:
   `0.2.0-alpha.1` < `0.2.0-beta.1` < `0.2.0-rc.1` < `0.2.0`. La versión completa es la que entienden .NET y Velopack
   (GitHub, actualizaciones); `0.1.18a` o `beta.N` (con la N) no compilan o el script los rechaza. **Acerca de**, la
   bandeja y la ventana de configuración muestran la forma corta (con la completa al pasar el mouse en Acerca de).
   Después de una estable, la siguiente con etiqueta sube el número: tras `0.1.18` va `0.1.19-alpha.1`.
2. Desde la carpeta raíz del proyecto:

   ```powershell
   pwsh -File .\herramientas\Publicar-Escritorio.ps1 -Subir
   ```

   Usa el acceso de `git push` de este equipo (o `GITHUB_TOKEN` si está definida). Antes de compilar revisa en GitHub
   que esa versión no esté publicada; si ya existe, se detiene y pide subir `VersionPrefix` (o la etiqueta). Sin `-Subir` solo arma el
   instalador en `publish\Releases` para probarlo (la carpeta se vacía en cada corrida).
3. Queda en GitHub Releases del repositorio público de descargas
   [`WebsurferMX/CFDIManager-Descargas`](https://github.com/WebsurferMX/CFDIManager-Descargas/releases) con la etiqueta
   `escritorio-v<versión>`; la misma etiqueta se crea en el repositorio del código para las notas de la siguiente
   versión. Hasta la 0.1.19 las versiones se publicaban en el repositorio del código (`CFDIManagerBoveda`) y ahí las
   buscaban las apps; la **0.1.20** es la versión puente: se publicó en los dos (`-Subir -Puente`) y ya busca en el de
   descargas. Con todas las PC en 0.1.20 o más, el repositorio del código puede hacerse privado. Las apps instaladas la encuentran sola (un minuto
   después de abrirlas, cada 6 horas o con "Buscar actualizaciones" de la bandeja), la bajan y se instala al salir o
   desde el ícono de la bandeja ("Instalar la versión…"). Cerrar la ventana no cierra la app (queda en la bandeja): para
   que revise al abrir hay que usar Salir. Cada revisión queda en
   `%LocalAppData%\CFDIManagerEscritorio\actualizaciones.log`.

Qué hace el script:

| Paso | Detalle |
|---|---|
| App y web | `dotnet publish` para Windows x64 sin .NET dentro; la web va en la carpeta `web` |
| PostgreSQL | Copia de un PostgreSQL instalado en el equipo (el más nuevo en `Program Files\PostgreSQL`) a `pgsql`, solo lo que usa la app: `postgres`, `initdb`, `pg_ctl`, `pg_dump`, `pg_restore`, `psql` y de diagnóstico; las DLL; `share` con traducciones solo en español |
| Instalador | `vpk pack` (Velopack, herramienta local en `dotnet-tools.json`): `CFDIManager.Escritorio-win-Setup.exe` (≈ 68 MB) y el paquete de actualización |
| Prerrequisitos | No van en el instalador: si faltan, el Setup baja e instala .NET 10 (Desktop y ASP.NET Core), WebView2 y Visual C++ 2015-2022 (lo necesita PostgreSQL) |

## Versiones publicadas

| Versión | Qué trae |
|---|---|
| 0.1.0 | Primera versión: modo Servidor y modo Local, instalador y actualizaciones |
| 0.1.1 | Prueba de actualización (delta de 0.5 MB) |
| 0.1.2 | "Buscar actualizaciones" en la bandeja y registro de cada revisión en `actualizaciones.log` |
| 0.1.3 | Editor "NickSoft Inc" (Panel de Control y propiedades del programa); "Carpeta para localizar XML" en la configuración |
| 0.1.4 | Zoom automático según el ancho de la pantalla (laptops) y zoom del usuario recordado; versión y modo en **Acerca de** del menú del usuario |
| 0.1.5 | Ícono nuevo (logo de la carpeta con sello) en el ejecutable, la ventana, la bandeja y el instalador; se genera con `herramientas\Logo\Generar-Logos.ps1` |
| 0.1.6 | Web con los colores del logo: menú azul marino con encabezado blanco, íconos de color y tema oscuro más tenue |
| 0.1.7 | Manuales y capturas con la imagen nueva (todo en commit); aviso claro cuando el SAT Móvil no está disponible (verificar CIEC, opinión y constancia) |
| 0.1.8 | Empresas: la columna CIEC se actualiza al volver a la lista y, con el SAT Móvil caído, el aviso sugiere validar con captcha en Accesos SAT |
| 0.1.9 | Administración de XML: herramienta **Resumen General** (Excel con una hoja por empresa elegida, emitidos y recibidos). Importación a SINUBE: la nómina recibida cuenta como "Nómina (no se sube)" |
| 0.1.10 | PDF de nómina y alta de empresas por perfil |
| 0.1.11 | Periodo de trabajo por empresa (Empresas → General) y masivo en Herramientas; Descargas SAT recorta la fecha final futura; **Reporte anual** en Administración de XML |
| 0.1.12 | Empresas: pestaña Periodo de trabajo, pestañas de color, opinión clicable y **Consultar / Descargar CSF** en Acciones |
| 0.1.13 | Menú reordenado y opción **DIOT**: catálogo de proveedores de SINUBE, Calcular DIOT, TXT y Conciliar con SINUBE (causa de cada CFDI de las pólizas, PPD sin complemento por póliza, cancelados sin XML) |
| 0.1.14 | La base se crea aunque el usuario de Windows lleve acento (p. ej. Hernández); la carpeta de datos no acepta acentos ni ñ |
| 0.1.15 | **Respaldo** con contraseña (lleva las llaves de cifrado) y **Restaurar** en Herramientas → Respaldo, para pasar la información a otra PC; el respaldo diario corre en la app |
| 0.1.17 | Publicación sin advertencias de compilación; incluye lo de la web del 04 al 07/12 (ver Registro de cambios) |
| 0.1.18 | Empresas → General: e.firma como la ventana Certificado de Windows y **Descargar e.firma** (ZIP con `.cer` y `.key`); el certificado ya no se pierde al guardar. Visor de nóminas: **nómina recibida** con su Excel. SINUBE: la nómina se sube en proveedores. Empresa activa: la lista abre en la empresa seleccionada, marcada en amarillo |
| 0.1.19 | **Herramientas → Migración**: paquete con las empresas, CFDI, XML, e.firma, contraseñas guardadas y usuarios de la instalación propia para importarlo en el servidor sin reemplazar nada (combina por RFC). Incluye lo de la web del 08/12 (opinión IMSS, listas compactas, PDF con reintento en Lato) |

## Instalar

- Ejecutar `CFDIManager.Escritorio-win-Setup.exe`. No pide administrador: se instala para el usuario en
  `%LocalAppData%\CFDIManager.Escritorio` con acceso directo en el escritorio y el menú Inicio.
- Sin firma de código, Windows SmartScreen avisa la primera vez ("Más información" → "Ejecutar de todas formas").
- El primer arranque pide el modo:
  - **Servidor**: direcciones en orden (la de la red y la de Tailscale); usa la primera que responde.
  - **Instalación propia**: carpeta de datos y usuario administrador. La base se crea sola (≈ 15 s) y el cliente
    empieza de cero dando de alta sus empresas, o restaura el respaldo de otra PC (Herramientas → Respaldo →
    Restaurar, desde 0.1.15). En un equipo con el servicio `CFDIManager` no deja usar la carpeta del servicio. La
    carpeta de datos no puede llevar acentos ni ñ (PostgreSQL no la acepta); si el usuario de Windows tiene acento,
    `initdb` usa una copia de `pgsql\share` en `{datos}\pgsql-share` (`-L`) que se borra al terminar (desde 0.1.14).
- Las opciones del menú de cada usuario se controlan con la Asignación de tareas (Configuración → Usuarios).
- En Panel de Control → Programas aparece como **CFDI Manager**, editor **NickSoft Inc**. La versión instalada se ve
  en el menú del usuario → **Acerca de** y al pasar el mouse sobre el ícono de la bandeja.
- Menú del ícono de la bandeja: Abrir CFDI Manager, Recargar, Configuración…, Buscar actualizaciones, Salir (y
  "Instalar la versión… y reiniciar" cuando hay una descargada).

## Cómo funciona la instalación propia

| Qué | Dónde / cómo |
|---|---|
| PostgreSQL | `pgsql` del programa, datos en `{datos}\PostgreSQL`, solo en 127.0.0.1, puerto 5433 (o el siguiente libre). Usuario `postgres` con contraseña aleatoria cifrada con DPAPI del equipo en `{datos}\escritorio.json` |
| Web | `web\CFDIManager.Web.exe --Modo=Escritorio` en `http://127.0.0.1:5180`: sin HTTPS, llaves en `{datos}\Storage\Llaves` con DPAPI del equipo, sin `CFDI_CLAVE_MAESTRA` |
| Base nueva | La web crea la base y aplica `Services\Esquema\esquema_inicial.sql`. Si cambian las tablas básicas (`cfdi`, `empresas`...), regenerarlo con `pg_dump --schema-only --no-owner --no-privileges` |
| Cerrar la ventana | Sigue en la bandeja: la descarga automática del SAT continúa |
| Salir | Pide confirmación y detiene la web y PostgreSQL |
| Iniciar con Windows | Arranca en la bandeja con el servidor local corriendo |
| Logs | `{datos}\Logs\web.log`, `postgresql.log` (e `initdb.log` si falló la creación) |
| Desinstalar | Detiene PostgreSQL y borra el programa; **la carpeta de datos se conserva** |
| Respaldo | El de Herramientas usa el `pg_dump` del paquete; el diario corre mientras la app está abierta o en la bandeja |
| Restaurar | Herramientas → Respaldo → Restaurar (Administrador): `pg_restore` del paquete a `cfdi_manager_restaurando`, rutas `ruta…`/`xml_path` cambiadas a la carpeta de datos de esta PC, Storage actual apartado en `Storage_antes_de_restaurar_…`, cambio de base y llaves de `llaves.cifradas` protegidas con DPAPI de la PC. Al final la web pide `reiniciar` al puente y la app la vuelve a arrancar |
| Pasar al servidor | Herramientas → Migración (Administrador): **Generar paquete** en la PC (empresas elegidas, CFDI, XML, e.firma, contraseñas guardadas y usuarios en `CFDIManager_Migracion_….zip` con contraseña) e **Importar** en el servidor: agrega sin reemplazar, combina por RFC y el Administrador del cliente entra como Supervisor. Después la app se cambia a modo Servidor. Detalle en el Manual técnico, "Migración de una instalación propia al servidor" |

## Configuración por usuario

`%LocalAppData%\CFDIManagerEscritorio\configuracion.json`: modo, servidores, carpeta de datos, última carpeta de
"Guardar como", bandeja, inicio con Windows, tamaño de la ventana y zoom. El zoom es automático según el ancho de la
pantalla (85 % en una laptop de 1366); si el usuario lo cambia con Ctrl + rueda o Ctrl +/-, se recuerda el suyo. Borrarlo hace que el siguiente
arranque vuelva a preguntar el modo (los datos no se tocan).

## Pruebas en una PC limpia (F4)

Ya probado en el servidor (26/11): instalación silenciosa, modo Local desde cero, inicio de sesión, desinstalación con
PostgreSQL corriendo (datos conservados) y actualización 0.1.0 → 0.1.1 (delta de 0.5 MB, PostgreSQL detenido antes,
la 0.1.1 arranca sobre los mismos datos). El 26/11 pasaron las 14 en una laptop con Windows 11 Home Single Language (instalada desde GitHub, actualizada 0.1.0 → 0.1.1 → 0.1.2; modo Servidor por la red, sin probar Tailscale). Falta, si se ofrece, un equipo con Windows 10:

| # | Prueba | Qué revisar |
|---|---|---|
| 1 | Ejecutar el Setup | Aviso de SmartScreen; instala .NET 10, WebView2 y Visual C++ si faltan; acceso directo en escritorio |
| 2 | Asistente, instalación propia | Rechaza contraseña débil o que no coincide; crea la base y abre el login (≈ 15 s) |
| 3 | Alta de empresa | e.firma y CIEC se validan y guardan; reabrir la app y que sigan ahí |
| 4 | Descarga SAT | Descargar ahora un mes; XML en `{datos}\Storage\XML\<RFC>\...` |
| 5 | Administración de XML | Vista previa, PDF (abre ventana), Excel General, ZIP de XML: "Guardar como" y aviso en la bandeja |
| 6 | Localizar en carpeta | Abre el Explorador en la PC con el XML seleccionado |
| 7 | Imagen del resumen | Copiar para correo (pegar en Outlook) y para WhatsApp |
| 8 | Correo | Configuración → Correo y Enviar por correo |
| 9 | Respaldo | Herramientas → respaldo a una carpeta; se genera el ZIP con la base |
| 10 | Bandeja e inicio con Windows | Cerrar la ventana (sigue la descarga), "Iniciar con Windows", reiniciar la PC: arranca en la bandeja |
| 11 | Salir | Pide confirmación; no quedan procesos `postgres` ni `CFDIManager.Web` |
| 12 | Modo Servidor | En una PC de la oficina: servidor de la red y de Tailscale; Localizar en carpeta baja el XML a `Documentos\CFDI Manager\XML` |
| 13 | Actualización | Publicar una versión mayor con `-Subir`; Salir y abrir la app (o "Buscar actualizaciones" en la bandeja, desde 0.1.2): la baja sola y la instala al salir |
| 14 | Desinstalar | Desde Configuración de Windows → Aplicaciones; la carpeta de datos se conserva |
| 15 | Restaurar en otra PC | Respaldo con contraseña en la PC A; en la PC B recién instalada, Herramientas → Respaldo → Restaurar: entra con un usuario de A, abre un XML y una empresa con CIEC/SINUBE sin volver a capturarlas |

Una PC limpia puede ser Windows Sandbox (Windows 10/11 Pro: "Características de Windows" → "Espacio aislado de
Windows", requiere administrador y reiniciar; no activarlo en el servidor).

## Desarrollo

- `pwsh -File .\herramientas\Publicar-Escritorio.ps1` arma `publish\Escritorio` (app + `web` + `pgsql`) y el
  instalador en `publish\Releases`, sin subir nada.
- Para correr la app desde `bin` en modo Local: variables `CFDI_ESCRITORIO_WEB` (carpeta con `CFDIManager.Web.exe`
  publicado) y `CFDI_ESCRITORIO_PGSQL` (carpeta de PostgreSQL). `CFDI_ESCRITORIO_ADMIN_PASSWORD` crea el
  administrador `admin` sin el asistente (solo pruebas). `CFDI_ESCRITORIO_ACTUALIZACIONES` (carpeta, p. ej.
  `publish\Releases`) busca actualizaciones ahí en vez de GitHub, a los 5 segundos de abrir.
- No usar como carpeta de datos `C:\CFDIManagerDatos` en el servidor: es la del servicio.
