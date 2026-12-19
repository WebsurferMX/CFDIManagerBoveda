<p align="center">
  <img src="CFDIManager.Web/wwwroot/img/logo-cfdi-manager.png" alt="CFDI Manager" width="420">
</p>

# CFDI Manager

Bóveda y administración de CFDI para despachos y empresas en México: descarga los comprobantes del SAT, los guarda
organizados por RFC y ayuda con el cumplimiento fiscal (declaraciones, DIOT, listas negras, riesgo fiscal).

## Qué incluye

- **Descargas del SAT**: descarga automática por horarios y manual de CFDI emitidos y recibidos.
- **Administración de XML**: consulta, estado SAT, marcas, PDF, exportaciones e importación de XML.
- **Resumen fiscal**: ingresos, egresos, proyección de IVA y dashboard.
- **Declaraciones**: acuses mensuales, anuales y DIOT; opinión de cumplimiento.
- **DIOT**: catálogo de proveedores, cálculo, conciliación con SINUBE y TXT para el SAT.
- **EFOS / EDOS**: listas del artículo 69, 69-B, 69-B Bis, CSD sin efectos y 49 Bis.
- **Riesgo fiscal**: dashboard, matriz de riesgo e indicadores económicos.
- **Nómina**: trabajadores y visor de recibos de nómina.
- **Buzón Tributario**: comunicados e invitaciones del SAT.
- **SINUBE y NominaX**: importación y conciliación.
- **Sistema**: empresas, usuarios y permisos, bitácora, correo, respaldo y restauración.

## Tecnología

- .NET 10: Blazor Server con MudBlazor 9 y Bootstrap/Tabler, ASP.NET Core Identity
- PostgreSQL (Npgsql)
- App de Windows: WPF + WebView2, con instalador y actualizaciones por Velopack
- QuestPDF, ClosedXML, MailKit, PdfPig, QRCoder, HtmlAgilityPack y Markdig

## Estructura

| Carpeta | Contenido |
|---|---|
| `CFDIManager.Web` | La aplicación: pantallas en `Components`, lógica en `Services`, manuales en `Ayuda` |
| `CFDIParser` | Lector de XML de CFDI, modelos y acceso a PostgreSQL (`PostgreSqlRepository.<tema>.cs`) |
| `CFDIManager.Escritorio` | App de Windows (modo Servidor o modo Local con PostgreSQL portátil) |
| `herramientas` | Scripts para instalar y actualizar el servicio, publicar la app de escritorio y generar capturas |
| `Documentacion` | Guías técnicas e historial del proyecto |

La solución es `CFDIManager.slnx`.

## Formas de instalación

| Instalación | Cómo corre |
|---|---|
| **Servidor** | Servicio de Windows `CFDIManager`, puerto 5000 |
| **Escritorio, modo Servidor** | La app de Windows abre la web de un servidor |
| **Escritorio, modo Local** | La app de Windows corre la web y un PostgreSQL portátil en la misma PC |

Para actualizar el servidor:

```powershell
pwsh -File .\herramientas\Actualizar-Servicio.ps1
```

Las contraseñas y la clave maestra van en `appsettings.Production.json` del servidor, que no está en el repositorio.
Tampoco se suben la carpeta `Storage` (XML, e.firmas, acuses) ni los respaldos.

## Documentación

| Documento | Contenido |
|---|---|
| [Manual de usuario](CFDIManager.Web/Ayuda/Manual.md) | Uso de cada pantalla |
| [Manual técnico](CFDIManager.Web/Ayuda/ManualTecnico.md) | Componentes, base de datos, seguridad y publicación |
| [Registro de cambios](CFDIManager.Web/Ayuda/Novedades.md) | Novedades para usuarios |
| [Historial](Documentacion/Historial_CFDIManagerBoveda.md) | Historia del proyecto y bitácora de cambios |
| [Publicar como servicio](Documentacion/Guia_Publicacion_Servicio.md) | Instalar y actualizar el servicio de Windows |
| [App de escritorio](Documentacion/Guia_Escritorio.md) | Publicar versiones, instalar, modo Servidor y modo Local |
| [Conciliación SINUBE vs SAT](Documentacion/Conciliacion_SINUBE_vs_SAT.md) | Conciliación, XML faltantes y cierre de mes |
| [Importación de XML a SINUBE](Documentacion/Proceso_Importacion_XML_SINUBE.md) | Reglas para subir XML de clientes y proveedores |
| [Contabilidad electrónica SINUBE](Documentacion/Contabilidad_Electronica_SINUBE.md) | Contabilidad electrónica |
| [Riesgo fiscal, fase 1](Documentacion/Plan_Riesgo_Fiscal_Fase1.md) | Plan del módulo de riesgo fiscal |
