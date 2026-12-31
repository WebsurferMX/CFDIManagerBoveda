# Registro de cambios

Lo nuevo de CFDI Manager, de lo más reciente a lo más antiguo. La versión que tienes instalada aparece en el menú
del usuario → **Acerca de**.

## 31 de diciembre de 2026

### Grupo BH: subida automática a SINUBE

- **Herramientas** tiene la pestaña **Grupo BH**: sube a SINUBE, a la hora que elijas, lo que falta de las siete empresas
  del grupo. Se enciende por empresa, por separado para clientes y proveedores.
- **Revisar faltantes** dice cuánto falta sin subir nada; **Subir ahora** lo sube al momento.
- Cada carga deja su reporte en pantalla y en Excel, y lo manda por correo a quien indiques.

### Empresas: indicadores que filtran

- En **Empresas**, clic en un indicador (**Activas**, **e.firma vigente**, **e.firma por vencer**, **Sin e.firma o
  vencida**, **Con opinión SAT**) deja solo esas empresas en la lista, en **Periodo de trabajo** y en **Descarga SAT**.
  Otro clic, o clic en **Empresas**, las muestra todas.

### Retenciones con CIEC

- En **Descargas SAT**, la pestaña **Con CIEC** tiene **Documento**: elige **Retenciones e Información de Pagos** para
  buscarlas y descargarlas del portal del SAT, emitidas o recibidas. Sirve también cuando la descarga con e.firma no
  responde.

### Retenciones en Administración de XML

- La pestaña **Retenciones** tiene casillas para marcar, se ordena por cualquier columna y permite elegir las
  **Columnas**.
- **Enviar CFDI** también manda retenciones: el PDF y el XML, un correo por receptor.
- El correo de **Enviar CFDI** muestra el nombre y el RFC del **receptor**, en retenciones y en los demás CFDI.
- **Enviar CFDI** tiene **Todos en un solo correo**: manda juntos los comprobantes de varios receptores a los correos que
  escribas. Abajo se ve cuántos CFDI van en cuántos correos.
- Los ZIP de XML y PDF llevan solo las marcadas; sin marcas, todas las del filtro.

## 30 de diciembre de 2026

### Retenciones e Información de Pagos

- En **Descargas SAT**, **Documento** permite pedir **Retenciones e Información de Pagos** con la e.firma, emitidas o
  recibidas, en XML o metadatos.
- La **descarga automática** las pide una vez al día, las del ejercicio en curso. Las de ejercicios anteriores se piden
  a mano en **Descargas SAT**.
- **Administración de XML** tiene la pestaña **Retenciones**, con su XML y el detalle del complemento.
- Tienen **PDF**, uno por uno o todas en un ZIP.
- La opción nueva **Retenciones** del menú las consulta por ejercicio y clave, con los totales de ISR e IVA retenidos.
- También se pueden importar a mano en **Importaciones**. No se suman a los totales de los CFDI, la DIOT ni el IVA.

### Administración de XML

- **Exportar a Excel** es ahora un menú de **Herramientas** con el **Resumen General** y todos los reportes: un clic
  descarga el que elijas. Sustituye a la lista **Nvo. reporte de**. **Enviar por correo** tiene los mismos
  reportes, también el Resumen General.
- Las pestañas sin comprobantes ya no se muestran. El resumen de abajo sigue mostrando los totales por tipo.

### e.firma por correo

- En **Empresas** → **General**, la ficha Certificados digitales tiene el botón **Correo**: envía el `.cer` y el `.key`
  en un ZIP, sin la contraseña. Los destinatarios se escriben cada vez.

## 29 de diciembre de 2026

### Importación a SINUBE y XML Azulejeras abren limpias

- El resultado de un envío terminado se muestra una sola vez. Al volver a entrar, la pantalla abre sin él; si el envío
  sigue en curso, ves su avance como antes.
- Al terminar, el aviso dice cuántos se insertaron y cuántos quedaron con error, y se quita con la **X**.

## 22 de diciembre de 2026

### Cortes de conexión con el SAT

- Cuando el portal del SAT corta la conexión, CFDI Manager vuelve a intentarlo solo (hasta 3 veces) antes de avisar.
- Si aun así no responde, el aviso dice "El portal del SAT no respondió; intenta de nuevo en unos minutos." en lugar
  de un texto técnico en inglés.

## 19 de diciembre de 2026

### Total a pagar de las declaraciones

- En **Declaraciones mensuales y anual**, la columna **A pagar** muestra ahora el importe total de la línea de captura
  del acuse. Antes tomaba solo el primer impuesto de la declaración o quedaba vacía.
- Si la declaración no tiene nada que pagar (todo en cero o a favor), aparece $0.00.
- Los acuses que ya estaban cargados se corrigieron; no hace falta volver a subirlos.

### Actualizaciones de la app de escritorio

- La app de escritorio busca ahora sus actualizaciones en un sitio nuevo, separado del código del programa. No hay que
  hacer nada: esta versión se instala sola como siempre y las siguientes llegan del sitio nuevo.
- El instalador para una PC nueva está en
  [CFDIManager-Descargas](https://github.com/WebsurferMX/CFDIManager-Descargas/releases/latest).

## 18 de diciembre de 2026

### Indicadores económicos en la intranet

- Cada descarga de indicadores (dólar, dólar canadiense y euro del DOF, INPC, inflación y salarios mínimos) se publica
  también en la lista **Indicadores** de la intranet de SharePoint, que alimenta su tarjeta y su cinta.
- La conexión se configura en **Riesgo fiscal** → **Dashboard** → ⓘ de Indicadores económicos → **Publicar en la
  intranet (SharePoint)**, y ahí se ve si el último envío salió bien o con qué error.

## 17 de diciembre de 2026

### Aviso de tipo de cambio

- Si el aviso automático está apagado, la tarjeta de **Herramientas** → **Correo del sistema** lo advierte en amarillo.
- La tarjeta tiene ahora su color verde y ya no se confunde con **Correo de prueba**.

## 16 de diciembre de 2026

### Envíos a SINUBE en segundo plano

- La importación de clientes, proveedores y clientes sin folio, y la subida de **XML Azulejeras**, siguen aunque cambies de
  pantalla, de pestaña o de empresa, o cierres la app. Al volver ves el avance o el resultado.
- Proveedores puede enviarse al mismo tiempo que clientes. Clientes, sin folio y azulejeras de una misma empresa van de
  uno en uno.

### Aviso de tipo de cambio por correo

- En cuanto el DOF publica los tipos de cambio del día, los usuarios activos con correo reciben el del dólar americano, el
  dólar canadiense y el euro. Se apaga en **Herramientas** → **Correo del sistema**.
- Ahí mismo se agregan destinatarios que no son usuarios, y **Enviar ahora** lo manda cuando haga falta.

### Indicadores económicos

- El euro y el dólar canadiense de **Riesgo fiscal** son ahora los que aplican para efectos fiscales: el dólar del DOF por
  la equivalencia mensual de Banxico. Coinciden con el aviso por correo, también en los meses anteriores.

### Qué empresas usan SINUBE y NominaX

- La lista de **Empresas** tiene un interruptor **SINUBE** y otro **NominaX** por empresa; también están en **Herramientas
  SINUBE** y **Acceso NOMINAX**. Las que ya tenían acceso o datos quedan encendidas.
- En una empresa apagada, CFDI Manager no consulta ni envía nada a ese sistema. El acceso guardado se conserva.
- **Analizar** solo muestra las empresas que usan SINUBE.

### Administrar XML

- Ya no se queda sin responder al ocultar los detalles.
- La búsqueda y los filtros consultan sin congelar la pantalla; si escribes rápido, queda el resultado de lo último.

### Sincronización de la carpeta de XML

- Termina más rápido y carga menos el servidor.

### XML Azulejeras

- **Revisar en SINUBE** reconoce los complementos de pago que ya están en SINUBE, aunque se hayan subido con otra serie y
  folio. Ya no los intenta subir de nuevo.

## 15 de diciembre de 2026

### Constancia y opiniones en Empresas

- En **Empresas** → **General**, la constancia y las opiniones se ven en su ficha aunque el navegador esté configurado
  para descargar los PDF.
- El PDF de la constancia se guarda, se descarga y se envía por correo con el nombre `Csf_RFC.pdf`.
- El botón **SAT** de la constancia y de la opinión aparece también en las empresas con e.firma y sin CIEC.
- Una empresa sin e.firma se guarda sin pedir el `.cer` aunque el navegador llene la contraseña de la llave.

### Listas de empresas

- **Empresas**, **Periodo de trabajo** y **Descarga SAT** abren la lista en la empresa activa, con el nombre en amarillo, y
  la siguen cuando la cambias arriba.

### Importación a SINUBE

- En proveedores ya no se sube un CFDI cuyo emisor es la propia empresa, aunque también sea la receptora: queda como
  inválido con el motivo. Los traslados propios se siguen subiendo.
- **Administrar XML** → **Recibidos** incluye las facturas, notas y pagos que la empresa se emitió a sí misma.
- La columna **Bóveda** de la revisión cuenta los traslados propios, igual que la columna **XML**.

### Aviso de facturas a la propia empresa

- **Resumen** avisa cuando una de tus empresas se emitió una factura, nota o pago a sí misma. El aviso se quita al
  cancelarse el CFDI o con **Revisada**.

### Bitácora de movimientos

- Nueva opción **Bitácora** (solo Administrador): qué usuario hizo cada movimiento, cuándo, desde qué equipo y con qué
  empresa. Incluye lo que se sube a SINUBE y al SAT, los correos, los archivos descargados, los cambios y los inicios de
  sesión. Se filtra y se exporta a Excel. Empieza a registrar desde esta versión.

## 12 de diciembre de 2026

### Contabilidad Electrónica (Anexo 24)

- Nuevo menú **SAT**, debajo de XML Azulejeras, que reúne Contabilidad Electrónica, Buzón tributario, EFOS / EDOS, DIOT
  y Riesgo fiscal.
- **SAT** → **Contabilidad Electrónica. Anexo 24** con **Cuentas**, **Balanza de Comprobación**,
  **Pólizas** y **Auxiliar de cuentas**: genera los XML 1.3 del SAT con la contabilidad de la empresa en SINUBE.
- Cada XML se revisa contra los esquemas del SAT y se descarga en **ZIP** con el nombre que pide el portal del SAT.
- Balanza normal o complementaria, y la de cierre (mes 13); pólizas y auxiliar con tipo de solicitud y número de orden
  o de trámite.
- **Envío** → **Enviar al SAT**: manda los ZIP del periodo al portal de Contabilidad Electrónica del SAT con la e.firma
  de la empresa (con o sin sello) y baja el acuse de recepción con su folio.
- **Envío** → **Consultar SAT**: lo que el SAT ya recibió, mes por mes, contra el calendario de vencimientos: qué falta
  hasta el último periodo vencido, acuses de recepción y de aceptación en PDF, y **Generar** para preparar lo pendiente.

### Listas de empresas

- La columna **#** muestra el **número de la empresa**, que se conserva al ordenar o buscar (también en los PDF y Excel
  de la lista).
- Los buscadores de empresas aceptan el número, o varios separados por coma (`42, 78, 94`), además del RFC y el nombre.
- Clic en **#**, **RFC** o **Empresa** ordena la lista. Aplica en Empresas, Periodo de trabajo, Descarga SAT,
  Herramientas → Descarga SAT y el selector de empresa de arriba.

### Certificado de Sello Digital en Accesos SAT

- En **Empresas** → **Accesos SAT**, debajo de la contraseña del SAT, la tarjeta **Certificado de Sello Digital (CSD)**:
  carga el `.cer`, el `.key` y la contraseña, muestra el **vencimiento** y con **Descargar** baja un ZIP con los dos
  archivos.

## 11 de diciembre de 2026

### Riesgo fiscal

- Nueva opción **Riesgo fiscal**: califica cada empresa de 0 a 100 en un mes con semáforo verde, amarillo o rojo, con
  las listas del SAT de sus proveedores y clientes, su facturación y su cumplimiento (opiniones, acuses, ISR de nómina
  e ISN).
- **Tablero** con todas las empresas y su tendencia de 12 meses; **Detalle** con cada regla, sus CFDI (XML y PDF),
  **Justificar** para sacar un CFDI de una regla y **Excel** con una hoja por regla.
- Se evalúa sola cada madrugada (mes anterior y actual de todas las empresas activas); **Evaluar todas** corre en
  segundo plano. Está en el menú debajo de **Buzón Tributario**.
- Si falta la opinión de cumplimiento, el ISN pagado o el ISR enterado, la regla sale como **Aviso** sin puntos.

### Descarga SAT

- Una solicitud cuyo paquete ya venció en el SAT queda **Vencida** y la descarga automática vuelve a pedir ese periodo;
  antes se quedaba en Terminada y se intentaba descargar en cada ciclo.

### ISN por estado en el Visor de nóminas

- El **Visor de nóminas** tiene la pestaña **ISN por estado**: base, tasa, ISN calculado y fecha de vencimiento por
  estado y mes, con la captura del **ISN pagado** y su **fecha de pago**.

### Lista del artículo 69 en EFOS / EDOS

- **EFOS / EDOS** tiene la tarjeta **Lista del Art. 69 del SAT** con **Descargar del SAT** y **Cargar CSV del SAT**:
  no localizados, créditos firmes, exigibles, cancelados y condonados, retorno de inversiones y sentencias.
- Si tu empresa está en la lista aparece un aviso (en rojo si está como no localizada).
- La tabla **Proveedores y clientes en la lista del Art. 69** muestra los supuestos de cada uno con su fecha de
  primera publicación, y sus CFDI con 🔍. Los que solo tienen condonaciones o retorno de inversiones se muestran con
  un botón.

### CSD sin efectos y 69-B Bis

- **Descargar del SAT** también baja la lista de contribuyentes con **certificado de sello digital (CSD) sin efectos**
  (con la fecha de cancelación) y la del **69-B Bis** (pérdidas fiscales). Salen en la misma tabla de proveedores y clientes.

### Lista del artículo 49 Bis (CFDI falsos)

- **EFOS / EDOS** tiene la tarjeta **Lista del Art. 49 Bis (CFDI falsos)** para capturar los contribuyentes que el SAT
  publica en el DOF (no hay archivo para descargar). Ya trae los tres casos publicados hasta hoy.
- Los proveedores y clientes que estén en ella salen en la tabla del Art. 69 con el supuesto en rojo.

## 10 de diciembre de 2026

### Trabajadores y Salario Diario en los recibos de nómina

- **Administración de XML** tiene el submenú **Nómina** con **Trabajadores**, **Visor de nómina** y **Cierre de mes**.
- **Trabajadores** importa el reporte **Datos Generales del Empleado** de NominaX (CSV) y muestra el catálogo con
  Salario Diario y Salario Integrado.
- El PDF del recibo de nómina muestra el **Salario Diario**; el reporte general agrega las columnas **SalarioDiario**
  y **OrigenSalarioDiario** en la hoja Nomina. Sin catálogo se calcula con los sueldos entre los días pagados.
- En el recibo, los datos del periodo quedan en dos columnas (etiqueta y valor) y ya no aparece el **Salario Base
  Cotización**: muestra **Salario Diario** y **Salario Diario Integrado**.
- **Trabajadores** descarga el catálogo directo de NominaX con el botón **Descargar de NominaX**, con tu cuenta
  guardada (contraseña cifrada) en la pestaña nueva **Empresas → Acceso NOMINAX**, que tiene **Probar acceso**.
  Busca la empresa en todas las páginas de NominaX por su nombre corto o razón social, sin el régimen capital, y si
  tiene su versión **[ASIMILADOS]**, baja las dos.
- **Trabajadores** ahora tiene dos opciones: **Descarga** (lo que había) y **Consulta**, una ficha de solo lectura
  por trabajador con todos los datos del reporte de NominaX (personales, domicilio, laborales y salarios), flechas
  para recorrerlos y búsqueda por número, nombre, RFC o CURP.
- El recibo de nómina lleva los colores de CFDI Manager (encabezados en azul marino con línea verde) y, arriba
  de la razón social, el logo con la leyenda **Generado por: CFDI Manager**.

## 9 de diciembre de 2026

### Migración de una instalación propia al servidor

- **Herramientas → Migración** (solo Administrador): **Generar paquete** junta las empresas que elijas de una
  instalación propia, con sus CFDI, XML, metadatos, SINUBE, e.firma, contraseñas guardadas y los usuarios que las
  usan, en un ZIP protegido con contraseña.
- En el servidor, **Importar el paquete** primero lo **revisa** sin cambiar nada: qué empresas son nuevas y cuáles se
  combinan con una que ya existe (mismo RFC), cuántos CFDI se agregan y con qué nombre y rol entra cada usuario.
- No reemplaza nada: a una empresa que ya existe solo le agrega lo que le falta. Todo entra en un solo paso; si algo
  falla, no queda nada a medias. El Administrador del cliente entra como Supervisor de sus empresas.

## 8 de diciembre de 2026

### Opinión de cumplimiento IMSS desde el Buzón IMSS

- En Empresas → General, la ficha **Opinión de cumplimiento IMSS** tiene el botón **IMSS**: baja una opinión nueva
  del Buzón IMSS con la e.firma de Accesos SAT, sin cargar el PDF a mano.
- En Empresas → **Descarga SAT** hay una casilla nueva, **Opinión IMSS**, y su columna: baja la opinión del IMSS
  de varias empresas a la vez junto con la del SAT y la constancia. Viene desmarcada porque es lenta y cada descarga
  queda en el historial del Buzón IMSS.
- En esa pestaña ya no aparecen los botones **Guardar cambios** y **Cancelar**, que ahí no hacían nada.
- La lista de **Descarga SAT** lleva los logos del SAT y del IMSS en sus columnas, un icono en cada opinión
  (palomita si es positiva, alto si es negativa) y botones **PDF** y **Excel** para bajarla como se ve.
- La columna **Constancia** muestra primero el estatus en el padrón que trae la constancia (ACTIVO,
  SUSPENDIDO…) y luego la fecha, como las opiniones. También sale en el PDF y el Excel.
- La lista de **Empresas** también tiene botones **PDF** y **Excel** junto al buscador.
- Las listas de **Empresas** y **Descarga SAT** son más compactas: caben más empresas sin desplazar. Muestran solo la
  razón social, en una línea, y se ordenan por ella. En **Descarga SAT** un clic en **RFC** o **Empresa** ordena la
  lista (otro clic, al revés), como en Empresas.
- En **Empresas** y **Descarga SAT** los indicadores, las pestañas y la búsqueda quedan fijos: solo se desplaza la
  lista, que ocupa el alto que queda de la ventana.
- Los botones principales de toda la app (Guardar, Aplicar, Descargar en N empresas, Nueva empresa…) y los verdes
  de descarga llevan ahora un degradado de color.

### Nómina en las facturas de proveedores de SINUBE

- **Importación a SINUBE**, facturas de proveedores: los recibos de nómina ahora sí se suben. Hay una casilla nueva,
  **Nómina**, en Tipos de comprobante (marcada de inicio). En clientes la nómina sigue sin subirse.

### Visor de nóminas: nómina recibida

- El **Visor de nóminas** ahora muestra también la nómina que **recibe** la empresa, por ejemplo una persona física
  asalariada: ingresos, exentos, ISR retenido, subsidio y neto, por patrón y por mes, con el Acumulado Anual por
  Patrón. Si el patrón también es empresa en CFDI Manager y ya se trajo su visor del SAT, el botón **SAT** muestra
  sus cifras oficiales.
- Si la empresa emite y recibe nómina, elige arriba **Emitida (patrón)** o **Recibida (trabajador)**.
- El botón **Excel** de la nómina recibida baja su detalle mensual, el resumen por patrón y los recibos.

### La e.firma como la ventana de certificado de Windows

- En Empresas → General, la ficha de la e.firma se ve como la ventana **Certificado** de Windows, con sus pestañas
  General, Detalles y Ruta de certificación. **Instalar certificado...** descarga el `.cer`.
- El botón **Descargar e.firma** de la ficha Certificados digitales descarga el `.cer` y el `.key` juntos en un ZIP (sin la contraseña).

### Empresa activa

- Al volver a abrir la lista de **Empresa activa** aparece en la empresa seleccionada, no al principio.
- La empresa activa se marca en amarillo en la lista.
- En Empresas, al abrir una empresa para modificarla pasa a ser la empresa activa del encabezado.

### Versión de la web

- **Acerca de** (menú del usuario) muestra la versión de CFDI Manager, la misma de la app de escritorio, con su
  etiqueta de estabilidad: **Estable**, **Candidata**, **Beta** o **Alfa**, en forma corta (por ejemplo 0.1.19a1 = 0.1.19
  alfa 1; con el mouse encima se ve la completa, 0.1.19-alpha.1).

## 7 de diciembre de 2026

### Descarga SAT de varias empresas a la vez

- Nueva pestaña **Descarga SAT** en Empresas: marca las empresas y baja del SAT la opinión de cumplimiento, la
  constancia de situación fiscal o las dos, una empresa tras otra, sin captcha. Cada renglón muestra el acceso
  (e.firma o CIEC), la opinión y la constancia guardadas (clic para verlas) y el resultado de la descarga.

## 6 de diciembre de 2026

### Mensaje, copia y firma de los correos con formato

- En Configuración → Correo, **Pie de los correos** cambia por **Mensaje, copia y firma**: el mensaje y la firma se
  escriben con formato e imágenes (el logotipo de la firma, pegado con Ctrl+V) y la copia (CC) se agrega sola en cada
  envío. La ventana de envío también usa el editor con formato y muestra la firma debajo del mensaje.

### Enviar la constancia y las opiniones por correo

- Botón **Correo** en las fichas de Empresas → General: manda por correo la constancia o las opiniones de
  cumplimiento: cada ficha manda su propio documento, con el sentido y la fecha de emisión en el cuerpo. Recuerda los
  destinatarios de cada empresa.

### Constancia y opinión sin captcha con la e.firma

- El botón **SAT** de la constancia y de la opinión de cumplimiento (Empresas → General) entra al portal del SAT con
  la e.firma guardada en Accesos SAT, sin captcha. Antes usaba SAT Móvil, que el SAT tiene fuera de servicio. Si la
  empresa no tiene e.firma, se sigue intentando con SAT Móvil; el botón **Captcha** funciona igual que antes.

### Calendario nuevo en todas las fechas

- El ícono del calendario va dentro del campo, en azul, y abre un calendario propio en español: flechas para cambiar
  de mes, clic en el título para elegir mes y año, el día de hoy marcado, y botones **Hoy** y **Borrar**. Se cierra con
  clic afuera o con Esc. La fecha se sigue pudiendo escribir a mano (dd/mm/aaaa).
### Constancia de situación fiscal con captcha

- Vuelve a funcionar **Con captcha** en Empresas → General, que marcaba "El SAT abrió la constancia pero no entregó
  el PDF" (el SAT respondía "NO SE PUDO GENERAR EL ACUSE - ECOE3"). Ahora la constancia se genera como en el portal,
  desde **Reimprime tus acuses del RFC** con el botón **Generar Constancia**. Probado con personas físicas y morales.
- **Opinión de cumplimiento con Captcha** baja el PDF del portal del SAT (antes entraba pero no lo entregaba).
- Empresas → General: cuatro tarjetas de la misma altura con degradado de su color: **Certificados digitales**, **Constancia de situación fiscal**, **Opinión de cumplimiento SAT** y **Opinión de cumplimiento IMSS** (con su sentido, fecha de emisión y folio). Las declaraciones se ven en su pestaña.

### Declaraciones: acuses del SAT

- Dos tarjetas arriba de la pestaña, **Mensuales y anual** y **DIOT**, con cuántos acuses tiene cada una; se ve una
  sección a la vez. Van en el naranja de la pestaña y la elegida se resalta en un tono más oscuro.
- **Mensuales**: vuelve a funcionar la descarga del portal del SAT, que marcaba "El SAT aceptó la contraseña pero no
  abrió el portal de declaraciones".
- **Anual**: en personas físicas ahora se baja el **acuse de recibo**, igual que en morales; antes se bajaba la
  declaración completa. Si ya tenías guardada la declaración, bórrala y vuelve a descargar.
- **DIOT**: la tarjeta de DIOT tiene su propio **Descargar del SAT**. Con la contraseña SAT y el captcha baja los acuses
  del ejercicio del portal nuevo de la DIOT (desde agosto de 2025), sin repetir los que ya tienes.
- Los íconos de Excel, PDF y eliminar van en una sola línea en las tablas de acuses. El Excel de conciliación de la
  DIOT se apaga cuando la bóveda no tiene XML recibidos del mes.

## 5 de diciembre de 2026

### Visor de nóminas: Sueldos, salarios y asimilados

- Pestaña nueva con las cifras del ejercicio como en la declaración anual: indicadores de **Sueldos y salarios** y de
  **Asimilados a salarios** (total de nómina, ISR retenido, ISR enterado y diferencia), viáticos y PTU exentos y
  gravados, y el detalle mes por mes de cada uno con nómina exenta y número de trabajadores.
- El **ISR enterado** se trae del visor de nómina del patrón del SAT con la contraseña SAT de la empresa y el captcha;
  ya no se captura a mano.

### Visor de nóminas: datos y reportes del SAT

- **Traer del SAT** (con el logo del SAT) trae del visor de nómina del patrón el **Acumulado Anual Total**, el árbol
  del **Acumulado anual** y el **Detalle mensual** tal como los presenta el SAT; el resultado queda en un chip y el
  captcha se oculta.
- Los tres reportes PDF del SAT: **Acumulado anual** (vista anual acumulada), **Detalle anual** y **Detalle mensual**,
  con su botón entre las tarjetas del Acumulado Anual Total.
- La pestaña **Detalle mensual** se ve como la del SAT: comprobantes emitidos, conceptos por mes con su signo y
  secciones que se contraen, con botones **PDF** y **Excel**. **Ver el de la bóveda** muestra el armado con los recibos.
- La pestaña **Acumulado** muestra la misma tabla del Detalle mensual del SAT solo con el mes elegido (con **Todo el
  año**, el TOTAL); si el SAT aún no tiene ese mes, lo indica.
- Chip **Actualizado por el SAT** con la fecha de corte de la información del visor del SAT.
- **Trabajadores**: botón **Acumulado anual por patrón** por cada patrón que le timbró nómina al trabajador en el año
  (también de otras empresas de la bóveda), con el acumulado como lo presenta el SAT al trabajador. Su periodo va de
  enero al mes elegido o, con **Todo el año**, al mes de corte del SAT, como el "Enero-Noviembre" del SAT.
- **Trabajadores**: si buscas a alguien sin recibos en el mes elegido, el botón **Ver todo el año** lo muestra.
- Las cifras de la bóveda suman como el SAT: sin percepciones fuera del catálogo (055 festivo laborado) y con
  incapacidad y ausencia como ajustes de sueldos. Verificado contra el Detalle anual del SAT de una empresa, al centavo.
- Colores verdes con degradado en los botones, chips e indicadores del visor; íconos de PDF y Excel con sus colores.

### Resumen fiscal

- Ya no cuenta los CFDI cancelados.
- Si en el periodo hay cancelados, junto a **Facturación neta** aparece **Facturación real** (facturas menos notas de
  crédito, sin cancelados), y lo mismo en compras. **CFDI del periodo** dice cuántos cancelados hubo. Sin cancelados
  se ve una sola tarjeta.

### Vista compacta y con color

- **Pestañas de color con degradado** en todas las pantallas que tienen pestañas (Empresas, Herramientas, Resumen,
  Exportación y Conciliación SINUBE, Administración de XML y las demás).
- **Empresas**: franja fija de indicadores (empresas, activas, e.firma vigente, por vencer o faltante y con opinión del
  SAT); los botones de acciones explican lo que hacen al pasar el mouse.
- **Correo**: el primer indicador muestra el modo de conexión (por ejemplo **Predeterminado** con el logo de
  Microsoft); las tarjetas de valores comunes llevan los colores de Microsoft, Gmail y SSL, y la que está en uso se ve
  encendida.
- **Herramientas**: cada pestaña con su color; la de **Descarga SAT** lleva el logo del SAT y la descarga pausada se
  indica con una etiqueta.
- **EFOS / EDOS**, **Usuarios**, **Exportaciones**, **XML Azulejeras**, **DIOT**, **Importación de XML** e
  **Importación a SINUBE**: indicadores compactos, etiquetas de color y tarjetas con encabezado de color. Las
  explicaciones pasan al ícono ⓘ junto al título.
- **Visor de nóminas** abre en el mes actual.
- Todos los indicadores de una fila tienen la misma altura.

## 4 de diciembre de 2026

### Empresas e Importación a SINUBE

- **Empresas**: vista más compacta; la lista muestra la e.firma con su vencimiento y las pestañas de la empresa usan fichas.
- La configuración de SINUBE (acceso, series alternas, nombre de los XML, ZIP renombrado e historial) pasa a
  **Empresas → Herramientas SINUBE**.
- **Importación a SINUBE**: tres pestañas de color (Facturas de clientes, Facturas de proveedores y Clientes sin folio)
  y encabezado con la empresa y su destino en SINUBE.
- **CFDI emitidos y recibidos**: vista más compacta, con la empresa activa en el encabezado, filtros y tabla más
  bajos y un color por pantalla (azul ingresos, verde azulado egresos). El UUID se ve completo, la fecha de la última
  validación SAT aparece al pasar el mouse por el estado y los botones de acciones tienen color.
- **Descarga XML SAT**: vista compacta con pestañas de color (e.firma y CIEC), el resultado de Probar certificados
  en etiquetas de color y las acciones de cada solicitud como botones de color.

### Proyección de IVA

- Ya no cuenta los CFDI cancelados.
- El saldo a favor de los meses anteriores se resta del IVA del periodo, y se muestra la fecha límite de pago (17
  del mes siguiente).
- Nueva tarjeta **Pendientes**: el IVA de las facturas PPD que siguen sin cobrarse o sin pagarse.
- Nueva tabla **IVA por mes** de enero a la fecha, con el saldo a favor que pasa de un mes a otro y un campo para el
  saldo a favor al 1 de enero.

## 3 de diciembre de 2026

### Constancia y opinión con captcha

- **Empresas → General → Archivos SAT**: si el SAT Móvil no funciona, la constancia (**CSF con captcha**) y la
  opinión de cumplimiento (**Con captcha**) se bajan del portal del SAT con la CIEC y el captcha. Cuando el SAT Móvil
  falla, el captcha se abre solo.
- El texto del captcha se escribe en mayúsculas automáticamente.

### Respaldo y restauración (app de escritorio)

- **Herramientas → Respaldo**: nueva **Contraseña del respaldo**. Con ella, el respaldo lleva también las contraseñas
  guardadas (CIEC, SINUBE, correo, e.firma), protegidas.
- **Restaurar un respaldo en esta PC**: eliges la carpeta, el respaldo y su contraseña; se reemplazan la base y los
  archivos, se ajustan las rutas de los XML y CFDI Manager se reinicia solo. Sirve para pasar la información a una PC
  nueva.
- El respaldo diario ahora también corre en la app de escritorio mientras está abierta o en la bandeja.

### DIOT

- Las facturas PPD sin complemento de pago entran como en SINUBE: en el mes de la póliza de pago que las liga, por
  el monto de la póliza. Salen en **Revisiones** como "PPD sin complemento", para pedir el complemento al proveedor.
- **Conciliar con SINUBE**: los CFDI de cada póliza muestran el UUID completo. Si el XML no está en la bóveda, se
  busca en los metadatos del SAT: si está cancelado aparece como **Cancelado (sin XML)** con su fecha de cancelación,
  porque ya no se puede descargar.
- **Conciliar con SINUBE**: el monto de cada CFDI de la póliza ya no sale al doble (SINUBE lo liga en el cargo y en el
  abono), y las notas del proveedor se leen en el tema oscuro.

### App de escritorio

- La instalación propia ya crea la base aunque el usuario de Windows lleve acento (por ejemplo, Hernández). La carpeta
  de datos no puede llevar acentos ni ñ.

## 2 de diciembre de 2026

### Menú

- Nuevo orden del menú, con líneas que separan los bloques.
- Opción nueva **DIOT**: **Catálogo de proveedores** (se trae de SINUBE), **Calcular DIOT** con los CFDI recibidos y
  **Generar TXT** para la carga batch del SAT. El catálogo se vuelve a leer de SINUBE antes de cada cálculo. Ver el
  manual, sección DIOT.
- **DIOT → Conciliar con SINUBE**: compara por proveedor la DIOT de las pólizas de SINUBE (Generación de DIOT) contra
  la de los CFDI, con el detalle de pólizas y exportación a Excel. Cada póliza muestra sus CFDI y por qué entran o no al
  mes (XML que falta, PPD sin complemento, PUE de otro mes…).

### Descargas SAT

- Ya se puede pedir el año en curso completo: si la fecha final es futura, la solicitud se manda hasta el momento
  actual (el SAT rechaza fechas futuras) y el mensaje de la solicitud lo indica.

### Administración de XML

- **Reporte anual**: nueva opción en **Nvo. reporte de** que junta todo el año elegido (emitidos o recibidos), sin
  importar los meses marcados. Trae un resumen anual (indicadores, gráfico mes por mes, totales por tipo de CFDI, por
  trimestre y los 10 principales clientes o proveedores), el análisis de enero a diciembre con totales, promedio,
  máximo y mínimo, el neto de cada cliente o proveedor por mes y el detalle de los CFDI.

### Empresas

- Pestaña nueva **Periodo de trabajo**: el mismo panel de Herramientas para fijar el mes con el que abren las
  pantallas a varias empresas a la vez (sigue también en Herramientas).
- Las pestañas tienen cada una su color.
- Para modificar una empresa, da clic en su RFC o en su razón social.
- Clic en la cápsula de **Opinión** abre el PDF de la última opinión de cumplimiento SAT.
- En **Acciones**, botones nuevos para consultar la Constancia de Situación Fiscal y para descargarla (con la CIEC
  se baja la vigente del SAT). Los botones de Acciones ahora tienen color.

## 1 de diciembre de 2026

### Periodo de trabajo por empresa

- Cada empresa tiene su propio **periodo de trabajo** (automático o un mes fijo). Las pantallas abren en el de la
  empresa activa y se mueven al cambiar de empresa.
- Se cambia en **Empresas** → **General** para una empresa, o en **Herramientas** → **Periodo de trabajo** para varias a
  la vez: marcas las empresas y das **Aplicar**. La lista muestra el periodo de cada una con un color por mes.
- El mes fijo que estaba puesto para toda la app pasó a cada empresa.

### Administración de XML

- **PDF de nómina**: los recibos de nómina se generan con su propio formato (datos del trabajador, periodo de pago,
  percepciones y deducciones lado a lado, total pagado, sellos y QR) en **Generar PDF**, la vista previa,
  **Descargar PDF (ZIP)** y **Enviar CFDI**.

### Usuarios

- La tarea **Empresas** ya se puede asignar a los usuarios **Contador** y **Consulta** (grupo Configuración en
  Configuración → Usuarios). Pueden editar sus empresas asignadas y dar de alta nuevas, que se les asignan solas. Al
  escribir el RFC se avisa si la empresa ya está registrada. Llega desmarcada: márcala a quien la necesite.

## 30 de noviembre de 2026

### Imagen nueva

- **Logo nuevo** de CFDI Manager (la carpeta con el sello verde) en el menú, el inicio de sesión, **Acerca de**, la
  pestaña del navegador y los correos que envía la aplicación.
- **Ícono nuevo** de la app de escritorio (versión 0.1.5): en el acceso directo, la ventana y junto al reloj.
- El menú usa el **azul marino del logo**; cada opción tiene un **ícono de color** y la opción en la que estás se marca
  con una línea verde.
- **Tema oscuro más suave**: el fondo ya no es casi negro y el menú es más tenue.

### Administración de XML

- Nueva herramienta **Resumen General**: eliges las empresas y genera un Excel con una hoja por empresa (con su RFC como nombre) con la cantidad,
  subtotal y total de ingresos, nómina, egresos, traslados y pagos del periodo elegido, emitidos y recibidos.

### Correcciones

- **Verificar CIEC**, opinión de cumplimiento y constancia: cuando el SAT Móvil está caído, el aviso ahora dice que es
  una falla del SAT y no de la CIEC, en lugar de mostrar solo un número de error. La CIEC no se marca como incorrecta.
  Mientras tanto se puede validar con captcha en **Accesos SAT** → **Validar contraseña**; al regresar a la lista de
  empresas, la columna CIEC ya muestra el resultado.
- **Importación a SINUBE**, facturas de proveedores: los recibos de nómina recibidos se cuentan como **Nómina (no se
  sube)**, igual que en clientes, en lugar de "Tipo no marcado".

## 26 de noviembre de 2026

### Menú del usuario

- Nuevas opciones en el menú de tu nombre (arriba a la derecha): **Ayuda** (este manual), **Registro de cambios**
  (esta página) y **Acerca de**, que muestra la versión de la aplicación.
- El botón **Salir** de la barra superior se quitó: para terminar tu sesión usa **Cerrar sesión** en el mismo menú.
- El círculo con tus iniciales ya no se deforma en pantallas pequeñas.

### Administración de XML

- En las pestañas de **Nómina** hay una columna nueva, **Fecha de pago**, entre la fecha de emisión y la de timbrado.

### Correcciones

- **Resumen**: los importes de las tarjetas ya no se cortan en laptops; la letra se ajusta sola al espacio.
- **Visor de nóminas**: la ficha de cada trabajador ya no queda tapada por el menú.
- **Importaciones**: el título ya se ve con el tema claro.
- **Manual de usuario** con imágenes, en el menú de tu nombre → **Ayuda**.
- **Manual técnico** para el Administrador, en el menú de tu nombre → **Manual técnico**: cómo está hecho el sistema,
  cómo se publica y la bitácora de todos los cambios.

### CFDI Manager para Windows (app de escritorio)

CFDI Manager ya se puede instalar como programa de Windows. Se usa de dos formas:

- **Conectado al servidor** de la oficina: la información sigue en el servidor.
- **Instalación propia**: el programa guarda tus empresas, XML y e.firmas en tu propia PC.

Lo que cambia respecto al navegador:

- **Guardar como**: los Excel, PDF y ZIP preguntan dónde guardarlos y recuerdan la última carpeta.
- **Localizar en carpeta** abre el Explorador de tu PC con el XML marcado.
- **Imagen del resumen**: se copia directo para pegarla en el correo o en WhatsApp.
- **Avisos de Windows** cuando termina un archivo y un ícono junto al reloj. Al cerrar la ventana, CFDI Manager sigue
  trabajando ahí (por ejemplo, con la descarga del SAT); para cerrarlo del todo usa **Salir** en ese ícono.
- **Se actualiza solo**: cuando hay una versión nueva se instala al salir. También puedes buscarla con clic derecho en
  el ícono → **Buscar actualizaciones**.
- **Pantallas pequeñas**: en laptops la vista se ajusta sola para que quepan los importes. Puedes acercarla o alejarla
  con <kbd>Ctrl</kbd> + rueda del mouse y el programa recuerda tu ajuste.
