# Contabilidad Electrónica (Anexo 24) con los datos de SINUBE

Pantalla **SAT → Contabilidad Electrónica** (`/contabilidad-electronica`, secciones `/cuentas`, `/balanza`, `/polizas`,
`/auxiliar`): genera los XML de Contabilidad Electrónica 1.3 del SAT con la contabilidad que la empresa lleva en SINUBE.

Código: `Services\Sinube\ContabilidadElectronica\ContabilidadElectronicaService.cs` (lectura de SINUBE y saldos),
`XmlContabilidad.cs` (XML, validación y ZIP), `Esquemas\*.xsd` (XSD oficiales del SAT, incrustados),
`Components\Pages\ContabilidadElectronica.razor`.

## Cómo lo hace SINUBE (análisis del 12/12/2026)

Fuente: JavaScript público del portal (`https://sinube.app/sifec/<permutación>.cache.html`, GWT; permutación analizada
`A99F3A84961159AA3F55AD6CF68D7900`). Ventana **Contabilidad SAT** ("Contabilidad Electrónica SAT Versión 1.3"), que solo
indica dónde generar cada XML:

| XML | Dónde en SINUBE | Función del portal | Nombre del archivo |
|---|---|---|---|
| Catálogo de cuentas | Catálogo de cuentas → Otros → Generar XML formato SAT | `ank` (llamada desde `clk`) | `RFC+AAAA+MM+CT.xml` |
| Balanza de comprobación | Consultas → Balanza de comprobación → Opción: Formato SAT | `Jmk` (desde `$$j`) | `RFC+AAAA+MM+B+TipoEnvio.xml` (BN / BC) |
| Pólizas | Consultas → Libro diario de pólizas → Opción: XML con formato SAT | `Qnk` (desde `Qok`) | `RFC+AAAA+MM+PL.xml` |
| Auxiliar de cuentas | Consultas → Auxiliar de cuentas → Opción: XML con formato SAT | `omk` (desde `msj`) | `RFC+AAAA+MM+XC.xml` |

Hallazgos:

- **Los XML se arman en el navegador** concatenando texto; los datos vienen de los reportes ya cargados en pantalla
  (balanza, libro diario, auxiliar), no de un servicio que genere el XML.
- **Sellado opcional en el servidor**: si en la pantalla se elige un valor (combo de certificado), el XML se arma con
  `Sello=""` y se manda al RPC `ContaSAT_SellaReporte(empresa, sucursal, valor, xml, tipo 1..4)`; si no, se descarga tal cual
  (`uSr`/`eXr`). El sello no es obligatorio en el XSD; el portal del SAT firma el envío con la e.firma.
- **SINUBE no envía al SAT**: no hay código de envío; el usuario sube el archivo en el portal de Contabilidad Electrónica.
  CFDI Manager sí lo envía (ver *Envío al SAT*).
- Formatos: importes `##0.00;-##0.00`, tipo de cambio de cheque `##0.00000`, fechas `yyyy-MM-dd`, escapes XML propios
  (`$Xr`: `"` `&` `<` `>` salto de línea `'`). En pólizas, al final, toda `|` se cambia por `-`.
- RFC: la clave de empresa de SINUBE hasta el primer `-`.
- **NumCta** con la máscara de la empresa (`AWr`/`zWr`): parámetros `CtaNivel1..7` (dígitos por nivel) y `CtaSeparador`
  de `DbParametro` ("Opciones"); p. ej. `111000010001` → `1110-0001-0001`. **SubCtaDe** = cuenta padre (`DWr`).
- **Catálogo**: cuentas hasta el nivel elegido (combo, 7 por omisión), ordenadas; CodAgrup = `agrupadorSAT`, Desc =
  `descripcion`, Nivel = `nivel`, **Natur = A** si el tipo-subtipo de la cuenta tiene `naturaleza` verdadera en
  `DbTiposCuenta`, si no D. Se detiene en la primera cuenta sin agrupador: "La cuenta … no tiene asignado el Agrupador SAT".
- **Pólizas**: NumUnIdenPol = tipo y número de póliza; Concepto cortado a 300; por renglón: CompNal / CompNalOtr / CompExt
  según el tipo de comprobante (0, 1, otro) y Cheque / Transferencia / OtrMetodoPago según el movimiento de banco (1, 2,
  otro; método `3` si falta). TipoSolicitud AF/FC (pide número de orden) o DE/CO (pide número de trámite).
- **Auxiliar**: una Cuenta con SaldoIni/SaldoFin y su DetalleAux (fecha, póliza, concepto, debe, haber).

## Datos en SINUBE (getpost, solo lectura)

Mismo protocolo que la [Conciliación SINUBE](Conciliacion_SINUBE_vs_SAT.md). Solo filtros de igualdad (`mesPoliza = 202610`;
`>=`/`IN` dan error). Las columnas regresan en el orden del SELECT.

| Entidad | Campos usados |
|---|---|
| `DbCuentas` | `cuenta`, `descripcion`, `nivel`, `tipoCuenta`, `subTipoCuenta`, `agrupadorSAT`, `aceptaMov` |
| `DbTiposCuenta` | `tipoCuenta`, `subTipoCuenta`, `naturaleza` (verdadero = acreedora) |
| `DbParametro` | `CtaNivel1..7`, `CtaSeparador` |
| `DbPoliza` | `tipoPoliza` (puede traer espacios: "VEA "), `numPoliza`, `fecha`, `descripcionPoliza`, `cancelada`; filtro `mesPoliza` |
| `DbPolizaDet` | `renglon`, `cuenta`, `cuentas` (la cuenta y sus padres: "117000030003,11700003,1170"), `descripcion`, `cargo`, `abono`, `cancelada` |
| `DbPolizaDetComprobantes` | por renglón: `tipoFacturaSAT`, `uuid`, `rfc`, `monto`, `moneda`, `tipCamb`, `serieCfdCbb`, `folioCfdCbb`, `numFactExtr`, `taxIDFacExtr` |
| `DbPolizaBanco` | por renglón: `tipoMovimientoBanco`, `numCheque`, `bancoOrigen(Extranjero)`, `cuentaOrigen`, `bancoDestino(Extranjero)`, `cuentaDestino`, `fecha`, `beneficiario`, `rfc`, `monto`, `moneda`, `tipCamb`, `otroMetodoPagoSat` |
| `DbSaldoCtbEjercicioS` | `ejercicio`, `cerrado` (por sucursal) |
| `DbSaldoCtbCuentaS` | `cuenta`, `ejercicio`, `saldo`: **saldo final** del ejercicio cerrado, con el signo de la naturaleza (acreedoras en positivo) |

## Saldos de la balanza y del auxiliar

La balanza del portal se calcula en su servidor; aquí: saldo inicial = `DbSaldoCtbCuentaS` del último ejercicio cerrado
\+ pólizas de los meses siguientes (incluido el 13) hasta el mes anterior; debe y haber del mes; saldo final según la
naturaleza (deudora: inicial + debe − haber; acreedora: inicial − debe + haber). Se suman todas las sucursales y se omiten
renglones cancelados. Cada renglón suma a su cuenta y a sus padres (`DbPolizaDet.cuentas`).

Comprobado (AAL090714841): saldo 2024 + pólizas de 2025 de la cuenta 1110 = saldo 2025 guardado; la balanza del mes 13
de 2025 da exactamente el saldo final guardado de las 242 cuentas, con las de resultados en cero.

## Pruebas con datos reales (12/12/2026)

| Empresa / periodo | Resultado |
|---|---|
| AAL090714841 oct-2026 | Balanza 359 cuentas, pólizas 3,239 (3,463 CFDI, 176 transferencias), auxiliar 185 cuentas; debe = haber = 74,285,887.08 en los tres; válidos contra el XSD. Catálogo: 61 cuentas sin agrupador (1171…) |
| BTM141125TA7 oct-2026 | Balanza 954 cuentas, pólizas 2,624 (5,917 CFDI), 171,694,463.16; válidos. Catálogo: 3 cuentas sin agrupador |
| CIC230515PV6, FCA1005219Q7 oct-2026 | Catálogo 301 y 245 cuentas, válidos |

SINUBE limita las peticiones (HTTP 429): `SinubeDatosService` lo reintenta y los meses se leen de 2 en 2.

## Envío al SAT (análisis del 12/12/2026 con la e.firma de CAM251127SG5)

Es todo HTTP; se programó en `PortalSatDocumentos.Contabilidad.cs` (`EnviarContabilidadAsync`) y
`DescargaArchivosSatService.EnviarContabilidadAsync` (e.firma de Accesos SAT).

1. **Entrada**: `wwwmat …/lanzador.jsf?url=/operacion/42150/envia-tu-contabilidad-electronica&tipoLogeo=c`, login SAML de
   login.siat con e.firma (igual que el Buzón) y el iframe `https://ceportalenvioprod.clouda.sat.gob.mx` (ASP.NET MVC).
2. Aviso "Contribuyente Amparado": su formulario a `/Envio/RedirecAmparados` solo lo da por leído.
3. Pantalla de envío: `__RequestVerificationToken`, `hfRfc`, `hfEsHidrocarburo` y "¿Desea sellar su información?" (No por omisión).
4. Balanza: `/Envio/ValidateBalanzaPrevia/` (BN; `true` = ya hay normal → error) o
   `/Envio/ValidateBalanzaPreviaFolioComplementario/` (BC; `false` = falta la normal → error), con `Rfc`, `Periodo` (ISO,
   medianoche de México) y `NombreArchivo` sin extensión.
5. `/Envio/PrepareMetadata` {blocksCount, fileName, fileSize} → `true`; `/Envio/UploadBlock/{n}` multipart `Slice` en
   bloques de 1 MB (JSON error / isLastBlock / message).
6. `/Envio/ReceiveGenericDocument/`: `CadenaOriginal`, `Certificado` (si se sella), `ConFirma`, `IsCanceled`,
   `NoCertificado`, `NombreArchivo` (.zip), `Periodo` (`01/MM/AAAA`; mes 13 = `15/03/AAAA`), `RFC`, `Sello`,
   `TipoDocumento` (CT 1, BN/BC 2, PL 3, XF 4, XC 5), `TipoEnvio` (BN 1, BC 2, otros 0), `TipoDocumentoPoliza`
   (7 envío mensual; AF 1, DE 2, CO 3, FC 4), `EsHidrocarburo` → `Status 1`, `VersionDocumento`, `XmlPath`,
   `CadenaOriginalDocumento`.
7. Sello opcional: RSA-SHA256 de los bytes de `atob(CadenaOriginalDocumento)` con la llave de la e.firma (`FielSat.FirmarSha256`).
8. `/Envio/SaveReceiveGenericDocument/` con lo mismo más `VersionDocumento`, `XmlPath` y `Sello` → `Status 1`, `Folio`,
   `FechaRecepcion`.
9. Acuse de recepción: `GET /ConsultaAcuses/VerAcuseRecepcion?folio=X&desdeSL=1`. También existen
   `VerAcuseProcesamiento`, `VerXML`, `/Session/Estado` y el encabezado `REQUIRES_AUTH` cuando la sesión venció.

**Consulta de lo enviado** (mismo sitio, `/ConsultaAcuses`): `POST /ConsultaAcuses/BuscaAcuses/` con JSON
`{EsPorFolio:false, EsPorCriterios:true, NoFolio:0, MesInicio:"1", MesFin:"12", Anio, IdTipoArchivo:"0", IdTipoEnvio:null,
IdEstatus:"0", IdTipoPoliza:"0", …descripciones, PaginaActual}` regresa HTML: grid `#dAcuses` con celdas `acPeriodo`,
`acMotivo`, `acTipoArch`, `acTipoEnvio`, `acNombreArchivo`, `acFolio`, `acFecha` (dd/MM/yyyy HH:mm:ss), `acEstatus`
(Recibido / Aceptado / Rechazado) y combo `#ddlPagina` si hay más páginas. **El SAT pagina de 20 en 20 sin orden fijo**: con enero–diciembre, IAR021007FX3
2025 (37 registros) repetía renglones entre páginas y otros no salían en ninguna; por eso se consulta **mes por mes**
(`MesInicio = MesFin`). El mes 13 no se puede pedir (HTTP 500): el
cierre solo aparece si el SAT lo incluye en enero–diciembre (sin confirmar; CAM251127SG5 no tiene cierres enviados).
Acuses: `VerAcuseRecepcion` / `VerAcuseProcesamiento` solo envuelven en un iframe el PDF de
`/ConsultaAcuses/AR_{folio}?folio=…&tipoAcuse=1` (recepción) y `/ConsultaAcuses/APA_{folio}?folio=…&tipoAcuse=2`
(aceptación o rechazo); el envío baja el AR directo. Prueba 12/12 con CAM251127SG5: 10 acuses de 2026 (CT y BN de junio
a octubre, todos aceptados); `CalendarioContabilidad` da octubre 2026 como último vencido (03/12/2026).

Calendario (`CalendarioContabilidad`, RMF 2.8.1.6): balanza mensual día 3 (morales, RFC de 12) o 5 (físicas) del
segundo mes posterior; cierre 20/04 o 22/05 del año siguiente; catálogo con la primera balanza y al modificarse;
sábado/domingo al lunes, sin festivos. Inicio (`InicioOperacionesContabilidad`): fecha capturada (`Storage\ContabilidadElectronica\{RFC}\inicio.json`), si no la
"Fecha inicio de operaciones" de la CSF (`ConstanciaFiscalService`, "27 DE NOVIEMBRE DE 2025") y si no la del RFC.

Diagnóstico en `Storage\Diagnostico\SatContabilidad\{RFC}` (`contabilidad-4..7`). Probado hasta la pantalla de
envío; **no se ha hecho un envío real** (es una declaración): falta la primera prueba con autorización del usuario.

## Diferencias con el portal

- Concepto de transacción y de auxiliar cortados a 200 (el XSD lo pide; el portal corta a 300).
- `MetPagoPol` con dos dígitos (el portal pone `3` cuando falta).
- Se reportan todas las cuentas sin agrupador, no solo la primera.
- Se valida contra los XSD del SAT antes de descargar y el ZIP lleva el nombre que pide el portal del SAT.
- El XML no lleva sello propio; al enviar se puede sellar con la e.firma (el SAT arma la cadena original).
