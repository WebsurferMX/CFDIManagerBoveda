# Manual de usuario

CFDI Manager guarda y organiza los comprobantes fiscales (CFDI) de tus empresas: los descarga del SAT, los
clasifica y te da reportes, PDF y Excel. Este manual tiene dos partes: la **configuración inicial**, en el orden en
que se hace la primera vez, y el **uso diario**, a partir de [La pantalla principal](#la-pantalla-principal).

> Las imágenes son de una empresa de demostración con datos ficticios.

## Antes de empezar

### Dos formas de usar CFDI Manager

| Forma | Para quién | Dónde quedan los datos |
|---|---|---|
| **Instalación propia** | Un despacho o empresa que trabaja solo con sus RFC | En tu PC (base de datos, XML y e.firmas) |
| **Conectado a un servidor** | Equipos de una oficina que ya tiene CFDI Manager en un servidor | En el servidor; tu PC solo los consulta |

### Qué necesitas

- Una PC con Windows 10 u 11 e internet.
- De cada empresa: su **RFC**, su **e.firma** (archivos `.cer` y `.key` con su contraseña) y, si quieres consultar
  el portal del SAT, su **contraseña del SAT (CIEC)**.
- Opcional: la **Constancia de Situación Fiscal** en PDF de cada empresa.

## Instalar CFDI Manager

1. Descarga el instalador `CFDIManager.Escritorio-win-Setup.exe` con el enlace que te compartimos.
2. Ábrelo. Windows puede mostrar "Windows protegió su PC": da clic en **Más información** → **Ejecutar de todas
   formas**.
3. Si a tu PC le faltan componentes de Microsoft (.NET, WebView2 o Visual C++), el instalador los descarga e instala
   solo. Puede tardar unos minutos la primera vez.
4. Al terminar, CFDI Manager se abre y queda un acceso directo en el escritorio.

No se necesita ser administrador de Windows.

## Primer arranque

La primera vez aparece la ventana **Configuración de CFDI Manager**. En **Modo** elige una de las dos opciones.

### Instalación propia en esta PC

1. **Carpeta de datos**: dónde se guardará todo; sin acentos ni ñ en la ruta. Puedes dejar la que propone (`C:\CFDIManagerDatos`) o elegir otra
   con el botón **…**. Abajo dice si es una **Instalación nueva** o una **Instalación existente** (por ejemplo,
   después de reinstalar).
2. **Usuario administrador**: el usuario con el que vas a entrar (por omisión `admin`).
3. **Contraseña** y **Confirmar**: al menos 8 caracteres, con una mayúscula, una minúscula y un número.
4. Da clic en **Guardar**.

CFDI Manager prepara la base de datos ("Creando la base de datos…", "Iniciando PostgreSQL…"). Tarda alrededor de
15 segundos la primera vez; después abre la pantalla para iniciar sesión.

> Guarda la contraseña del administrador en un lugar seguro. Con ella se crean los demás usuarios.

¿Vienes de otra PC? Después de instalar, restaura su respaldo en **Herramientas** → **Respaldo** (ver
[Restaurar un respaldo](#restaurar-un-respaldo-por-ejemplo-en-una-pc-nueva)).

### Conectar a un servidor

1. **Servidores (uno por renglón, en orden)**: la dirección que te dio el administrador, por ejemplo
   `192.168.1.20:5000`. Si hay una segunda dirección (por ejemplo, para conectarte fuera de la oficina), escríbela
   en el siguiente renglón: CFDI Manager usa la primera que responda.
2. Da clic en **Probar**. Junto a cada dirección debe decir **responde**.
3. **Carpeta para localizar XML**: cuando uses **Localizar en carpeta**, el XML se copia aquí para abrirlo en el
   Explorador de tu PC. La información sigue en el servidor.
4. Da clic en **Guardar**.

Si no se puede conectar, aparece "No se pudo conectar al servidor" con los botones **Reintentar** y
**Configuración…**. Revisa que estés en la red de la oficina y que la dirección sea correcta.

### Opciones de la ventana

- **Al cerrar la ventana, seguir en la bandeja**: al cerrar con la X, CFDI Manager sigue trabajando junto al reloj de
  Windows (por ejemplo, con la descarga del SAT). Recomendado.
- **Iniciar con Windows**: CFDI Manager arranca solo al encender la PC.

Puedes volver a esta ventana cuando quieras: clic derecho en el ícono de CFDI Manager junto al reloj →
**Configuración…**.

## Iniciar sesión

Escribe tu **Usuario** y **Contraseña** y da clic en **Entrar**.

- Si te equivocas 5 veces, la cuenta se bloquea 15 minutos.
- Si no usas CFDI Manager por un rato (30 minutos), la sesión se cierra sola y hay que volver a entrar.
- Si el administrador te dio una **contraseña temporal**, al entrar se te pedirá elegir una propia.

### Tu menú de usuario

Arriba a la derecha aparece tu nombre. Al darle clic:

| Opción | Para qué |
|---|---|
| **Ayuda** | Este manual |
| **Contraseña** | Cambiar tu contraseña: escribe la actual, la nueva y su confirmación |
| **Idioma: Español** | Por ahora CFDI Manager solo está en español |
| **Registro de cambios** | Lo nuevo en cada versión |
| **Manual técnico** | Solo el Administrador: cómo está hecho el sistema, cómo se publica y la bitácora de cambios |
| **Acerca de** | La versión de CFDI Manager que estás usando, con su etiqueta: **Estable**, **Candidata**, **Beta** o **Alfa** |
| **Cerrar sesión** | Salir de tu usuario (CFDI Manager sigue abierto) |

## Dar de alta una empresa

Solo el **Administrador** puede dar de alta empresas. Entra a **Empresas** en el menú de la izquierda y da clic en
**Nueva empresa**.

### General

- **RFC**: 12 o 13 caracteres, sin espacios ni guiones.
- **Razón social**: completa, como aparece en la constancia.
- **Nombre corto**: el nombre que verás en el selector de empresa. Si lo dejas vacío, se usa la razón social.
- **Estado**: **Activa**.
- **Periodo de trabajo**: el mes con el que abren las pantallas para esta empresa (ver
  [Periodo de trabajo](#periodo-de-trabajo)).

Da clic en **Registrar empresa**. Al guardar se crean las carpetas de la empresa para sus XML.

Con la empresa guardada, **General** muestra abajo cuatro fichas: **Certificados digitales**, **Constancia de
situación fiscal**, **Opinión de cumplimiento SAT** y **Opinión de cumplimiento IMSS**.

- **Certificados digitales**: si la empresa tiene e.firma, dice cuándo vence y cuántos días le quedan, si tiene CIEC,
  y muestra el certificado como la ventana **Certificado** de Windows, con sus pestañas **General**, **Detalles** y
  **Ruta de certificación**. **Instalar certificado...** descarga el `.cer`; al abrirlo, Windows ofrece instalarlo.
- **Descargar e.firma** (arriba de la ficha) baja en un ZIP los dos archivos de la e.firma, el `.cer` y el `.key`,
  con el RFC como nombre. La contraseña no va en el ZIP. **Correo** envía ese mismo ZIP; ahí los destinatarios se
  escriben cada vez.

En la lista de **Empresas**, al abrir una empresa para modificarla, esa empresa pasa a ser la **Empresa activa** del
encabezado.

### Datos fiscales

Con **Cargar CIF (PDF)** sube la Constancia de Situación Fiscal. CFDI Manager lee de ahí los regímenes, actividades,
obligaciones y el domicilio fiscal. La empresa debe estar guardada antes.

### Accesos SAT

Aquí se capturan los datos para hablar con el SAT. Después de capturarlos da clic en **Guardar cambios**.

**e.firma** (necesaria para descargar del SAT):

1. **Archivo CER**: el archivo `.cer` de la e.firma. Al cargarlo se muestra su RFC y su vencimiento.
2. **Archivo KEY**: el archivo `.key`.
3. **Contraseña de Llave**: la contraseña de la e.firma.

Al guardar se revisa que la e.firma sea del mismo RFC de la empresa, que no esté vencida y que no sea un sello
digital (CSD) en lugar de la e.firma.

**Contraseña SAT (CIEC)** (opcional; sirve para consultar el portal del SAT y bajar la constancia y opiniones):

1. **Agregar contraseña** y escríbela. El usuario es el RFC de la empresa.
2. **Validar contraseña**: aparece una imagen del SAT; escribe su texto en **Texto del captcha** y da clic en
   **Iniciar sesión**. Si todo está bien, la última prueba queda como **Correcta**. El texto del captcha se pasa solo
   a mayúsculas.

**Certificado de Sello Digital (CSD)** (opcional; es el sello con el que factura la empresa), debajo de la CIEC:

1. **Cargar CSD** (o **Reemplazar**): elige el `.cer`, el `.key` y escribe la contraseña de la llave.
2. Da clic en **Guardar cambios**. Se revisa que sea del RFC de la empresa, que no sea la e.firma, que no esté vencido
   y que la llave y la contraseña correspondan al certificado.

La tarjeta muestra el **Vencimiento** del sello y los días que le quedan (amarillo a 60 días o menos, rojo si ya
venció). **Descargar** baja un ZIP con el `.cer` y el `.key` guardados; **Quitar** lo borra al guardar.

Con la e.firma o la CIEC guardada, en **General** bajas del SAT la constancia y la opinión de cumplimiento con el botón
**SAT** de cada ficha, sin captcha: entra con la e.firma de Accesos SAT (sin e.firma, con la CIEC por el SAT Móvil). Si
no se puede y tienes la CIEC guardada, usa **Captcha** (se abre solo cuando falla): escribe el texto de la imagen y da clic en **Descargar**.

Con la e.firma en Accesos SAT, la ficha **Opinión de cumplimiento IMSS** tiene el botón **IMSS**: entra al Buzón IMSS
con la e.firma y baja una opinión nueva (de 20 segundos a un par de minutos, según qué tan lento esté el IMSS). Cada descarga queda registrada en el historial de
consultas del Buzón IMSS. Se necesita Google Chrome o Microsoft Edge instalado en el equipo donde corre CFDI Manager.

**Varias empresas a la vez**: en la pestaña **Descarga SAT** de Empresas marca las empresas (la casilla del
encabezado marca las que se ven con la búsqueda; un clic en **RFC** o **Empresa** ordena la lista), elige **Opinión de cumplimiento**, **Constancia de situación
fiscal** y **Opinión IMSS** (las que quieras), y da clic en **Descargar en N empresas**. Se bajan una por una con la
e.firma (o la CIEC por SAT Móvil); la columna **Resultado** dice qué bajó o por qué falló, y **Detener** corta al
terminar la empresa en curso. Las empresas sin e.firma ni CIEC no se pueden marcar. Las que fallen se bajan con
**Captcha** (o el botón del IMSS) en su pestaña General.

**Opinión IMSS** viene desmarcada: tarda de 20 segundos a un par de minutos por empresa, cada descarga queda en el
historial de consultas del Buzón IMSS y solo se puede con e.firma (a las empresas con solo CIEC les sale "IMSS: sin
e.firma" y se les baja lo demás). Se pide al final de cada empresa, después de lo del SAT.

Los botones **PDF** y **Excel**, a la derecha de la búsqueda, bajan la lista tal como se ve (con la búsqueda
aplicada): RFC, empresa, acceso, opinión SAT, constancia, estatus en el padrón, opinión IMSS con sus fechas y el
resultado de la última descarga. En la columna **Constancia**, como en las opiniones, va primero el estatus en el
padrón que trae la constancia (ACTIVO en verde) y luego su fecha.
La descarga sigue aunque cambies de pestaña dentro de Empresas.

**Correo** (en cada ficha con documento) envía solo el documento de esa ficha. Los destinatarios se recuerdan por
empresa para el siguiente envío.

**Descarga automática**:

- Marca **Descargar automáticamente del SAT** y elige qué bajar: **Emitidos**, **Recibidos** y **Metadatos (estado
  SAT)**.
- **Descargar desde**: la fecha desde la que quieres tus CFDI. La primera vez se piden mes por mes desde esa fecha;
  después, solo lo nuevo.

### Declaraciones

Guarda los acuses de las declaraciones de la empresa. Dentro hay dos pestañas, **Mensuales y anual** y **DIOT**, con
cuántos acuses tiene cada una en su ejercicio; da clic en una para verla. Cada sección tiene su **Ejercicio**;
los cuadros de los meses se ponen en verde cuando el mes ya tiene acuse y en amarillo cuando falta.

**Cargar acuse (PDF)** o **Cargar acuse DIOT (PDF)** sube un acuse que ya tengas. Si el PDF trae el ejercicio y el
periodo, se toman de ahí; si no, los que elegiste. Un acuse de DIOT cargado en Mensuales y anual se guarda como DIOT y
se cambia a la tarjeta de DIOT.

**Descargar del SAT** (aparece si la empresa tiene la CIEC en [Accesos SAT](#accesos-sat)) baja los acuses del portal
del SAT:

1. En la tarjeta de declaraciones, elige **Mensuales** (portal nuevo, ejercicio 2025 en adelante) o **Anual**. En la
   tarjeta de DIOT, el botón abre el portal de la DIOT (desde agosto de 2025).
2. Escribe el texto de la imagen y da clic en **Entrar y descargar** o pulsa Enter. Cada portal pide su propio
   captcha.
3. Se bajan solo los acuses del ejercicio que todavía no están guardados; al terminar aparece cuántos encontró el SAT,
   cuántos son nuevos y cuántos ya estaban. Con la sesión abierta, **Descargar acuses** vuelve a buscar sin captcha.

En la tabla de DIOT, las columnas **IVA bóveda** y **Diferencia** comparan el IVA pagado del acuse contra el que suman
los XML recibidos de la bóveda en ese mes, y el botón de Excel baja la comparación por proveedor. Si la bóveda no tiene
XML recibidos del mes, dice **Sin XML en la bóveda** y el Excel queda apagado: primero baja esos XML (ver
[Descargar tus CFDI del SAT](#descargar-tus-cfdi-del-sat)).

### Empresas con SINUBE y con NominaX

En la lista de **Empresas**, las columnas **SINUBE** y **NominaX** tienen un interruptor por empresa; se guarda al
momento. El mismo interruptor está en **Herramientas SINUBE** y en **Acceso NOMINAX**. El de SINUBE lo cambia quien tiene
permiso de **Importación a SINUBE**.

Apagado, CFDI Manager no consulta ni envía nada a ese sistema para la empresa. El acceso guardado se conserva y vuelve a
servir al encenderlo. Una empresa nueva empieza apagada en los dos.

### Acceso NOMINAX

Usuario y contraseña de NominaX con los que [Trabajadores](#trabajadores) descarga el catálogo de trabajadores, y el
nombre de la empresa en NominaX si es distinto de su nombre corto o razón social. **Probar acceso** entra a NominaX y
dice cuántas empresas tiene el panel del despacho y en qué página está esta.

### Revisar la empresa

Arriba de la lista, una franja de indicadores cuenta las empresas, las activas, las que tienen e.firma vigente, por
vencer o faltante y las que tienen opinión del SAT. Clic en un indicador deja solo esas empresas en la lista, en
**Periodo de trabajo** y en **Descarga SAT**; otro clic en el mismo, o en **Empresas**, las muestra todas. Al pasar el mouse por los botones de acciones se ve qué hace cada
uno.

En la lista de **Empresas** cada renglón muestra si tiene e.firma (**FIEL OK**, **Sin FIEL** o **FIEL de otro RFC**),
cuándo vence y si tiene CIEC. El botón de estado SAT avisa si la e.firma está **Vigente**, **Próxima a vencer** (menos
de 60 días) o **Vencida**.

La columna **#** es el número de la empresa: no cambia al ordenar ni al buscar. El buscador acepta ese número (o
varios separados por coma), el RFC, el nombre y, para el Administrador, el usuario asignado. Clic en **#**, **RFC**,
**Empresa** o **Usuarios** ordena la lista; otro clic la invierte. Lo mismo en las demás listas de empresas
(Periodo de trabajo, Descarga SAT) y en el selector de empresa de arriba.

Los botones **PDF** y **Excel**, junto al buscador, bajan la lista como se ve (con el filtro, la búsqueda y el orden): RFC,
empresa, regímenes, opinión SAT y su fecha, estado y vencimiento de la e.firma, CIEC, usuarios asignados (solo el
Administrador) y si está activa.

## Descargar tus CFDI del SAT

### Descarga automática

Arriba, junto a la empresa activa, está el interruptor **Descarga SAT automática**. Al encenderlo:

- CFDI Manager revisa cada 30 minutos y pide al SAT lo que falte, desde la fecha **Descargar desde** hasta ayer.
- Debajo del interruptor ves la última revisión: fecha, cuántos XML llegaron y cuántas solicitudes siguen en proceso.
- **Descargar ahora** revisa en ese momento sin esperar.

El interruptor no se puede encender si la empresa no tiene e.firma ("Sin e.firma"). Con CFDI Manager en la bandeja,
la descarga sigue aunque cierres la ventana.

> El SAT tarda de minutos a horas en preparar cada solicitud. Es normal que los XML no lleguen al instante.

### Descarga manual (Descargas SAT)

En **Descargas SAT**, pestaña **Con e.firma (descarga masiva)**:

1. **Probar certificados** y **Probar conexión SAT** confirman que la e.firma funciona; el resultado sale en etiquetas
   verdes o rojas (CER, KEY, contraseña, RFC, vigencia).
2. En **Nueva solicitud** elige **Fecha inicial**, **Fecha final**, **Emitidos** o **Recibidos**, y qué bajar:
   **XML** o **Metadatos (lista y estatus)**. En **Documento** elige **CFDI** o **Retenciones e Información de Pagos**.
3. Da clic en **Consultar SAT**.
4. En **Solicitudes** sigue el estado. Con **Verificar cada minuto** marcado se revisa solo:

| Estado | Qué significa |
|---|---|
| **Aceptada** / **En proceso** | El SAT la está preparando |
| **Terminada** | Lista: da clic en el botón verde de descarga (Descargar e importar) |
| **Descargada** | Los XML ya están en CFDI Manager |
| **Error** / **Rechazada** / **Vencida** | El SAT no la entregó, o ya no entrega sus paquetes porque se venció; vuelve a pedirla |

Los XML recibidos que están cancelados no los entrega el SAT; consúltalos pidiendo **Metadatos**.

La pestaña **Con CIEC (portal SAT)** busca en el portal del SAT (máximo 500 CFDI por consulta). Para periodos largos
conviene la descarga con e.firma.

En **Documento** elige **CFDI** o **Retenciones e Información de Pagos**. Las retenciones se buscan con la misma sesión,
sin otro captcha, y al descargarlas quedan en la pantalla **Retenciones** con su estado (vigente o cancelada).

## Usuarios y permisos

Solo el **Administrador** entra a **Usuarios**. Da clic en **Nuevo usuario**. La ficha está en pestañas; cada una
muestra a la derecha cuántas tiene asignadas (por ejemplo, Tareas 12/14), y lo capturado no se pierde al cambiar de
pestaña.

1. **Datos generales**: **Usuario** (con el que entrará; no se puede cambiar después), **Nombre completo** y **Correo
   electrónico**, y abajo **Acceso**: **Generar contraseña temporal** (recomendado: el usuario elige la suya al entrar) o **Escribir la
   contraseña**. Con el correo configurado puedes marcar **Enviar correo de bienvenida**. Al editar, ahí están
   **Usuario activo** y **Restablecer contraseña**.
2. **Rol**:

| Rol | Qué puede hacer |
|---|---|
| **Administrador** | Todo: usuarios, empresas y todas las operaciones |
| **Supervisor** | Configura y opera sus empresas asignadas |
| **Contador** | Importa, descarga y exporta CFDI de sus empresas asignadas |
| **Consulta** | Solo consulta y reportes de sus empresas asignadas |

3. **Tareas**: las opciones del menú que verá. Las que desmarques no le aparecerán. **Resumen** siempre está.
   **Empresas** (grupo Configuración) se puede dar a cualquier rol: quien no es Administrador ve y edita sus empresas
   asignadas y puede dar de alta nuevas, que se le asignan solas. Al escribir el RFC se avisa si ya existe (en la
   app de escritorio conectada al servidor, se revisa en el servidor). A Contador y Consulta les llega desmarcada.
4. **Herramientas** y **Reportes**: los botones de Administración de XML que podrá usar (sin la tarea Administración
   de XML no aplican). El Administrador no tiene estas pestañas: tiene todo.
5. **Empresas**: las empresas que podrá consultar (filtra por RFC o nombre). El Administrador tiene todas.
6. **Correo** (solo al editar): su correo de envío; ver [Correo](#correo).
7. Da clic en **Crear usuario** (o **Guardar cambios**). Si generaste una contraseña temporal, se muestra una sola vez: compártela por un
   medio seguro.

Desde la lista puedes **Editar**, **Restablecer contraseña** o desbloquear a un usuario que se equivocó varias veces.

### Bitácora de movimientos

Solo el **Administrador** entra a **Bitácora**. Muestra cada movimiento con fecha, usuario, equipo (dirección IP), empresa,
módulo, acción y detalle; si no se completó, el motivo en rojo.

| Tipo | Qué incluye |
|---|---|
| **Salida** | CFDI subidos a SINUBE (uno por renglón, con su UUID), envíos y solicitudes al SAT, correos, archivos descargados y respaldos |
| **Entrada** | Descargas del SAT, IMSS y NominaX, consultas a SINUBE e importaciones |
| **Cambio** | Altas y cambios de empresas, accesos, usuarios, permisos y ajustes |
| **Consulta** | XML y PDF abiertos en pantalla |
| **Sesión** | Entradas, salidas e intentos fallidos |

Abre en el día de hoy. Filtra por fechas, usuario, tipo o **Solo con error**, o busca por RFC, UUID, archivo o acción; **Excel**
exporta lo filtrado. **Sistema (automático)** es lo que hace la app sola, como la descarga automática del SAT. Las
contraseñas nunca se registran. Lo que alguien haga directamente en el portal de SINUBE o del SAT no aparece aquí.

## Correo

Cada usuario envía con su propio correo. Hay dos cuentas:

- **Mi correo** (menú de tu usuario, arriba a la derecha): la cuenta con la que salen los correos que tú envías
  (Enviar por correo, Enviar CFDI, reportes, documentos SAT). Cada usuario configura la suya.
- **Correo del sistema** (**Herramientas** → **Correo del sistema**, solo Administrador): la de bienvenidas,
  contraseñas y cierre de mes, y la que usan los usuarios que todavía no configuran la suya.

El Administrador también puede configurar el correo de cualquier usuario en **Usuarios**: al editarlo, la pestaña
**Correo** es el mismo Mi correo del usuario, con sus indicadores y las pestañas
**Servidor y prueba** (la prueba va de entrada al correo del usuario), **Mensaje, copia y firma** y **Últimos envíos**.
Lo que se guarde ahí lo ve el usuario en su Mi correo, y al revés.

Al enviar, la ventana muestra **De** con la cuenta que se usará: **Tu correo** o **Correo del sistema** (con la liga
**Configurar mi correo**).

Para configurar cualquiera de las dos:

1. Activa **Habilitado**.
2. Usa un botón de **Valores comunes** (**Microsoft 365**, **Gmail / Workspace** o **SSL 465**) o captura
   **Servidor**, **Puerto** y **Seguridad** de cualquier otro proveedor. El botón que coincide con lo capturado se ve
   encendido, y el primer indicador de arriba muestra el modo de conexión.
3. **Usuario** y **Contraseña** de la cuenta de correo. En Gmail, y en Microsoft 365 con verificación en dos pasos,
   usa una *contraseña de aplicación* o, en Microsoft 365, **Conectar con Microsoft 365** (ver
   [Cuentas con MFA](#cuentas-con-mfa)). La contraseña se guarda cifrada.
4. **Correo remitente** y **Nombre del remitente**. En Mi correo vienen de entrada tu correo y tu nombre de Usuarios.
5. Da clic en **Guardar** y después, en **Correo de prueba**, escribe un correo y da clic en **Probar**. Revisa la
   bandeja de entrada (y la de spam).

**Mensaje, copia y firma**: el **Mensaje del correo** y la **Copia (CC)** llenan la ventana de envío (reportes,
documentos SAT…); ahí se pueden cambiar en cada envío. La **Firma** va al final de los correos. En Mi correo son los
tuyos; si los dejas vacíos se usan los del sistema. El mensaje y la firma se escriben con formato: negritas, tamaño y
color de letra, alineación, viñetas e imágenes (pégalas con Ctrl+V o con el botón de imagen). En la firma, el
logotipo queda a la izquierda y lo escrito, en renglones a su derecha. Da clic en **Guardar mensaje, copia y firma**.

**Aviso de tipo de cambio** (solo en el correo del sistema): envía a cada usuario activo con correo los tipos de cambio del
día en cuanto están los tres. El dólar americano es el del DOF; el dólar canadiense y el euro son ese dólar por la
equivalencia mensual de Banxico, como indica el artículo 20 del CFF. El servidor pregunta al DOF cada 5 minutos, de lunes a
viernes de 7:00 a 22:00, y envía un solo aviso por día. En **Destinatarios adicionales** van los correos de quienes no son
usuarios. **Enviar ahora** lo manda a mano, aunque el aviso esté apagado o ya haya salido: muestra los últimos tipos de
cambio publicados y deja elegir entre quienes no lo han recibido y todos.

**Últimos envíos**: en Mi correo, los tuyos; en el correo del sistema, los de todos, con quién envió y desde qué
correo.

### Cuentas con MFA

Si tu cuenta pide verificación en dos pasos (MFA: código, app Authenticator o SMS), la contraseña normal no sirve
para enviar desde CFDI Manager. Hay tres opciones:

**Gmail o Google Workspace: contraseña de aplicación**

1. Entra a [myaccount.google.com/security](https://myaccount.google.com/security) y activa la **Verificación en
   dos pasos** (si ya está activa, sigue al paso 2).
2. Abre [myaccount.google.com/apppasswords](https://myaccount.google.com/apppasswords), escribe un nombre (por
   ejemplo *CFDI Manager*) y da clic en **Crear**.
3. Copia la contraseña de 16 letras que aparece (solo se muestra una vez; los espacios no importan).
4. En Mi correo: botón **Gmail / Workspace**, **Usuario** = tu correo de Gmail, **Contraseña** = la de 16 letras,
   **Guardar** y **Probar**.

Si la página dice que la opción no está disponible: en Google Workspace el administrador puede haberla bloqueado, y
no existe en cuentas con Protección avanzada o con verificación solo por llave de seguridad.

**Microsoft 365: Conectar con Microsoft 365 (recomendado)**

No usa contraseña: inicias sesión en Microsoft, con tu MFA de siempre, y autorizas a CFDI Manager a enviar correo.

1. En Mi correo da clic en **Conectar con Microsoft 365**.
2. Aparece un código. Da clic en la liga **microsoft.com/devicelogin** (se abre en otra pestaña), escribe el código
   (el botón junto a él lo copia), inicia sesión con tu cuenta de trabajo y acepta.
3. Al volver, la tarjeta dice **Conectado con Microsoft 365 como** tu cuenta; el servidor queda en
   smtp.office365.com, puerto 587, STARTTLS. Da clic en **Probar**.

Para dejar de usarlo, **Desconectar**. Si cambias la contraseña de Microsoft o el administrador revoca el acceso, los
envíos marcarán error y basta con conectar de nuevo. El botón está apagado mientras el Administrador no registre la
aplicación (ver [Registrar la aplicación en Microsoft Entra](#registrar-la-aplicacion-en-microsoft-entra)). El correo
remitente debe ser el de la cuenta conectada, o uno sobre el que tenga permiso **Enviar como**.

**Microsoft 365: contraseña de aplicación**

Solo existe si la empresa usa la MFA *por usuario* (la clásica) y el administrador permite contraseñas de aplicación
(Centro de administración de Microsoft Entra → **Multifactor authentication** → configuración del servicio →
**Permitir a los usuarios crear contraseñas de aplicación**). Con los *valores predeterminados de seguridad* o con
acceso condicional no está disponible: usa **Conectar con Microsoft 365**.

1. Entra a [mysignins.microsoft.com/security-info](https://mysignins.microsoft.com/security-info).
2. **Agregar método de inicio de sesión** → **Contraseña de aplicación**, ponle nombre (*CFDI Manager*) y da clic
   en **Siguiente**.
3. Copia la contraseña (solo se muestra una vez).
4. En Mi correo: botón **Microsoft 365**, **Usuario** = tu correo, **Contraseña** = la de aplicación, **Guardar** y
   **Probar**.

Microsoft anunció que dejará de aceptar usuario y contraseña (incluida la de aplicación) en el envío por SMTP; cuando
eso pase en tu empresa, cambia a **Conectar con Microsoft 365**.

**En los dos casos de Microsoft 365**, el buzón debe tener activado el envío por SMTP: Centro de administración de
Exchange → **Destinatarios** → **Buzones** → el buzón → **Administrar aplicaciones de correo electrónico** →
**SMTP autenticado** encendido (y que no esté apagado para toda la organización). Si no, la prueba dice que Microsoft
rechazó el envío.

### Registrar la aplicación en Microsoft Entra

Lo hace una sola vez un administrador de Microsoft 365 de la empresa, para que aparezca **Conectar con Microsoft 365**:

1. Entra a [entra.microsoft.com](https://entra.microsoft.com) → **Aplicaciones** → **Registros de aplicaciones** →
   **Nuevo registro**.
2. Nombre: *CFDI Manager*. Tipos de cuenta: **Solo las cuentas de este directorio organizativo**. URI de
   redirección: vacío. Da clic en **Registrar**.
3. En **Información general** copia el **Id. de aplicación (cliente)** y el **Id. de directorio (inquilino)**.
4. **Autenticación** → **Configuración avanzada** → **Permitir flujos de clientes públicos**: **Sí** → **Guardar**.
5. **Permisos de API** → **Agregar un permiso** → **API que usa mi organización** → busca **Office 365 Exchange
   Online** → **Permisos delegados** → marca **SMTP.Send** → **Agregar permisos**. Agrega también, de **Microsoft
   Graph** → **Permisos delegados**: **offline_access**, **openid**, **email** y **profile**.
6. Da clic en **Conceder consentimiento de administrador para** *tu empresa* y confirma.
7. En CFDI Manager: **Herramientas** → **Correo del sistema** → tarjeta **Microsoft 365 sin contraseña**: pega el
   **Tenant ID** (Id. de directorio) y el **Client ID** (Id. de aplicación) y da clic en **Guardar**.

No se crea ningún secreto ni certificado: cada usuario autoriza con su propia cuenta. Si la empresa tiene acceso
condicional que bloquea el *flujo de código de dispositivo*, el administrador debe permitirlo para esta aplicación.

## Periodo de trabajo

Cada empresa tiene su propio periodo de trabajo: el mes con el que abren Resumen, Ingresos y egresos, Administración
de XML, Descargas SAT, Exportaciones, SINUBE, Declaraciones y las demás pantallas con fechas. Al cambiar de empresa en
la barra de arriba, las fechas se mueven al periodo de esa empresa.

- **Automático**: el mes en curso.
- **Mes fijo**: un mes y año que tú eliges. Sirve para terminar un mes cuando ya empezó el siguiente.

**Para una empresa**: en **Empresas** → **General**, campo **Periodo de trabajo**, y da clic en **Guardar cambios**.

**Para varias a la vez**: entra a **Herramientas** → **Periodo de trabajo**:

1. Elige **Automático** o **Mes fijo** con su mes y año.
2. Marca las empresas en la lista. Puedes buscar por número de empresa, RFC o nombre; para varias, escribe sus
   números separados por coma (por ejemplo `42, 78, 94`). La casilla del encabezado marca o desmarca todas las que se
   ven.
3. Da clic en **Aplicar a … empresas** y confirma.

La columna **Periodo actual** muestra el de cada empresa; cada mes tiene su color (por ejemplo, noviembre azul marino y
diciembre café) para distinguirlos de un vistazo.

## Respaldo

En instalación propia todo vive en tu PC: si el disco falla, se pierde. Configura el respaldo desde el primer día.
Entra a **Herramientas** → **Respaldo** (solo Administrador):

1. **Carpeta destino**: de preferencia una carpeta de OneDrive o Google Drive, o un disco externo, para que el
   respaldo quede fuera de la PC.
2. **Hora (lunes a viernes)**: por omisión 02:00. La PC debe estar encendida y CFDI Manager abierto o en la bandeja.
3. **Diarios a conservar**: por omisión 5.
4. **Contraseña del respaldo** (mínimo 8 caracteres): con ella el respaldo lleva también las contraseñas guardadas
   (CIEC, SINUBE, correo, e.firma) protegidas. **Anótala**: sin ella, al restaurar en otra PC hay que volver a
   capturarlas. Se escribe una vez; después aparece como **definida**.
5. Da clic en **Guardar**. Con **Respaldar ahora** haces uno en ese momento.

Cada respaldo es un ZIP con la base de datos y los archivos. Además de los diarios, se guarda uno por mes que no se
borra.

### Restaurar un respaldo (por ejemplo, en una PC nueva)

1. Instala CFDI Manager en la PC nueva en **instalación propia** y entra con el administrador que creaste al
   instalar.
2. Copia el ZIP del respaldo a esa PC, o deja que OneDrive o Google Drive sincronice la carpeta de respaldos.
3. Entra a **Herramientas** → **Respaldo** → **Restaurar un respaldo en esta PC**. Elige la carpeta con **Examinar…**:
   aparecen los respaldos que hay en ella y en sus carpetas Diarios y Mensuales, con su fecha, el equipo de donde
   salieron y si traen las contraseñas.
4. Da clic en el respaldo, escribe su **contraseña**, marca **Reemplazar toda la información de esta PC…** y da clic
   en **Restaurar**.
5. Al terminar, CFDI Manager se reinicia solo. Entra con un usuario **del respaldo**: el administrador que creaste
   al instalar ya no existe.

Se reemplazan la base de datos y los archivos de esta PC. Lo que había se aparta en una carpeta
`Storage_antes_de_restaurar_…` junto a Storage; bórrala cuando ya no la necesites. Si la contraseña no es correcta o
algo falla antes de terminar, la PC queda como estaba. Las rutas de los XML se ajustan solas a la carpeta de datos de
esta PC.

## Pasar tu información al servidor (migración)

Si trabajabas en **instalación propia** y te vas a conectar al servidor de la oficina, el paquete de migración lleva
tus empresas al servidor **sin reemplazar lo que ya tiene**. A diferencia de Restaurar, no borra nada: agrega.

**En tu PC (instalación propia)**, entra a **Herramientas** → **Migración** (solo Administrador):

1. Marca las empresas que quieres llevar (vienen todas marcadas).
2. Elige la carpeta donde se guarda el paquete (una USB, OneDrive…) con **Examinar…**.
3. Escribe una **contraseña del paquete** (mínimo 8 caracteres) y confírmala. Protege las contraseñas guardadas
   (CIEC, e.firma, SINUBE) que van dentro.
4. Da clic en **Generar paquete**. Se crea `CFDIManager_Migracion_<equipo>_<fecha>.zip`. Tu PC no cambia.

**En el servidor**, el Administrador:

1. Copia el ZIP a una carpeta del servidor.
2. Entra a **Herramientas** → **Migración** → **Importar el paquete en el servidor**, elige esa carpeta y da clic en
   **Buscar paquetes**.
3. Da clic en el paquete, escribe su contraseña y da clic en **Revisar**. Sin cambiar nada, muestra:
   - **Empresas**: **Nueva** (entra completa) o **Se combina con…** cuando el servidor ya tiene ese RFC. En ese caso
     solo se agregan los CFDI, metadatos y archivos que le faltan; su e.firma, CIEC y SINUBE se quedan como están.
   - **Usuarios**: los que usan esas empresas, con el nombre con que entran. Si el nombre ya existe en el servidor
     aparece **ya existe** y se propone otro (por ejemplo `admin.rfc`); cámbialo si quieres, o déjalo vacío para no
     importar ese usuario. Un **Administrador** de tu PC entra como **Supervisor** de sus empresas, porque en el
     servidor el Administrador ve las de todos.
4. Deja marcada **Respaldar este equipo antes de importar** (requiere la carpeta de la pestaña Respaldo), marca
   **Revisé lo que se va a importar** y da clic en **Importar**.

Se importa todo en un solo paso: si algo falla, el servidor queda como estaba. Los usuarios entran con la misma
contraseña que tenían. Un paquete solo se puede importar una vez. Después, en tu PC elige el modo **Servidor** en la
configuración de la app para trabajar ya conectado.

El paquete lleva tus contraseñas guardadas: no lo mandes por correo y bórralo de la USB cuando termines.

## El ícono junto al reloj

Clic derecho en el ícono de CFDI Manager (la carpeta con el sello verde) junto al reloj de Windows:

| Opción | Para qué |
|---|---|
| **Abrir CFDI Manager** | Muestra la ventana |
| **Recargar** | Vuelve a cargar la pantalla |
| **Configuración…** | Cambia el modo, los servidores o las opciones de la ventana |
| **Buscar actualizaciones** | Revisa si hay una versión nueva |
| **Salir** | Cierra CFDI Manager por completo y detiene la descarga automática |

### Actualizaciones

CFDI Manager revisa solo si hay una versión nueva al abrirse y cada 6 horas. Cuando la encuentra, avisa y la instala
al salir, o en ese momento con **Instalar la versión… y reiniciar** en el menú del ícono. Tus datos no se tocan.

## La pantalla principal

Arriba de cada pantalla está la barra con lo que usas todo el tiempo:

| Elemento | Para qué |
|---|---|
| **Empresa activa** | Elige con qué empresa trabajas. Escribe parte del RFC o del nombre para buscarla; con ↑ ↓ y Enter la eliges con el teclado. La lista abre en la empresa activa, marcada en amarillo. Todas las pantallas muestran solo esa empresa |
| **Descarga SAT automática** | Enciende o apaga la descarga del SAT de la empresa activa (ver [Descargar tus CFDI del SAT](#descargar-tus-cfdi-del-sat)) |
| **XML indexados** | Cuántos XML de la empresa tiene registrados CFDI Manager |
| **Actualizar índice** | Lee otra vez la carpeta de XML de la empresa y registra los nuevos. Se hace solo cada 10 minutos; úsalo si acabas de copiar XML a la carpeta |
| Luna / sol | Cambia entre tema claro y oscuro |

A la izquierda está el menú. Arriba está el logo de CFDI Manager: un clic en él te regresa al **Resumen**. Cada opción
tiene un ícono de color para ubicarla rápido (por ejemplo, verde para ingresos y rojo para egresos), y la opción en la
que estás se marca con una línea verde. Unas líneas tenues separan los bloques del menú: consulta (Resumen y CFDI),
XML y descargas, importaciones y SINUBE, y revisiones y configuración. Solo ves las opciones que el administrador te asignó; con el botón ☰ lo haces
más angosto y queda solo el símbolo del logo y los íconos.

## Resumen

Es la primera pantalla: los totales del periodo de la empresa activa. Cambia **Fecha inicial** y **Fecha final** y da
clic en **Consultar**.

![Resumen fiscal](ayuda/img/resumen.png)

- Arriba, los cuatro totales: **Facturación neta** (facturas menos notas de crédito), **Compras netas**, **Ventas −
  compras** y **CFDI del periodo**. Los CFDI cancelados no se cuentan.
- Si hubo cancelados, junto a **Facturación neta** aparece **Facturación real** (facturas menos notas de crédito, sin
  cancelados) y lo mismo con **Compras netas**; **CFDI del periodo** dice cuántos cancelados hubo.
- **Emitidos (Facturación y ventas)**: lo que la empresa facturó. **Recibidos (Compras y gastos)**: lo que le
  facturaron.
- La barra de colores muestra cuántos CFDI hay de cada tipo, y las tarjetas su importe: **Facturas**, **Nómina**,
  **Notas de crédito**, **Traslados** y **Pagos**.

**Facturas emitidas a la propia empresa.** Si alguna de tus empresas se facturó a sí misma, arriba aparece un aviso con
RFC, folio, fecha, importe y estado en el SAT. Incluye todas tus empresas, no solo la activa. Deja de salir cuando el
CFDI queda como cancelado (en **Administrar XML**, **Valida Estado SAT**) o cuando alguien da clic en **Revisada**, que lo
quita para todos los usuarios. Los traslados no se avisan. El rol Consulta ve el aviso, pero no puede marcarlo.

### Proyección de IVA

En la pestaña **Proyección de IVA** ves un cálculo estimado del IVA del periodo:

![Proyección de IVA](ayuda/img/proyeccion-iva.png)

- **Emitidos**: el **IVA trasladado** a tus clientes y lo que ellos te retuvieron.
- **Recibidos**: el **IVA acreditable** de tus proveedores y lo que tú les retuviste.
- **Proyección**: **IVA cobrado** − **IVA acreditable** − **Saldo a favor anterior** = **IVA por pagar** (o **Saldo
  a favor de IVA**), más las **Retenciones por enterar** = **Total estimado a pagar**. Arriba a la derecha está la
  fecha límite de pago: el 17 del mes siguiente (si cae en fin de semana, el lunes).
- **Pendientes**: el IVA de las facturas PPD de los últimos 12 meses que siguen sin pagarse a la fecha final.
  **IVA por cobrar** (de tus clientes) − **IVA por acreditar** (de tus proveedores) = el IVA que pagarás o tendrás a
  favor cuando se cobren y paguen. El saldo de cada factura es su total menos sus complementos de pago y sus notas de
  crédito.
- **IVA por mes**: de enero a la fecha final, cada mes con su IVA neto, el saldo a favor que se aplica, el IVA a
  pagar, el saldo a favor que pasa al mes siguiente, las retenciones y la fecha límite. Si la empresa traía saldo a
  favor de años anteriores, escríbelo en **Saldo a favor al 1 de enero** y oprime **Guardar**.

Toma en cuenta las facturas pagadas en una sola exhibición (PUE), las notas de crédito y los complementos de pago, sin
los CFDI cancelados. Es una estimación para planear; la declaración la hace tu contador.

## CFDI de ingresos y egresos

**CFDI de ingresos** muestra lo que la empresa emitió y **CFDI de egresos** lo que recibió. Las dos funcionan igual.

![CFDI emitidos](ayuda/img/cfdi-ingresos.png)

1. Filtra por **Tipo CFDI** (facturas, nómina, notas de crédito, traslados o pagos), por fechas, o escribe en
   **Búsqueda** un UUID, RFC, razón social, serie o folio. Da clic en **Consultar**.
2. Las tarjetas de colores también filtran: da clic en **Notas de crédito** para ver solo esas.
3. En cada renglón, los íconos de **Acciones** abren el XML, generan el PDF o consultan el estado en el SAT.
4. Da clic en un renglón para ver su detalle:

![Detalle de un CFDI](ayuda/img/cfdi-detalle.png)

### Estado SAT

La columna **Estado SAT** dice si el CFDI está vigente o cancelado según el SAT, y cuándo se revisó. Para revisar
varios a la vez usa **Validar pendientes SAT**; con **Lote SAT** eliges cuántos revisa en cada vuelta. El avance se ve
en la tarjeta **Validación SAT por lote** (vigentes, cancelados, no encontrados y errores).

## Retenciones

**Retenciones** muestra los CFDI de Retenciones e Información de Pagos (intereses, dividendos, pagos al extranjero…) que
la empresa emitió o recibió. Se bajan en **Descargas SAT** eligiendo ese **Documento**, o se importan en **Importaciones**.

1. Filtra por emitidas o recibidas, ejercicio, clave de retención, o escribe un UUID, RFC, nombre o folio.
2. Da clic en un renglón para ver su detalle y los datos del complemento.
3. **Descargar XML** y **Ver PDF** son del renglón elegido; **ZIP de XML** y **ZIP de PDF** llevan todas las del filtro.

La descarga automática pide una vez al día las del ejercicio en curso (en enero, también las de diciembre). Las de
ejercicios anteriores se piden a mano en **Descargas SAT**.

El ejercicio es el del periodo de la retención, no el de su expedición. Las canceladas no entran en los totales; el
**Estado SAT** sale de los **Metadatos**, y sin ellos dice "Sin validar".

También están en **Administración de XML**, pestaña **Retenciones**, por fecha de expedición. No se
cuentan en **Todos**.

## Administración de XML

Es la pantalla para trabajar con los XML: buscarlos, revisarlos, sacar reportes, PDF, ZIP y enviarlos por correo.

![Administración de XML](ayuda/img/administracion-xml.png)

### Elegir qué XML ver

1. **Tipo**: **Emitidos** o **Recibidos**.
2. **Año** y **Mes**. Con <kbd>Ctrl</kbd> + clic eliges varios meses, o enciende **Acumular** para sumar los meses
   anteriores.
3. **Día**: **Todo el mes** o un día (con <kbd>Ctrl</kbd> + clic, varios).
4. Las pestañas de la tabla separan por tipo: **Facturas**, **Nómina 1.2**, **Notas de crédito**, **Traslados**,
   **Pagos** y **Retenciones**. Solo se ven las que tienen comprobantes; el resumen de abajo muestra los totales por tipo.
5. En las pestañas de **Nómina** aparece además la **Fecha de pago** de cada recibo.
6. **Buscar por** encuentra un UUID, RFC, nombre, serie o folio dentro de lo filtrado.
7. **Filtrar** (abajo de la tabla) deja solo **Vigentes**, **Cancelados**, **Sin validar en SAT**, **Duplicados**,
   **PPD** o **Relacionados**.

Al dar clic en un renglón, arriba aparece la **vista previa**: el XML y la primera hoja del PDF (doble clic para
abrirlos). Abajo, **Conceptos**, **Impuestos**, **Impuestos locales** y **Complemento** muestran el detalle.

### Marcar comprobantes

Las herramientas trabajan sobre los renglones **marcados**; si no marcas ninguno, sobre **todo lo filtrado**.

- <kbd>Ctrl</kbd> + clic marca o desmarca un renglón.
- <kbd>Shift</kbd> + clic marca un rango.
- La casilla del encabezado marca todo el filtro, en todas las páginas.

Con **Columnas** eliges qué columnas ver. Un clic en el encabezado de una columna ordena por ella; otro invierte el orden.

La pestaña **Retenciones** funciona igual: sus marcas valen para **Enviar CFDI** y los ZIP de XML y PDF, y guarda sus
propias columnas.

### Herramientas

El panel **Herramientas**, a la derecha de la pantalla:

| Herramienta | Qué hace |
|---|---|
| **Exportar a Excel** | Abre un menú con el **Resumen General** y los reportes (general, conceptos, agrupado por cliente o proveedor, por mes, Pareto 80-20, anual…); da clic en uno para descargarlo. El **Reporte anual** toma todo el año elegido aunque hayas marcado meses o renglones: resumen anual con gráfico, análisis por mes (enero a diciembre), neto por cliente o proveedor mes a mes y el detalle |
| **Exportar a Excel** → **Resumen General** | Eliges cuáles de tus empresas incluir (vienen todas marcadas) y genera un Excel con una hoja por empresa (la hoja lleva su RFC): cantidad, subtotal y total por tipo de comprobante del periodo elegido, con una tabla de emitidos y otra de recibidos |
| **Imagen del resumen** | Una imagen con los totales para pegar en un correo o en WhatsApp |
| **Enviar por correo** | Abre un menú con los mismos reportes: elige uno y después **Emitidos**, **Recibidos** o **Ambos**; se manda en Excel con la imagen del resumen. En **Resumen General** eliges las empresas y se manda solo el Excel |
| **Enviar CFDI** | Manda a cada cliente o proveedor el PDF y XML de sus comprobantes (hasta 200 a la vez), un correo por cada uno. Con **Todos en un solo correo** van todos juntos a los correos que escribas en **Para** |
| **Abrir XML** / **Generar PDF** | El XML o el PDF del renglón elegido |
| **Valida Estado SAT** | Revisa en el SAT si siguen vigentes |
| **Localizar XML** | Abre el Explorador de Windows con el archivo marcado |
| **Importar XML** | Agrega XML desde tu PC o desde una carpeta |
| **Descargar XML (ZIP)** / **Descargar PDF (ZIP)** | Todos los XML o PDF en un ZIP |
| **Agrupaciones** | Totales por emisor, receptor, mes, uso de CFDI, método de pago o tipo |
| **Renombrar XML's** | Copias de los XML con el nombre que elijas (por ejemplo Serie_Folio_UUID), en un ZIP; los originales no cambian |
| **Catálogo de logos** | El logo que aparece en los PDF de cada RFC emisor |
| **Verifica series** | Folios faltantes o repetidos de cada serie |
| **Leer complemento** | El complemento del XML (pagos, nómina…) en forma de árbol |
| **Dirección de datos** | En qué carpeta están los XML de la empresa |

Si no ves alguna, el administrador no te la asignó.

### Imagen del resumen

Elige **Solo emitidos**, **Solo recibidos** o **Emitidos y recibidos**, y después **Copiar para correo**, **Copiar para
WhatsApp** o **Descargar imagen**. Pégala con <kbd>Ctrl</kbd> + <kbd>V</kbd> en el correo o en el chat.

![Imagen del resumen](ayuda/img/imagen-resumen.png)

## Trabajadores

En **Administración de XML** → **Nómina** → **Trabajadores** está el catálogo de trabajadores de la empresa activa,
con su **Salario Diario**, que el XML de nómina no trae (solo el SBC y el SDI). Tiene dos opciones: **Descarga**
(traer el catálogo de NominaX y verlo en tabla) y **Consulta** (la ficha de cada trabajador).

**Descarga directa de NominaX**

1. En **Empresas** → **Acceso NOMINAX** (o con el botón **NominaX** de Trabajadores) escribe tu usuario y contraseña
   de NominaX y da clic en **Guardar**. La cuenta es una sola para todas las empresas; la contraseña se guarda
   cifrada y, para conservarla, deja el campo vacío. **Probar acceso** entra a NominaX y dice cuántas empresas tiene
   el panel del despacho y en qué página está la empresa, sin descargar nada.
2. En **Trabajadores** → **Descarga**, da clic en **Descargar de NominaX**. CFDI Manager entra a NominaX, busca la empresa en todas
   las páginas del panel, descarga el reporte **Datos Generales del Empleado** y lo importa. Los trabajadores que ya
   estaban se actualizan.

La empresa se busca con su **nombre corto** y, si no aparece, con su **razón social**, sin el régimen capital
(S.A. de C.V., S. de R.L. de C.V., S.C., etc.). Si en NominaX se llama distinto, escribe ese nombre en **Nombre de
la empresa en NominaX** de la pestaña **Acceso NOMINAX**; vacío, vuelve a usar el nombre corto. Si la empresa
también existe en NominaX con **[ASIMILADOS]**, se descargan e importan las dos. Si el reporte descargado es de otra
empresa, no se importa nada.

**Importar el CSV a mano**

1. En NominaX, ve a **Reportes** y ejecuta **Datos Generales del Empleado**; descarga el CSV.
2. En **Trabajadores** → **Descarga**, da clic en **Importar CSV** y elige el archivo.

El aviso **con recibos sin catálogo** cuenta a los trabajadores que tienen recibos en la bóveda pero no vienen en el
archivo. El PDF del recibo y la hoja **Nomina** del reporte general muestran el Salario Diario del catálogo; si el
trabajador no está, lo calculan con los sueldos (percepción 001) entre los días pagados y lo marcan como
**calculado**.

**Consulta**

En **Trabajadores** → **Consulta** ves la ficha de un trabajador a la vez, solo para consulta, con todos los datos
del reporte de NominaX: datos personales, RFC, CURP, número de IMSS, cuenta bancaria, domicilio, registro patronal,
tipo de nómina, turno, contrato, departamento, ubicación, puesto, fechas de alta y de contrato, antigüedad y
salarios.

- Las flechas van al primero, al anterior, al siguiente y al último; en medio se ve la posición (por ejemplo
  **4 de 13**). El orden es por número de trabajador.
- En **Buscar** escribe número, nombre, RFC o CURP y da Enter (o el botón de flecha) para ir al siguiente que
  coincide; también puedes elegirlo de la lista que aparece al escribir.
- Los trabajadores importados antes del 10 de diciembre de 2026 solo tienen los datos básicos: vuelve a descargarlos
  de NominaX para ver la ficha completa.

## Visor de nóminas

En **Administración de XML** → **Nómina** → **Visor de nómina** ves los acumulados de la nómina que timbró la empresa (y la que recibe, ver [Nómina recibida](#nómina-recibida)), por fecha
de pago. Los recibos cancelados no se cuentan.

![Visor de nóminas](ayuda/img/visor-nominas.png)

1. Elige el **Ejercicio** y el **Mes**. Abre en el mes del periodo de trabajo de la empresa (si ese mes no tiene recibos,
   en el último anterior que sí); para el acumulado elige **Todo el año**.
2. **Sueldos, salarios y asimilados** (la pestaña con la que abre el visor): las cifras del ejercicio completo como
   en la declaración anual, sin importar el mes elegido. Indicadores de **Sueldos y salarios** y de **Asimilados a salarios** (total de nómina, ISR retenido,
   ISR enterado y diferencia), la **Información adicional** de viáticos y PTU (exento y gravado) y abajo dos tablas
   mes por mes, una de sueldos y otra de asimilados, con total de nómina, nómina exenta, ISR retenido, ISR enterado,
   diferencia y número de trabajadores. El **ISR enterado** se trae del visor de nómina del SAT con **Traer ISR
   enterado del SAT** (ver **Datos del SAT** abajo). No se captura a mano; un mes que el SAT aún no tiene enterado
   sale en blanco.
3. **Acumulado Anual Total**: el del visor de nómina del SAT. Con **Traer del SAT** (captcha) trae la tabla y el
   árbol tal como los presenta el SAT (etiqueta **SAT** con la fecha de consulta); si aún no se ha traído, se arma con
   los recibos de la bóveda del ejercicio completo (etiqueta **Bóveda**). Arriba, la tabla de Total pagado, exento, subsidio, trabajadores, ISR retenido, enterado y diferencia por
   salarios, total sueldos y total pagado por nómina; abajo, el **Acumulado anual** en árbol (detalle de la nómina,
   subsidio para el empleo, ISR retenido, resumen de pagos y del impuesto retenido y enterado). Da clic en un concepto
   con ⊖ para contraerlo y en ⊕ para abrirlo, o usa **Expandir todo** / **Contraer todo**. Entre la tabla y el árbol,
   los reportes PDF del SAT: **Acumulado anual** (vista anual acumulada, totales por concepto), **Detalle anual**
   (sueldos, asimilados, indemnización, jubilación, ISR retenido y enterado) y **Detalle mensual** (pagos y
   retenciones mes por mes); se habilitan después de **Traer del SAT**.
4. **Acumulado anual** (o **Acumulado de** el mes elegido arriba): la misma tabla del **Detalle mensual** del SAT,
   solo con las cifras del mes elegido (con **Todo el año**, la columna TOTAL). Si el SAT todavía no tiene ese mes, lo
   indica con su información considerada. **Ver el de la bóveda** muestra el acumulado armado con los recibos (sueldos,
   ISR retenido, subsidio, PTU y neto pagado, con el **ISR retenido y enterado**).
5. **Detalle mensual**: como la pantalla "Detalle mensual" del visor de nómina del SAT. Arriba, el número de
   comprobantes de nómina emitidos (trabajadores, vigentes, cancelados e información considerada); abajo, la tabla de
   conceptos con el total y un importe por mes, con su signo (–), (+) o (=). Da clic en un concepto con ⊖ para
   contraerlo y en ⊕ para abrirlo, o usa **Expandir todo** / **Contraer todo**. Al final, **PDF** abre el reporte del
   SAT y **Excel** descarga la misma tabla. Se llena con **Traer del SAT**; **Ver el de la bóveda** muestra el detalle
   armado con los recibos de la bóveda (mes por mes, con el ISR enterado que trajo el SAT y la diferencia contra lo
   retenido) y **Ver el del SAT** regresa.
6. **Trabajadores**: un renglón por trabajador. Da clic en uno para ver sus recibos, con el PDF y XML de cada uno:

![Recibos de un trabajador](ayuda/img/visor-nominas-trabajador.png)

   En la columna **Acumulado anual por patrón** hay un botón por cada patrón que le timbró nómina al trabajador en el
   ejercicio, entre las empresas de la bóveda que puedes ver (la empresa activa en verde, las demás en teal). Cada
   botón abre el **Acumulado Anual por Patrón**, como la pantalla del visor de nómina del trabajador en el SAT: RFC y
   nombre del contribuyente, RFC, nombre y periodo del retenedor, y el árbol de ingresos por sueldos y salarios (con
   los exentos: aguinaldo, prima vacacional, prima dominical y PTU), subsidio para el empleo e impuesto retenido. Se
   arma con los recibos vigentes de la bóveda de ese patrón; **Regresar** lo cierra.
   El periodo va de enero al mes elegido en **Mes**; con **Todo el año**, al mes de corte del visor del SAT de ese
   patrón (si ya se trajo con **Traer del SAT**), como el "Enero-Noviembre" del SAT; sin datos del SAT, todo el año. El
   chip junto a **Ejercicio** dice de dónde salió el corte.
   Con un mes elegido, la lista solo muestra a quien tuvo recibos ese mes; si lo que buscas está en otros meses del
   año, aparece el botón **N sin recibos en (mes) · Ver todo el año**, que cambia el mes a **Todo el año**.
7. **ISN por estado**: el impuesto sobre nóminas del ejercicio, un renglón por estado y mes (en Oaxaca, por
   bimestre). La **base** es la suma de percepciones (gravadas y exentas) de los recibos vigentes con fecha de pago en el
   periodo, sin PTU, prima de antigüedad, separación, indemnizaciones, jubilaciones ni pensiones. El estado sale de la
   clave de entidad del recibo (ClaveEntFed); si el recibo no la trae, del código postal del lugar de expedición (el
   chip **recibos por código postal** dice cuántos). El **ISN calculado** usa la tasa del estado (Sinaloa, la del tramo
   que corresponde a la base) y **Vence** es el día límite de pago. Captura el **ISN pagado** y la **fecha de pago** y
   da clic en ✓; 🗑 borra la captura. La diferencia en rojo es ISN pagado de menos, y la fecha en rojo, un pago
   después del vencimiento. El chip **Tasa sin verificar** avisa que la tasa del estado todavía no se ha validado
   contra su ley de hacienda. Lo capturado lo usa el riesgo fiscal (reglas C07 y C08).

Con **Excel** descargas todo el visor.

**Datos del SAT.** Los botones **Traer del SAT** (con el logo del SAT) abren el captcha del visor de nómina del patrón;
escribe el texto y da clic en **Traer del SAT** (usa la contraseña SAT guardada de la empresa y el ejercicio elegido
arriba). Se traen de una vez el ISR enterado, el Acumulado Anual Total con su árbol, el Detalle mensual y los tres
reportes PDF. Al terminar, el captcha se oculta y el resultado queda en un chip verde (fecha de consulta, ISR enterado,
nómina, retenido, enterado y cuántos reportes PDF llegaron); ciérralo con la ×. En los encabezados con datos del SAT,
el chip **Actualizado por el SAT** da la fecha de corte de la información del visor (su "Última actualización"): lo
timbrado o enterado después de esa fecha todavía no aparece.

**Cómo suma la bóveda.** Las cifras armadas con los recibos de la bóveda siguen las reglas del visor del SAT: las
percepciones con clave que no está en el catálogo del SAT (por ejemplo, 055 "festivo laborado") no se suman, y los
descuentos por **incapacidad** (006) y por **ausencia** (020) se restan como **ajustes de sueldos y salarios**. Por eso
el total de sueldos es menor que la suma de percepciones de los recibos. Si las cifras de la bóveda no se parecen a las
del SAT, revisa primero que no falten semanas de nómina en la bóveda.

### Nómina recibida

Si la empresa **recibe** recibos de nómina (por ejemplo, una persona física asalariada), el visor muestra su nómina
recibida. Si la empresa solo recibe, el visor abre directo en ella. Si también timbra nómina, arriba aparece el
selector **Emitida (patrón)** / **Recibida (trabajador)**.

- Arriba, el RFC, el nombre y la CURP, y las tarjetas de ingresos por sueldos, asimilados (si los hay), exentos, ISR
  retenido, subsidio y neto del ejercicio.
- **Por patrón**: un renglón por cada patrón que le timbró nómina en el año. **Bóveda** abre el **Acumulado Anual por
  Patrón** armado con los recibos recibidos. **SAT** se habilita cuando ese patrón también es empresa en CFDI Manager,
  ya se trajo su visor del SAT y el trabajador aparece ahí; muestra las cifras oficiales del SAT.
- **Detalle mensual**: los conceptos mes por mes. Da clic en un mes para filtrar.
- **Ver recibos**: la lista de recibos con la columna **Patrón**, con el PDF y XML de cada uno.
- **Excel** descarga la nómina recibida en tres hojas: **Detalle mensual**, **Por patrón** y **Recibos**.

## Importar XML

Si tienes XML que no llegaron por la descarga del SAT (por ejemplo, de otro sistema), en **Importaciones**:

![Importación de XML](ayuda/img/importaciones.png)

1. **Elegir archivos**: hasta 500 XML por vez.
2. **Clasificar e importar**. CFDI Manager decide solo si cada XML es emitido o recibido según el RFC.
3. Los contadores dicen cuántos fueron **Correctos**, **Emitidos**, **Recibidos**, **Actualizados** (ya existían),
   **No identificados** (de otro RFC) y **Errores**. La tabla de abajo da el detalle de cada archivo.

Para importar una carpeta completa con subcarpetas usa **Administración de XML** → **Importar XML** → **Importar
carpeta**.

## Exportaciones

Para sacar un Excel de un periodo sin entrar a Administración de XML:

![Exportaciones](ayuda/img/exportaciones.png)

1. **Fecha inicial** y **Fecha final**.
2. **Reporte a generar**: **Emitidos y recibidos**, **Solo CFDI emitidos** o **Solo CFDI recibidos**.
3. **Tipo de CFDI**: todos o uno.
4. **Generar Excel**. Emitidos y recibidos salen en archivos separados, con una hoja de resumen y una por tipo de
   CFDI. Desde el resultado puedes **Enviar por correo**.

## EFOS / EDOS

Revisa si tus proveedores o clientes están en la lista del artículo 69-B del SAT (empresas que facturan operaciones
simuladas).

![EFOS / EDOS](ayuda/img/efos.png)

1. La primera vez, y de vez en cuando para tenerla al día, da clic en **Descargar del SAT** para bajar la lista.
2. CFDI Manager cruza la lista con tus CFDI y muestra el semáforo: **Riesgo alto**, **Riesgo medio**, **Riesgo bajo** o
   **Sin coincidencias**.
3. Las tarjetas separan por situación: **Presunto**, **Definitivo**, **Desvirtuado** y **Sentencia favorable**.
4. La tabla **Proveedores en la lista 69-B** dice qué hacer con cada uno en **Acción requerida**. Con 🔍 ves sus CFDI.

> Un proveedor en situación **Definitivo** es el caso grave: sus CFDI no tienen efectos fiscales. Revísalo con tu
> contador.

### Listas del artículo 69, 69-B Bis y CSD sin efectos

En la misma pantalla, la tarjeta **Listas del SAT: Art. 69, 69-B Bis y CSD sin efectos** baja las listas de contribuyentes **no localizados**,
con **créditos firmes**, **exigibles**, **cancelados** o **condonados**, con **retorno de inversiones** y con
**sentencia por delito fiscal**; los que tienen su **certificado de sello digital (CSD) sin efectos**, con la fecha en que se lo
cancelaron; y la lista del **69-B Bis** (transmisión indebida de pérdidas fiscales).

1. Da clic en **Descargar del SAT**: baja los 10 archivos del SAT (tarda menos de un minuto). Si el portal no
   responde, bájalos tú y súbelos con **Cargar CSV del SAT** (puedes elegir varios a la vez).
2. Si tu empresa está en la lista, aparece un aviso arriba de la tabla: en rojo si está como **no localizada**.
3. La tabla **Proveedores y clientes en la lista del Art. 69** muestra con qué supuestos está cada uno y la fecha de
   su primera publicación. Con 🔍 ves sus CFDI.

> Los que solo tienen créditos **condonados** o **retorno de inversiones** se ocultan, porque ahí aparecen bancos,
> el IMSS o la CFE por créditos de hace años. El botón de la tabla los muestra.

### Lista del artículo 49 Bis

El artículo 49 Bis señala a quienes emitieron **CFDI falsos** (operaciones que no existieron). Sus CFDI no tienen
efectos fiscales, igual que los de un EFOS definitivo. El SAT no publica un archivo: cada caso sale en un oficio del
DOF, así que la lista se captura a mano.

1. En la tarjeta **Lista del Art. 49 Bis (CFDI falsos)** da clic en **Agregar del DOF**.
2. Captura el RFC, el nombre, el número de oficio, la fecha del oficio, la fecha en que surte efectos y la liga al DOF,
   y da clic en **Guardar**. Con ✏️ corriges un renglón y con 🗑️ lo quitas.
3. Los proveedores y clientes que estén en esta lista aparecen en la tabla **Proveedores y clientes en la lista del
   Art. 69** con el supuesto **Art. 49 Bis (CFDI falsos)** en rojo. Si es tu empresa, el aviso de arriba sale en rojo.

> Ya vienen capturados los tres casos publicados en el DOF hasta el 11 de diciembre de 2026.

## Riesgo fiscal

**Riesgo fiscal** califica cada empresa de 0 a 100 en un mes, con un semáforo: **verde** hasta 30, **amarillo** hasta 65
y **rojo** arriba de 65. La calificación junta tres módulos, cada uno de 0 a 100:

- **Riesgo de terceros**: proveedores y clientes en las listas del SAT (69-B, Art. 69, 49 Bis, CSD sin efectos,
  69-B Bis) y la propia empresa en ellas.
- **Comportamiento de facturación**: forma y método de pago, complementos de pago faltantes o tardíos, cancelaciones,
  notas de crédito sin relación y meses sin CFDI en la bóveda.
- **Cumplimiento formal y nómina**: opiniones de cumplimiento del SAT y del IMSS, estatus en el padrón, acuses de
  declaraciones mensuales, anuales y DIOT, ISR de nómina enterado e ISN pagado (lo que capturas en **Visor de nóminas → ISN por estado**).

Cada regla suma puntos a su módulo, y algunas, si son graves, agregan una **penalización crítica** directo a la
calificación. Arriba eliges el **Ejercicio** y el **Mes** (abre en el mes anterior).

**Tablero.** Un renglón por empresa activa con el semáforo y la calificación del mes, cuándo se evaluó, y los
**últimos 12 meses** como puntos de color (vacío = sin evaluar). Arriba, cuántas empresas hay en rojo, amarillo, verde
y sin evaluar. **Evaluar todas** evalúa el mes elegido en todas las empresas en segundo plano: sigue aunque cierres la
página, el chip de arriba dice en qué empresa va y el tablero se actualiza solo. Da clic en una empresa para ver su
detalle.

**Evaluación automática.** Todos los días a las 3:00 de la mañana CFDI Manager evalúa el mes anterior y el actual de
todas las empresas activas. El chip **Automática** dice cuándo es la siguiente y cuándo fue la última. Si el equipo
estaba apagado a esa hora, la evaluación se hace al encenderlo. La primera vez empieza la madrugada siguiente a la
instalación. Las evaluaciones automáticas no ponen usuario.

**Detalle.** La empresa activa, o la que elegiste en el tablero. Arriba, la calificación con su semáforo, el esquema
(devengado, flujo o RESICO, según el régimen) y la penalización crítica, y una tarjeta por módulo con su puntaje, su
peso y lo que aporta. Abajo, por módulo, las reglas que encontraron algo: valor medido, puntos, monto, número de CFDI
y la explicación. Con › ves los CFDI de la regla con su XML y PDF.

- **Evaluar** vuelve a calificar la empresa en el mes. Cada evaluación se guarda; la página muestra la última.
- **Justificar** en un CFDI pide el motivo y lo saca de esa regla en las siguientes evaluaciones (por ejemplo, un
  complemento de pago que sí se envió a tiempo). Sale tachado; con **Justificado** vuelve a contar.
- **Excel** descarga una hoja **Resumen** (módulos y reglas) y una hoja por regla con sus CFDI.

> Una regla que necesita un dato que no está (opinión no cargada o vencida, ISN pagado o ISR enterado sin capturar)
> aparece como **Aviso**, sin puntos: carga o captura el dato para que se califique. Los meses sin CFDI en la bóveda aparecen en la regla **F13**: descárgalos para que las reglas de
> complementos de pago sean exactas.

### Dashboard de riesgo fiscal

**Riesgo fiscal → Dashboard** junta en una pantalla lo que la aplicación ya tiene guardado de la empresa activa para el mes
elegido (sin entrar al SAT ni a SINUBE): totales de CFDI emitidos, recibidos, nóminas y cancelados; la última evaluación
de riesgo con su puntaje, el monto observado y los hallazgos agrupados en **Urgente**, **Relevante** e **Informativo**;
el **Cumplimiento** (opiniones del SAT y del IMSS, padrón, acuses de la declaración mensual y la DIOT del mes, la
balanza de Contabilidad Electrónica de la última consulta y el Buzón tributario); **Recomendaciones** con lo que falta
configurar o revisar (e.firma, CIEC, CSD, opiniones, constancia, buzón, invitaciones, evaluación, listas del SAT), cada
una con liga a su pantalla; la **Conciliación SAT vs bóveda** del cierre de mes; la **Lista negra SAT** (EFOS 69-B,
Art. 69 y 49 Bis) y los **Impuestos** del mes por flujo. **Riesgo fiscal → Evaluación** es la pantalla de calificación.

El panel **Indicadores Económicos** muestra, al cierre del mes elegido, el **Tipo de Cambio DOF** (dólar estadounidense,
dólar canadiense y euro), el **INPC** con la **inflación anual** y los **Salarios Mínimos** (general y Zona Libre de la
Frontera Norte). El servicio descarga los indicadores al arrancar y cada 6 horas (botón ↻ para hacerlo en ese momento).
El dólar estadounidense es el del DOF; el dólar canadiense y el euro son ese dólar por la equivalencia mensual de Banxico
publicada en el DOF (artículo 20 del CFF), los mismos del aviso por correo. El INPC sale de Banxico y requiere un token
gratuito del SIE, que se guarda cifrado desde el botón ⓘ del panel.

**Tasas Efectivas de ISR.** El SAT publica, para 302 actividades de 17 sectores (ejercicios 2016 a 2023), la tasa
efectiva de ISR de los grandes contribuyentes (ISR causado ÷ ingresos acumulables de la declaración anual). La
aplicación trae esa tabla y toma la actividad de la empresa de su Constancia de Situación Fiscal (la de mayor
porcentaje); con el lápiz del panel se puede elegir otra. La tasa de la empresa sale de la declaración anual del
ejercicio anterior al elegido: si en **Empresas → Declaraciones** se carga la declaración completa (no solo el acuse) se
leen el ISR causado y los ingresos acumulables; si no, se capturan en la misma ventana. Si queda por debajo del
parámetro del SAT (del mismo ejercicio o, si aún no se publica, del último publicado) sale en rojo y en
**Recomendaciones**. Cuando el SAT publica tasas nuevas, el panel lo avisa.

### Matriz de riesgo

**Riesgo fiscal → Matriz de riesgo** convierte la última evaluación del mes en pesos. Arriba, el total **en riesgo**
(impuestos más multas), los CFDI y los factores (reglas que encontraron algo), el semáforo, la fecha del último cálculo y
la ventana: 5 años, porque T01 y T10 revisan los CFDI de los 5 años que el SAT puede revisar, y 12 meses en las demás
(el detalle de cada regla sale al pasar el ratón); **Reporte en Excel** baja el detalle de la evaluación y **Recalcular** la vuelve a hacer.

**Indicadores económicos.** En el Dashboard, la Matriz y la Evaluación, entre la empresa y el periodo, una franja con el tipo de
cambio DOF del dólar, el dólar canadiense y el euro, el INPC, la inflación anual y los salarios mínimos general y de la
frontera norte. Son los valores al cierre del mes elegido (al día de hoy si es el mes en curso): con noviembre el tipo de
cambio es el del 30/11 aunque ya haya publicaciones de diciembre. Al pasar el ratón sale la fecha de publicación de cada
valor. Los valores corren como cinta (se detiene con el ratón encima) y la flecha junto a cada uno es el cambio contra
la publicación anterior: roja si subió, verde si bajó (el INPC contra el mes anterior). La franja y el periodo se quedan
fijos arriba al bajar por la página.

- **Riesgo de impuestos**: de los CFDI de proveedores en la 69-B, el 49 Bis o con CSD sin efectos, el 30 % de la base
  como ISR, el 10 % como PTU y su IVA; el IVA de lo que falta pagar de los gastos PPD (sin complemento de pago o con saldo insoluto); el ISR de nómina no enterado y la
  diferencia de ISN.
- **Riesgo de multas** (mínimos del CFF con el Anexo 5 RMF 2026): 55 % del ISR e IVA omitidos (art. 76), $22,300 por
  regla de CFDI sin requisitos (art. 84-IV), $2,050 por declaración mensual o anual no presentada (art. 82-I),
  $14,880 por DIOT no presentada (art. 82-XXVI) y 5 % del monto de las cancelaciones fuera de plazo (art. 82-XLII).
- **Riesgo de auditoría y cancelación de CSD**: factores de revisión profunda (listas del SAT, opinión, padrón,
  factores urgentes, tasa efectiva por debajo del SAT, vigilancia profunda) y supuestos del art. 17-H Bis. Por declaraciones (C04): 2 o más mensuales sin acuse en un mismo
  año, o 3 o más en RESICO de personas físicas; por la anual (C09): sin presentar un mes después de su vencimiento.

La **Distribución** reparte el riesgo en Urgente, Relevante e Informativo, y la **Matriz** lo cruza con el flujo
(emitidos, recibidos, pagos de clientes, pagos a proveedores, nómina y obligaciones). Al dar clic en una celda la tabla
de **Factores** muestra solo esos, con el monto observado, los impuestos, la multa y su fundamento.

## DIOT

Calcula la Declaración Informativa de Operaciones con Terceros del mes con los CFDI recibidos de CFDI Manager y genera
el archivo TXT para la carga batch del SAT. El tipo de tercero y el tipo de operación de cada proveedor salen del
catálogo de proveedores de SINUBE, así que la empresa necesita el acceso a SINUBE capturado (ver [SINUBE](#sinube)).

### Catálogo de proveedores

Da clic en **Actualizar de SINUBE** para traer el catálogo: RFC, razón social, **Tipo de tercero** (04 nacional,
05 extranjero, 15 global) y **Tipo de operación** (02 enajenación de bienes, 03 servicios profesionales, 06 uso o
goce temporal de bienes, 07 y 08 importación, 85 otros, 87 operaciones globales). Arriba se ve cuántos proveedores
hay y cuándo se actualizó; con el buscador encuentras uno por RFC o nombre.

Si un proveedor sale con ⚠, su dato en SINUBE no es un código válido: corrígelo en el catálogo de proveedores de
SINUBE ("Tipo de Tercero y Tipo de operación DIOT") y vuelve a actualizar.

### Calcular DIOT

1. Elige el **Año** y el **Mes** y da clic en **Calcular**. Antes de calcular se vuelve a leer el catálogo de SINUBE,
   para que entren los proveedores nuevos. Si SINUBE no responde, se calcula con la última copia y un aviso amarillo
   lo dice.
2. Las tarjetas dan los totales en pesos enteros, como van al SAT: proveedores, valor de los actos al 16 %, IVA
   acreditable, IVA retenido, tasa 0 %, exentos y no objeto.
3. La tabla trae un renglón por proveedor. Si el tipo de operación tiene ⚠, no venía en el catálogo y se dedujo de
   los conceptos de sus facturas. Con ⓘ ves notas del renglón (por ejemplo, notas de crédito restadas).
4. **Revisiones** lista lo que hay que ver antes de presentar: proveedores sin catálogo, notas de crédito mayores al
   valor del mes, pagos de facturas que no son PPD, proveedores extranjeros, etc.
5. **Descargar TXT** baja el archivo del mes.

Cómo se calcula (base de lo pagado):

| Comprobante | Cuándo entra |
|---|---|
| Factura PUE | En el mes de su fecha de emisión |
| Factura PPD | En el mes en que se paga, según la fecha de pago de su complemento y en proporción a lo pagado |
| Factura PPD sin complemento de pago | Como en SINUBE: en el mes de la póliza de pago que la liga, por el monto de la póliza. Aparece en **Revisiones** para pedir el complemento al proveedor |
| Nota de crédito | En el mes de su emisión; se resta del valor y del IVA del proveedor |
| Conceptos "no objeto de impuesto" | Como actos no objeto |
| Factura sin IVA trasladado | Como actos exentos |

No entran los CFDI cancelados, la nómina ni el IEPS. El ISR retenido tampoco: la DIOT solo lleva IVA.

### Conciliar con SINUBE

Compara la DIOT que arma SINUBE con sus pólizas (Contabilidad → Declaraciones → DIOT → **Generación de DIOT**) contra
la que se calcula con los CFDI, proveedor por proveedor. Elige el **Año** y el **Mes** y da clic en **Conciliar**.
Marca **Incluir movimientos anteriores no aplicados** para sumar, como en SINUBE, los movimientos de pólizas de los
11 meses anteriores que aún no se aplican.

De SINUBE entran los movimientos aplicados al mes y los no aplicados de pólizas del mes; las pólizas canceladas no
cuentan. Cada proveedor queda en uno de estos estados:

| Estado | Qué significa |
|---|---|
| Cuadra | Actos al 16 %, tasa 0 %, exentos e IVA retenido iguales (diferencia de hasta $1) |
| Diferencia | Está en los dos lados pero algún importe no coincide |
| Solo SINUBE | Tiene pólizas con DIOT pero no hay CFDI que entren al mes |
| Solo CFDI | Tiene CFDI del mes pero ninguna póliza con DIOT en SINUBE |

El valor de los CFDI se compara neto de notas de crédito. La columna **Otras dif.** muestra solo las diferencias de
tasa 0 % (T0), exentos (Ex) e IVA retenido (Ret). Da clic en un proveedor para ver SINUBE contra CFDI por concepto,
sus pólizas (aplicada, mes de aplicación, descripción, importes) y lo que suman sus CFDI.

Debajo de cada póliza aparecen los CFDI que liga en SINUBE, con lo que pasa con cada uno en CFDI Manager:

| Causa | Qué significa |
|---|---|
| Entra al mes | Ya se sumó (PUE del mes, factura pagada en el mes, PPD sin complemento pagada con una póliza del mes o nota de crédito del mes) |
| XML no está en la bóveda | Hay que descargarlo del SAT o importarlo. Si está en los metadatos del SAT se ven emisor, fecha y monto; si tampoco está ahí, descarga los metadatos del mes en que se emitió para saber si está cancelado |
| Cancelado (sin XML) | Los metadatos del SAT lo tienen cancelado (con la fecha): el SAT ya no entrega su XML y no debe ir en la DIOT; hay que quitarlo de la póliza en SINUBE |
| PPD sin complemento de pago | No hay complemento de pago con fecha en el mes y la póliza no es un pago del mes |
| PPD pagada en otro mes | El complemento trae otra fecha de pago (se ve cuál) |
| PUE de otro mes | La factura cuenta en su mes de emisión, no en el del pago |
| CFDI cancelado | El SAT lo tiene cancelado |

Bajo el nombre del proveedor se ven las dos causas más frecuentes. El Excel trae además la hoja **CFDI de pólizas**. El reloj de arena marca movimientos que en SINUBE
siguen sin aplicar. **Exportar a Excel** descarga el resumen por proveedor y la hoja de pólizas.

### Generar TXT

Elige el **Año** y el **Mes** y da clic en **Generar TXT**: calcula (con el catálogo al día), descarga
`DIOT_<RFC>_<AAAAMM>.txt` y muestra su contenido. Si ya calculaste ese mes en **Calcular DIOT**, el archivo se ve de
inmediato.

> Revisa las **Revisiones** con tu contador antes de subir el archivo al portal del SAT. De los proveedores extranjeros
> se toman de SINUBE su número de identificación fiscal, nombre y país de residencia; si falta alguno, aparece en
> Revisiones.

## SINUBE

Si tu empresa usa SINUBE para la contabilidad, CFDI Manager le envía las facturas y concilia lo que tiene cada uno.
El administrador enciende **La empresa usa SINUBE** y captura el acceso en **Empresas** → **Herramientas SINUBE** (**Probar acceso** y
**Guardar**). Ahí también están las series alternas, el nombre de los XML, el ZIP renombrado y el historial de envíos.

### Importación a SINUBE

1. Elige la pestaña: **Facturas de clientes**, **Facturas de proveedores** o **Clientes sin folio**.
2. Elige el **Periodo**.
3. **Revisar en SINUBE**: compara con lo que SINUBE ya tiene. Las tarjetas dicen cuántos **Ya en SINUBE**, cuántos
   **Por subir** y cuáles tienen el folio ocupado.
4. **Importar a SINUBE**. Al terminar, la tabla de resultados dice qué se insertó, qué ya existía y qué tuvo error.

El envío sigue aunque cambies de pantalla, de pestaña o de empresa, o cierres la app; solo se corta con **Detener** o si se
reinicia el servidor. Para ver cómo va, elige la misma empresa y vuelve a esta pantalla. El resultado se conserva hasta
que revisas o importas de nuevo en esa pestaña, o hasta que se reinicia el servidor. Si el envío se cortó, vuelve a
importar: lo que SINUBE ya aceptó se omite. Proveedores puede ir al mismo tiempo que clientes; clientes, sin folio y
azulejeras de una misma empresa van de uno en uno.

Si un folio ya existe en SINUBE con otra factura, en **Empresas** → **Herramientas SINUBE** → **Series alternas cuando el folio ya existe**
se indica qué serie usar en su lugar.

**Facturas que la empresa se emite a sí misma.** No se suben en **Facturas de proveedores**; solo los traslados propios.

**Recibos de nómina.** En **Facturas de proveedores** se suben: en **Tipos de comprobante** está la casilla
**Nómina** (marcada de inicio). En **Facturas de clientes** no se suben; la tarjeta **Nómina (no se sube)** dice
cuántos hay en el periodo.

### Subida automática de Grupo BH

En **Herramientas** → **Grupo BH** (solo Administrador) se programa la subida de las siete empresas del grupo:

1. Enciende **Clientes** y **Proveedores** en las empresas que se van a subir.
2. Elige la **Hora**, el **Periodo** y, si quieres recibir el reporte, los correos en **Enviar reporte a**.
3. Da clic en **Revisar faltantes** para ver cuánto falta; no sube nada.
4. Enciende el interruptor de arriba. Al lado del correo aparece la **Próxima** carga. Todo se guarda al cambiarlo.

**Subir ahora** hace la carga al momento, aunque el interruptor esté apagado. Si el servidor estaba apagado a la hora
elegida, la carga empieza cuando vuelve a encender. Si alguien está subiendo a mano la misma empresa, espera hasta 30
minutos a que termine.

El **Reporte** muestra por empresa, lado y mes cuántos había por subir y cuántos se subieron. En **Por revisar** quedan:

| Resultado | Qué pasó |
|---|---|
| ERROR, INVALIDO, IEPS | SINUBE lo rechazó o el XML no pasó la validación; el mensaje dice por qué. Se intenta de nuevo en la siguiente carga |
| EXISTE | SINUBE dice que ya lo tiene. En proveedores puede ser otro comprobante con el mismo folio |
| FOLIO | Otro comprobante ocupa ese folio y no hay serie alterna libre |
| SIN UUID | Está marcado como ya en SINUBE, pero SINUBE no lo tiene con su UUID |
| BORRADO | Se subió y alguien lo borró en SINUBE. No se vuelve a subir solo: hazlo en **Importación a SINUBE** |

### Conciliación SINUBE

Cruza por UUID lo que tiene el SAT, los XML de CFDI Manager y lo registrado en SINUBE:

1. Elige **Proveedores** o **Clientes**, el **Año** y el **Mes**, y da clic en **Carga y analiza**.
2. Las tarjetas filtran la tabla: **Conciliados**, **Faltan en SINUBE**, **No están en el SAT**, **Falta XML en
   bóveda**, **Estatus distinto**, **Sin póliza** y **Mes distinto**.
3. Con **Descargar XML faltantes** bajas del SAT los que no están en CFDI Manager.
4. **Excel** o **Enviar por correo** para compartir el resultado.

## Contabilidad Electrónica (Anexo 24)

En el menú **SAT** → **Contabilidad Electrónica. Anexo 24** generas los XML que se envían al SAT con la contabilidad que
la empresa lleva en SINUBE (usa el mismo acceso a SINUBE que la Importación). Cada opción del submenú abre su XML:

| Opción | Archivo | Opciones |
|---|---|---|
| **Consulta** | Lo que el SAT ya recibió, contra el calendario | Consultar por **Desde**, **Periodo**, **Rango** o **Folio**; **Catálogo** y **Balanza** en los pendientes |
| **Cuentas** | Catálogo de cuentas (`…CT`) | **Nivel máximo** de cuentas |
| **Balanza de Comprobación** | Balanza (`…BN` normal o `…BC` complementaria) | **Nivel máximo**; **Complementaria** pide la **Fecha de modificación**. El mes **13** es la balanza de cierre |
| **Pólizas** | Pólizas del periodo (`…PL`) | **Tipo de solicitud** con su **Número de orden** (AF, FC) o **Número de trámite** (DE, CO) |
| **Auxiliar de cuentas** | Auxiliar (`…XC`) | Igual que pólizas |
| **Envío** | Todo lo generado, de cualquier periodo, hasta que se descarta | **Enviar al SAT** con la e.firma de la empresa; **Sellar con la e.firma** opcional. **Portal del SAT** abre la aplicación del SAT |

1. Elige **Año** y **Mes** y las opciones de ese XML. Al abrir, el periodo es el que se envía este mes (en diciembre,
   octubre) y el **Nivel máximo** es 2.
2. **Generar**. La tarjeta dice cuántos registros, el debe y el haber, y si el XML es **válido contra el XSD del SAT**.
   Si SINUBE tiene cuentas sin **Agrupador SAT**, la lista aparece arriba: corrígelas en SINUBE y vuelve a generar.
3. **ZIP** baja el archivo con el nombre que pide el SAT (por ejemplo `AAL090714841202610BN.zip`); **XML** baja el XML.

   ![Balanza de comprobación generada](ayuda/img/contabilidad-balanza.png)

4. En **Consulta** (primera opción del submenú) eliges cómo consultar: **Desde** un año, un **Periodo** (mes y año), un **Rango** de periodos o un
   **Folio**, y das **Consultar SAT**. **Desde** trae lo que el SAT ya tiene de la empresa y lo cruza con el
   calendario: por mes, el **vencimiento**, el estado del **catálogo** y de la **balanza** (Aceptado, Recibido, Rechazado,
   **Falta** o Por vencer), el folio y la fecha de recepción. Arriba dice el **último periodo vencido** y cuántos faltan;
   **Solo pendientes** deja los que faltan; clic en **Periodo** o **Vence** ordena la tabla (otro clic invierte el orden). El catálogo solo se envía cuando cambia: en un mes sin envío
   propio dice **Vigente** con el periodo del último catálogo aceptado. El catálogo y la balanza tienen cada uno su columna
   **Archivos** con tres botones que bajan el archivo del SAT con el nombre que le da el SAT: rojo, acuse de recepción
   (`AR_folio.pdf`); verde, acuse de aceptación, o guinda si fue rechazo (`APA_folio.pdf`); morado, sello digital
   (`SelloDigital_folio.xml`). El detalle aparece al pasar el mouse. **PDF** y
   **Excel** bajan el reporte de acuses de lo que está en pantalla (No., período, motivo, tipo de documento, tipo de
   envío, archivo, folio, fecha de recepción y estatus), como el **Ver en PDF** y **Exportar Excel** del SAT. En cada
   periodo, aunque ya esté aceptado, **Catálogo** y **Balanza** generan cada uno su archivo y lo dejan marcado en **Envío**; la palomita
   verde indica que ya está ahí. Si la balanza normal ya está en el SAT, **Balanza** genera la complementaria (con fecha de modificación de hoy), y **Catálogo**
   sirve para volver a mandarlo cuando cambia. El cierre solo tiene **Balanza**.

   ![Consulta de envíos al SAT](ayuda/img/contabilidad-consulta.png)

   En modo oscuro la tarjeta cambia a gris con detalles dorados, como el portal del SAT:

   ![Consulta en modo oscuro](ayuda/img/contabilidad-consulta-oscuro.png)

   Plazos (RMF 2.8.1.6): balanza mensual el día 3 (morales) o 5 (físicas) del segundo mes siguiente; cierre (mes 13) el
   20 de abril (morales) o 22 de mayo (físicas) del año siguiente; sábado o domingo pasa al lunes.
   **Inicio** (a la derecha de la barra, informativo): antes de ese mes no se espera ningún envío, así una empresa nueva
   no aparece con faltantes de cuando no existía. Se toma de la Constancia de Situación Fiscal cargada en Empresas → Datos
   fiscales (o de la fecha del RFC si no hay). En personas físicas, la CSF dice si está **obligada**: sí con
   régimen 612, 606 o 625; si solo tiene regímenes sin contabilidad (RESICO 626, sueldos, dividendos, intereses…), nada
   aparece como faltante. Las que usan Mis cuentas (ingresos hasta 4 millones) también están exentas.
   **Periodo** consulta solo ese mes (el 13 de cierre, con los folios de cierre ya encontrados) y la tabla muestra solo
   ese renglón. **Rango** consulta del mes y año inicial al final (los cierres dentro del rango, con sus folios
   guardados) y la tabla muestra solo esos periodos. **Folio** consulta en el SAT solo ese folio de 22 dígitos y lo muestra con sus botones AR y AP; si
   ya hay una consulta en pantalla, se acomoda en su periodo. Es la forma de ver la balanza de cierre (mes 13), que el SAT
   no deja buscar por mes: un folio de cierre encontrado queda guardado y entra en cada **Consultar SAT**, así el cierre
   deja de salir como faltante.

   ![Consulta de un solo periodo](ayuda/img/contabilidad-periodo.png)

   En la tabla, junto a cada **Aceptado** (catálogo y balanza) están sus acuses **AR** y **AP**. Si el mes tiene
   complementarias, aparecen todas las balanzas enviadas, la normal primero, cada una con su folio, fecha y acuses. En el
   cierre, el catálogo dice **No se envía**.
5. **Envío** muestra todo lo generado (Cuentas, Balanza, Pólizas, Auxiliar o desde Consulta), el periodo más reciente
   arriba; queda guardado aunque cambies de pantalla o cierres la sesión, hasta que lo quitas con **Descartar**. Lo ya
   enviado muestra su folio y no se puede volver a marcar. Marca los ZIP válidos y **Enviar al SAT** (pide confirmar: es una declaración ante el SAT). Usa la
   e.firma de **Accesos SAT**. Cada archivo muestra si el SAT lo recibió, el **folio** y la fecha de recepción, y el
   botón **Acuse** baja el acuse de recepción. El ZIP enviado y el acuse se guardan en
   `Storage\ContabilidadElectronica\{RFC}\{AAAAMM}`. La balanza normal no se envía si el SAT ya tiene una del periodo
   (envía una complementaria) y la complementaria no se envía sin la normal.

   ![Envío al SAT](ayuda/img/contabilidad-envio.png)

   Antes de enviar pide confirmar con la lista de archivos:

   ![Confirmación del envío](ayuda/img/contabilidad-envio-confirmar.png)

6. El SAT revisa el archivo después y deja el acuse de aceptación o rechazo en su portal (Consulta de acuses).

La balanza se muestra abajo con filtro por nivel y búsqueda.

## XML Azulejeras (Clientes)

Utilería para las empresas que facturan en mostrador al público en general: cambia la serie y el nombre del cliente de
esas facturas según la sucursal, para subirlas a SINUBE. Solo aparece en las empresas que la tienen configurada.

1. Elige el periodo (**Desde** y **Hasta**) y da clic en **Analizar**.
2. Marca las series a convertir y da clic en **Generar XML Azulejeras**.
3. En **Importación a SINUBE**, **Revisar en SINUBE** y después **Subir a SINUBE**. La subida sigue aunque cambies de
   pantalla o cierres la app; al volver ves el avance o, una sola vez, el resultado.

## Problemas frecuentes

| Problema | Qué hacer |
|---|---|
| "No se pudo conectar al servidor" | Revisa la red y la dirección en **Configuración…** → **Probar** |
| "Usuario o contraseña incorrectos" | Revisa mayúsculas; tras 5 intentos espera 15 minutos o pide al administrador que te desbloquee |
| "No tienes empresas asignadas" | El administrador debe asignarte empresas en **Usuarios** |
| No se enciende la descarga automática | La empresa necesita e.firma en **Empresas** → **Accesos SAT** |
| Los importes se ven cortados | Aleja la vista con <kbd>Ctrl</kbd> + rueda del mouse o <kbd>Ctrl</kbd> <kbd>-</kbd> |
| No aparecen los avisos de Windows | Revisa que **No molestar** esté apagado en Configuración de Windows → Sistema → Notificaciones |
| Sigue apareciendo el logo o el ícono anterior | En el navegador recarga con <kbd>Ctrl</kbd> + <kbd>F5</kbd>. En Windows, si el acceso directo conserva el ícono viejo después de actualizar, cierra sesión de Windows y vuelve a entrar |
