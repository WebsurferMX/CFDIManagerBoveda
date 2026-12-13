# Riesgo fiscal: plan de la Fase 1

Fecha: 11/12/2026. Estado: entregables 1 a 9 hechos.
- 1 y 2: tablas, vista, semillas y preparación de datos, en `PostgreSqlRepository.Riesgo.cs`.
- 3: lista del Art. 69 (más 49 Bis, 69-B Bis y CSD sin efectos), en `Lista69Service` y la página EFOS.
- 4: motor en `MotorRiesgoService` + `IReglaRiesgo` (web) y `PostgreSqlRepository.RiesgoMotor.cs`. Las reglas se registran solas (Program.cs busca las clases que implementan `IReglaRiesgo`).
- 5: reglas T01 a T14 en `Services/Riesgo/Reglas/Terceros.cs`. T01 coincide con la página EFOS (42 de 42 y 22 de 22 UUID en la empresa 4, dic-2024 y nov-2025).
- 6: reglas F01 a F13 en `Services/Riesgo/Reglas/Facturacion.cs`.

Resultado de la prueba del entregable 3:
- **Lista completa:** 527 mil renglones, que quedan en 505 mil RFC por supuesto. Se descarga y guarda en 28 s.
- **Coincidencias de 3 empresas:** 116, 78 y 220. Quitando las que solo tienen condonación o retorno de inversiones, quedan 11, 54 y 61.
- **No localizados:** Azulejera tiene 14 proveedores en ese supuesto.

Resultado de la prueba del entregable 2 (base de prueba con 3 empresas):
- **ISR retenido:** el de los recibos coincide con el visor de nómina del SAT de enero a octubre 2026, con diferencias de centavos por redondeo. En noviembre y diciembre el visor todavía no tenía los recibos.
- **Clave de estado:** 7 recibos traen `DIF` en lugar de `CMX`.
- **Primera lectura:** tarda unos 13 ms por XML; por ejemplo, 75 s para 4,597 complementos de pago y 1,165 recibos.

## 1. Alcance

La Fase 1 calcula un puntaje de riesgo de 0 a 100 por empresa y mes, con semáforo y la lista de UUID que disparó cada hallazgo. Solo usa datos que ya tenemos o que salen de los XML de la bóveda.

| Módulo | Fase 1 | Motivo |
|---|---|---|
| 1. Conciliación CFDI vs declarado | No | No tenemos la base declarada (solo el acuse con importe a pagar). Fase 2. |
| 2. Riesgo de terceros (69 y 69-B) | **Sí** | `efos_sat` completa; falta cargar la lista del Art. 69. |
| 3. Comportamiento de facturación | **Sí** | Todo sale de `cfdi`, `cfdi_relacionados`, `cfdi_pagos_doctos` y `sat_metadatos`. |
| 4. Tasa efectiva de ISR | No | Necesita el ISR causado declarado y una tabla de tasas por sector. Fase 2. |
| 5. Cumplimiento formal y nómina (incluye ISN) | **Sí** | Opiniones 32-D SAT/IMSS, constancia, acuses, ISR enterado e ISN. |

## 2. Fórmula

```
R_total = min(100, Σ S_i · W'_i + P_crítico)
W'_i    = W_i / Σ W_j  (j = módulos activos)
```

- **S_i** (0 a 100) = `min(100, Σ puntos de las reglas del módulo i)`.
- **Puntos de una regla**, con su valor medido `x`:
  - `x ≤ umbral_min` → 0
  - `x ≥ umbral_max` → `puntos_max`
  - en medio → `puntos_max · (x − umbral_min) / (umbral_max − umbral_min)`
  - si `umbral_min = umbral_max`, es escalón: cualquier `x > umbral_min` da `puntos_max`.
- **P_crítico** = suma de `penalizacion_critica` de las reglas críticas que se dispararon.
- **Semáforo:** Verde `≤ 30`, Amarillo `30 < R ≤ 65`, Rojo `> 65`.
- **Hallazgos justificados:** los UUID que el contador marque como justificados en `riesgo_excepciones` no cuentan en `x`. Siguen apareciendo en el detalle.

### Esquema de tributación por régimen

El régimen se toma de `empresas.regimen_fiscal`. Si está vacío, se usa el `regimen_fiscal_emisor` más frecuente en los emitidos. La persona es moral si el RFC tiene 12 caracteres y física si tiene 13.

| Esquema | Regímenes |
|---|---|
| DEVENGADO | PM: 601, 603, 620, 622, 623, 624 |
| RESICO | 626 (PF y PM; RESICO PM también tributa en flujo) |
| FLUJO | PF: 612, 621, 625, 606, 605 |

### Pesos (tabla `riesgo_pesos`)

| Módulo | FLUJO | RESICO | DEVENGADO | W' Fase 1 FLUJO/RESICO | W' Fase 1 DEVENGADO |
|---|---|---|---|---|---|
| 1 | 0.35 | 0.389 | 0.30 | — | — |
| 2 | 0.25 | 0.278 | 0.25 | 0.4545 | 0.50 |
| 3 | 0.20 | 0.222 | 0.15 | 0.3636 | 0.30 |
| 4 | 0.10 | 0 | 0.20 | — | — |
| 5 | 0.10 | 0.111 | 0.10 | 0.1818 | 0.20 |

En RESICO, el 10% que el documento original deja en 0 (módulo 4) se repartió proporcionalmente entre los otros módulos.

## 3. Esquema de base de datos

Se crea con un método `AsegurarTablasRiesgo()` en `CFDIParser/Services/PostgreSqlRepository.Riesgo.cs`, siguiendo el patrón de los demás `Asegurar*`.

```sql
-- Catálogos del motor ------------------------------------------------------
CREATE TABLE IF NOT EXISTS riesgo_modulos (
    modulo_id   SMALLINT PRIMARY KEY,            -- 1..5
    nombre      VARCHAR(80) NOT NULL,
    activo      BOOLEAN NOT NULL DEFAULT TRUE    -- 1 y 4 en FALSE en la Fase 1
);

CREATE TABLE IF NOT EXISTS riesgo_pesos (
    esquema     VARCHAR(10) NOT NULL,            -- FLUJO | RESICO | DEVENGADO
    modulo_id   SMALLINT NOT NULL REFERENCES riesgo_modulos,
    peso        NUMERIC(6,4) NOT NULL,
    PRIMARY KEY (esquema, modulo_id)
);

CREATE TABLE IF NOT EXISTS riesgo_regimenes (
    regimen         VARCHAR(3) NOT NULL,
    tipo_persona    CHAR(1) NOT NULL,             -- F | M
    esquema         VARCHAR(10) NOT NULL,
    PRIMARY KEY (regimen, tipo_persona)
);

CREATE TABLE IF NOT EXISTS riesgo_reglas (
    regla_id              VARCHAR(6) PRIMARY KEY, -- T01, F03, C06...
    modulo_id             SMALLINT NOT NULL REFERENCES riesgo_modulos,
    nombre                VARCHAR(120) NOT NULL,
    ventana               VARCHAR(12) NOT NULL,   -- MES | DOCE_MESES | EJERCICIO | ACTUAL
    umbral_min            NUMERIC(12,6) NOT NULL DEFAULT 0,
    umbral_max            NUMERIC(12,6) NOT NULL DEFAULT 0,
    puntos_max            NUMERIC(6,2) NOT NULL,
    penalizacion_critica  NUMERIC(6,2) NOT NULL DEFAULT 0,
    activa                BOOLEAN NOT NULL DEFAULT TRUE,
    version               INT NOT NULL DEFAULT 1
);

-- Resultados ---------------------------------------------------------------
CREATE TABLE IF NOT EXISTS riesgo_evaluaciones (
    evaluacion_id   BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    empresa_id      BIGINT NOT NULL REFERENCES empresas,
    anio            SMALLINT NOT NULL,
    mes             SMALLINT NOT NULL,
    esquema         VARCHAR(10) NOT NULL,
    regimen         VARCHAR(3),
    puntaje         NUMERIC(5,2) NOT NULL,
    penalizacion    NUMERIC(6,2) NOT NULL DEFAULT 0,
    semaforo        VARCHAR(8) NOT NULL,          -- VERDE | AMARILLO | ROJO
    origen          VARCHAR(10) NOT NULL,         -- MANUAL | AUTOMATICO
    usuario         VARCHAR(100),
    fecha           TIMESTAMP NOT NULL DEFAULT NOW(),
    duracion_ms     INT
);
CREATE INDEX IF NOT EXISTS ix_riesgo_eval_empresa
    ON riesgo_evaluaciones (empresa_id, anio, mes, fecha DESC);

CREATE TABLE IF NOT EXISTS riesgo_evaluacion_modulos (
    evaluacion_id   BIGINT NOT NULL REFERENCES riesgo_evaluaciones ON DELETE CASCADE,
    modulo_id       SMALLINT NOT NULL,
    puntaje         NUMERIC(5,2) NOT NULL,        -- S_i
    peso            NUMERIC(6,4) NOT NULL,        -- W'_i aplicado
    PRIMARY KEY (evaluacion_id, modulo_id)
);

CREATE TABLE IF NOT EXISTS riesgo_hallazgos (
    hallazgo_id     BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    evaluacion_id   BIGINT NOT NULL REFERENCES riesgo_evaluaciones ON DELETE CASCADE,
    regla_id        VARCHAR(6) NOT NULL,
    valor           NUMERIC(18,6) NOT NULL,       -- x medido
    puntos          NUMERIC(6,2) NOT NULL,
    critico         BOOLEAN NOT NULL DEFAULT FALSE,
    penalizacion    NUMERIC(6,2) NOT NULL DEFAULT 0,  -- lo que aportó a P_crítico
    monto           NUMERIC(18,2),
    num_cfdi        INT NOT NULL DEFAULT 0,
    mensaje         TEXT NOT NULL,
    clave           VARCHAR(40)                   -- p. ej. estado del ISN o RFC del proveedor
);

CREATE TABLE IF NOT EXISTS riesgo_hallazgo_cfdi (
    hallazgo_id     BIGINT NOT NULL REFERENCES riesgo_hallazgos ON DELETE CASCADE,
    uuid            VARCHAR(36) NOT NULL,
    cfdi_id         BIGINT,                       -- NULL si solo existe en metadatos
    monto           NUMERIC(18,2),
    detalle         TEXT
);
CREATE INDEX IF NOT EXISTS ix_riesgo_hallazgo_cfdi ON riesgo_hallazgo_cfdi (hallazgo_id);

CREATE TABLE IF NOT EXISTS riesgo_excepciones (
    empresa_id      BIGINT NOT NULL,
    regla_id        VARCHAR(6) NOT NULL,
    uuid            VARCHAR(36) NOT NULL,
    motivo          TEXT NOT NULL,
    usuario         VARCHAR(100) NOT NULL,
    fecha           TIMESTAMP NOT NULL DEFAULT NOW(),
    PRIMARY KEY (empresa_id, regla_id, uuid)
);

-- Lista del Art. 69 CFF ----------------------------------------------------
CREATE TABLE IF NOT EXISTS sat_lista69 (
    rfc                 VARCHAR(13) NOT NULL,
    razon_social        TEXT,
    supuesto            VARCHAR(30) NOT NULL,     -- NO_LOCALIZADO | FIRME | EXIGIBLE | CANCELADO
                                                  -- | CONDONADO | SENTENCIA | RETORNO_INV | CSD_SIN_EFECTOS (fecha = cancelación del CSD) | 69B_BIS | 69B_BIS_FAVORABLE (fecha = DOF)
    fecha_publicacion   DATE,
    monto               NUMERIC(18,2),
    carga_id            INT NOT NULL,
    PRIMARY KEY (rfc, supuesto)
);
CREATE TABLE IF NOT EXISTS sat_lista69_cargas (
    carga_id    INT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
    supuesto    VARCHAR(30) NOT NULL,
    archivo     TEXT,
    registros   INT NOT NULL,
    fecha       TIMESTAMP NOT NULL DEFAULT NOW()
);

-- Art. 49 Bis CFF (CFDI falsos) --------------------------------------------
-- El SAT no publica archivo: se captura de los oficios del DOF. Semilla con los 3 confirmados al 11/12/2026.
CREATE TABLE IF NOT EXISTS sat_lista49bis (
    rfc             VARCHAR(13) PRIMARY KEY,
    razon_social    TEXT NOT NULL DEFAULT '',
    oficio          TEXT NOT NULL DEFAULT '',
    fecha_oficio    DATE,
    fecha_efectos   DATE,
    fuente          TEXT NOT NULL DEFAULT '',     -- liga al DOF
    usuario         VARCHAR(100),
    fecha_captura   TIMESTAMP NOT NULL DEFAULT NOW()
);

-- Detalle del complemento de pago (columnas nuevas) ------------------------
ALTER TABLE cfdi_pagos_doctos ADD COLUMN IF NOT EXISTS fecha_pago DATE;
ALTER TABLE cfdi_pagos_doctos ADD COLUMN IF NOT EXISTS num_parcialidad SMALLINT;
ALTER TABLE cfdi_pagos_doctos ADD COLUMN IF NOT EXISTS forma_pago_p VARCHAR(2);
ALTER TABLE cfdi ADD COLUMN IF NOT EXISTS pago_doctos_version SMALLINT NOT NULL DEFAULT 1;
-- version 2 = ya trae fecha_pago; los REP leídos con la versión 1 se releen.

-- Nómina persistida (sirve para ISN e ISR) ---------------------------------
CREATE TABLE IF NOT EXISTS nomina_recibos (
    cfdi_id         BIGINT PRIMARY KEY REFERENCES cfdi ON DELETE CASCADE,
    fecha_pago      DATE NOT NULL,
    rfc_empleado    VARCHAR(13),
    clave_ent_fed   VARCHAR(3),                   -- nomina12:Receptor/@ClaveEntFed
    isr_retenido    NUMERIC(18,2) NOT NULL DEFAULT 0   -- deducción 002
);
CREATE TABLE IF NOT EXISTS nomina_percepciones (
    cfdi_id         BIGINT NOT NULL REFERENCES cfdi ON DELETE CASCADE,
    tipo_percepcion VARCHAR(3) NOT NULL,
    gravado         NUMERIC(18,2) NOT NULL,
    exento          NUMERIC(18,2) NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_nomina_percepciones ON nomina_percepciones (cfdi_id);
ALTER TABLE cfdi ADD COLUMN IF NOT EXISTS nomina_leida BOOLEAN NOT NULL DEFAULT FALSE;

-- ISN ----------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS isn_tasas (
    clave_estado      VARCHAR(3) NOT NULL,        -- c_Estado (CMX; DIF se trata como CMX)
    vigente_desde     DATE NOT NULL,
    vigente_hasta     DATE,
    tipo              VARCHAR(6) NOT NULL,        -- FIJA | TRAMOS
    tasa              NUMERIC(7,5),               -- 0.03000
    adicional_pct     NUMERIC(7,5) NOT NULL DEFAULT 0, -- % sobre el impuesto (p. ej. Campeche)
    periodicidad      VARCHAR(10) NOT NULL DEFAULT 'MENSUAL',
    dia_vencimiento   SMALLINT NOT NULL,
    notas             TEXT,
    verificada        BOOLEAN NOT NULL DEFAULT FALSE,
    fuente            TEXT,
    PRIMARY KEY (clave_estado, vigente_desde)
);
CREATE TABLE IF NOT EXISTS isn_tramos (
    clave_estado      VARCHAR(3) NOT NULL,
    vigente_desde     DATE NOT NULL,
    limite_inferior   NUMERIC(18,2) NOT NULL,
    limite_superior   NUMERIC(18,2),
    tasa              NUMERIC(7,5) NOT NULL,             -- se aplica al total de la base
    PRIMARY KEY (clave_estado, vigente_desde, limite_inferior)
);
CREATE TABLE IF NOT EXISTS isn_percepciones_excluidas (
    clave_estado      VARCHAR(3) NOT NULL,        -- '*' = todos los estados
    tipo_percepcion   VARCHAR(3) NOT NULL,
    PRIMARY KEY (clave_estado, tipo_percepcion)
);
CREATE TABLE IF NOT EXISTS isn_pagos (
    empresa_id        BIGINT NOT NULL,
    clave_estado      VARCHAR(3) NOT NULL,
    anio              SMALLINT NOT NULL,
    mes               SMALLINT NOT NULL,          -- en bimestrales: el mes par que cierra el bimestre
    importe           NUMERIC(18,2) NOT NULL,
    fecha_pago        DATE,
    usuario           VARCHAR(100),
    PRIMARY KEY (empresa_id, clave_estado, anio, mes)
);
```

### Vista base de los CFDI

```sql
CREATE OR REPLACE VIEW v_riesgo_cfdi AS
SELECT c.cfdi_id, c.empresa_id, UPPER(c.uuid) AS uuid, c.tipo_cfdi, c.clasificacion,
       c.metodo_pago, c.forma_pago, c.fecha_emision,
       pe.rfc AS rfc_emisor, pr.rfc AS rfc_receptor,
       (COALESCE(c.subtotal,0) - COALESCE(c.descuento,0))
         * CASE WHEN COALESCE(c.moneda,'MXN') IN ('MXN','') THEN 1 ELSE COALESCE(c.tipo_cambio,1) END AS base_mxn,
       COALESCE(c.total,0)
         * CASE WHEN COALESCE(c.moneda,'MXN') IN ('MXN','') THEN 1 ELSE COALESCE(c.tipo_cambio,1) END AS total_mxn,
       (c.estado_sat = 'Cancelado' OR m.estatus = 'Cancelado') AS cancelado,
       m.fecha_cancelacion
FROM cfdi c
LEFT JOIN personas_fiscales pe ON pe.persona_id = c.emisor_id
LEFT JOIN personas_fiscales pr ON pr.persona_id = c.receptor_id
LEFT JOIN sat_metadatos m ON m.empresa_id = c.empresa_id AND UPPER(m.uuid) = UPPER(c.uuid);
```

Se cruza con `sat_metadatos` porque 142 mil de 220 mil CFDI tienen `estado_sat = 'PENDIENTE'`. Hace falta el índice `sat_metadatos (empresa_id, UPPER(uuid))` si todavía no existe.

Notación en las reglas:
- **Emitidos** = `clasificacion IN ('EMITIDO','PROPIO')`. **Recibidos** = `clasificacion = 'RECIBIDO'`.
- **Vigente** = `NOT cancelado`.
- **Ventanas:**
  - `[ini, fin]` es la ventana de la regla.
  - Para `MES` es el mes evaluado.
  - Para `DOCE_MESES` son los 12 meses que terminan en el mes evaluado.
  - Para `EJERCICIO` es del 1 de enero al fin del mes evaluado.
- **Antes de evaluar,** el motor llama a los lectores que se cargan al usarlos:
  - REP con `pago_doctos_leidos = false` o `pago_doctos_version < 2`.
  - Nómina con `nomina_leida = false`.
  - Ambos solo dentro de la ventana.

## 4. Catálogo de reglas de la Fase 1

Los umbrales y puntos son valores iniciales. Se calibran con 2 o 3 empresas reales antes de liberar (sección 7).

### Módulo 2: Riesgo de terceros

Denominador común:
- **G** = Σ `base_mxn` de los recibidos I vigentes en la ventana, menos Σ `base_mxn` de los recibidos E vigentes.
- Es una aproximación a las deducciones autorizadas, que no tenemos.

| Regla | Nombre | Fórmula de x | Ventana | umbral min→max | Puntos | Crítico |
|---|---|---|---|---|---|---|
| T01 | Proveedor 69-B definitivo | Σ base_mxn recibidos I vigentes con `rfc_emisor` definitivo al corte / G | CINCO_ANIOS | 0 → 0 (escalón) | 100 | +40 solo si hay CFDI posteriores a la publicación definitiva o x ≥ 1% |
| T02 | Proveedor 69-B presunto | igual con `situacion='PRESUNTO'` / G | DOCE_MESES | 0 → 0.05 | 60 | — |
| T03 | Proveedor no localizado (Art. 69) | igual con `sat_lista69.supuesto='NO_LOCALIZADO'` / G | DOCE_MESES | 0 → 0.05 | 40 | — |
| T04 | Proveedor con créditos firmes, exigibles o cancelados, o con sentencia | igual con `supuesto IN ('FIRME','EXIGIBLE','CANCELADO','SENTENCIA')` / G. Solo créditos publicados en los últimos 5 años (prescripción, Art. 146 CFF). Condonados y retorno de inversiones no cuentan: ahí están bancos, IMSS, CFE y grandes empresas por créditos de hace años | DOCE_MESES | 0 → 0.10 | 20 | — |
| T05 | La empresa está en la 69-B | RFC de la empresa en `efos_sat` con `situacion IN ('PRESUNTO','DEFINITIVO')` → x = 1 | ACTUAL | escalón | 100 | +50 si DEFINITIVO, +30 si PRESUNTO |
| T06 | La empresa está como no localizada (Art. 69) | RFC de la empresa en `sat_lista69` con `supuesto='NO_LOCALIZADO'` → x = 1 | ACTUAL | escalón | 60 | +30 |
| T07 | Clientes en la 69-B | Σ base_mxn emitidos I vigentes a receptores PRESUNTO/DEFINITIVO / Σ base_mxn emitidos I vigentes | DOCE_MESES | 0 → 0.10 | 20 | — |
| T08 | Proveedores desvirtuados o con sentencia favorable | igual que T01 con `situacion IN ('DESVIRTUADO','FAVORABLE')` | DOCE_MESES | informativa | 0 | — |
| T09 | La empresa tiene créditos firmes, exigibles, cancelados o condonados (Art. 69) | RFC de la empresa en `sat_lista69` con otro supuesto | ACTUAL | informativa (aviso) | 0 | — |
| T10 | Proveedor señalado por el Art. 49 Bis (CFDI falsos) | Σ base_mxn recibidos I vigentes de emisores en `sat_lista49bis` / G. Mismo efecto que un 69-B definitivo: los CFDI no tienen efectos fiscales | CINCO_ANIOS | escalón (x > 0) | 100 | +40 con el mismo criterio que T01 (posteriores a los efectos o x ≥ 1%) |
| T11 | La empresa está señalada por el Art. 49 Bis | RFC de la empresa en `sat_lista49bis` → x = 1 | ACTUAL | escalón | 100 | +50 |
| T12 | Proveedor con CSD sin efectos | Σ base_mxn recibidos I vigentes de emisores con `supuesto='CSD_SIN_EFECTOS'`, emitidos después de la fecha del supuesto (los anteriores se timbraron con un CSD válido) / G | DOCE_MESES | 0 → 0.05 | 30 | — |
| T13 | La empresa tiene su CSD sin efectos | RFC de la empresa con `CSD_SIN_EFECTOS` → x = 1 | ACTUAL | escalón | 100 | +40 |
| T14 | La empresa está en la 69-B Bis (pérdidas fiscales) | RFC de la empresa con `supuesto='69B_BIS'` → x = 1. Proveedores en la 69-B Bis: solo se muestran (no afecta sus CFDI) | ACTUAL | escalón | 60 | +20 |

Ejemplo, T01:

```sql
SELECT v.uuid, v.cfdi_id, v.base_mxn, v.rfc_emisor
FROM v_riesgo_cfdi v
JOIN efos_sat e ON e.rfc = v.rfc_emisor AND e.situacion = 'DEFINITIVO'
WHERE v.empresa_id = @emp AND v.clasificacion = 'RECIBIDO' AND v.tipo_cfdi = 'I'
  AND NOT v.cancelado AND v.fecha_emision >= @ini AND v.fecha_emision < @fin
  AND NOT EXISTS (SELECT 1 FROM riesgo_excepciones x
                  WHERE x.empresa_id = @emp AND x.regla_id = 'T01' AND x.uuid = v.uuid);
-- x = SUM(base_mxn) / G ; la lista de UUID va a riesgo_hallazgo_cfdi
```

T01 cuenta todo CFDI de un proveedor definitivo, sin importar si se emitió antes o después de la publicación. La presunción de inexistencia abarca las operaciones amparadas, no solo las posteriores. El hallazgo muestra `pub_definitivo_dof` para que el contador lo valore.

Criterio de terceros (decidido el 11/12/2026, ver sección 8):
- **Situación al corte:** cada lista se toma como estaba al fin del mes evaluado, con sus fechas de publicación (69-B: DOF, o SAT si no hay). Evaluar un mes pasado no usa lo publicado después: un proveedor que era presunto en ese mes cuenta en T02, no en T01.
- **Ventana de 5 años en T01 y T10:** el SAT puede revisar 5 años (Art. 67 CFF) y esos CFDI no tienen efectos hasta que se justifican (excepción) o se autocorrigen.
- **Penalización de T01 y T10:** los 100 puntos dejan a la empresa en amarillo (50 en DEVENGADO). Los +40 que la pasan a rojo solo aplican si hay CFDI emitidos después de la publicación (se siguió comprando sabiendo) o si son material (≥ 1% del gasto de la ventana).
- **Ventana nueva** `CINCO_ANIOS` = 60 meses que terminan en el mes evaluado.

### Módulo 3: Comportamiento de facturación

| Regla | Nombre | Fórmula de x | Ventana | umbral | Puntos | Crítico |
|---|---|---|---|---|---|---|
| F01 | PUE con forma de pago 99 | # emitidos I vigentes `metodo_pago='PUE' AND forma_pago='99'` / # emitidos I vigentes | MES | 0 → 0.02 | 30 | — |
| F02 | PPD con forma de pago distinta de 99 | # emitidos I vigentes `metodo_pago='PPD' AND forma_pago<>'99'` / # emitidos I vigentes | MES | 0 → 0.02 | 15 | — |
| F03 | PUE con complemento de pago | # emitidos I vigentes PUE cuyo `uuid` aparece en `cfdi_pagos_doctos.uuid_documento` de un P vigente / # emitidos I PUE | DOCE_MESES | 0 → 0.02 | 25 | — |
| F04 | PPD emitidos sin ningún pago después de 90 días | Σ total_mxn de emitidos I PPD vigentes con `fecha_emision < corte − 90 días`, cubiertos (ver notas) y sin complemento de pago vigente emitido antes del corte / Σ total_mxn de los emitidos I PPD con más de 90 días, cubiertos | DOCE_MESES | 0.05 → 0.30 | 20 | — |
| F05 | REP extemporáneo | # emitidos P vigentes con `fecha_emision > día 5 del mes siguiente a MIN(fecha_pago)` / # emitidos P vigentes | DOCE_MESES | 0 → 0.10 | 15 | — |
| F06 | Cancelación fuera de plazo (Art. 29-A CFF) | # emitidos I/E con `fecha_cancelacion > límite`, donde límite = 31-mar (PM) o 30-abr (PF) del año siguiente a `fecha_emision`; cuenta por `fecha_cancelacion` dentro de la ventana | DOCE_MESES | escalón | 30 | — |
| F07 | Tasa de cancelación alta | # emitidos I cancelados con fecha_emision en la ventana / # emitidos I | DOCE_MESES | 0.03 → 0.15 | 25 | — |
| F08 | Cancelados sin CFDI sustituto (informativa) | # emitidos I cancelados al corte sin ningún CFDI vigente que los relacione con `tipo_relacion='04'` / # emitidos I cancelados | DOCE_MESES | 0.20 → 0.80 | 0 | — |
| F09 | Notas de crédito sin CFDI relacionado | Σ total_mxn emitidos E vigentes sin filas en `cfdi_relacionados` / Σ total_mxn emitidos E vigentes | DOCE_MESES | 0 → 0.05 | 20 | — |
| F10 | REP que paga un CFDI cancelado | # emitidos P vigentes con algún `uuid_documento` que es un CFDI de la empresa cancelado al corte. Los documentos que no están en la bóveda no cuentan: el REP no trae la fecha de la factura y puede ser anterior a lo descargado (en BH TRADE eran 899 de 4,781 documentos, de 2025, antes de su primer CFDI en la bóveda) | DOCE_MESES | escalón | 20 | — |
| F11 | Gastos PPD sin complemento de pago recibido | Σ lo pendiente (total_mxn sin REP; saldo insoluto en MXN con pagos parciales, desde 13/12/2026) de recibidos I PPD vigentes con `fecha_emision < corte − 60 días`, cubiertos, y saldo pendiente (sin REP o con `imp_saldo_insoluto > 0`) / Σ total_mxn recibidos I | DOCE_MESES | 0.05 → 0.25 | 15 | — |
| F12 | Gastos PUE con forma de pago 99 | Σ total_mxn recibidos I vigentes PUE + 99 / Σ total_mxn recibidos I | DOCE_MESES | 0 → 0.05 | 10 | — |
| F13 | Meses sin CFDI en la bóveda (informativa) | Número de meses de la ventana sin emitidos o sin recibidos, en una empresa que sí tiene de ese lado en la ventana | DOCE_MESES | — | 0 | — |

Notas:
- **F01, F02:** el Anexo 20 pide forma de pago 99 cuando el método es PPD. PUE con 99 se interpreta como un cobro no identificado.
- **F04:** no distingue entre una factura que no se ha cobrado y una que se cobró sin REP. Por eso tiene peso bajo.
- **F05:** necesita `cfdi_pagos_doctos.fecha_pago`. La regla de la RMF fija como plazo el día 5 del mes siguiente al pago.
- **F06:** el límite cuenta hasta el último día del mes en que vence la declaración anual.
- **F08:** las cancelaciones con motivo 02 o 03 no llevan sustituto, y no guardamos el motivo. En las pruebas del 11/12/2026 salió entre 82% y 100% en todas las empresas, así que queda informativa (0 puntos).
- **F11:** aplica a todos los regímenes, porque el IVA se acredita en flujo para todos.
- **Al corte:** cancelaciones y complementos de pago cuentan solo si son anteriores al corte (`@corte`); una cancelación sin fecha conocida se toma como cancelada.
- **Cobertura (F04, F11):** un CFDI solo cuenta como "sin complemento" si la bóveda tiene CFDI de ese lado (emitidos para F04, recibidos para F11) en todos los meses desde el del CFDI hasta el del corte; si falta un mes, el complemento puede estar ahí. F13 dice qué meses faltan. En las pruebas varias empresas tenían meses sin descargar (la 4 sin emitidos de ene a sep 2026; Azulejera y Asados sin recibidos de dic 2025 a ago 2026).

### Módulo 5: Cumplimiento formal y nómina

Fuentes:
- Archivos de `Storage/ArchivosSat/{empresa}/` leídos con `ArchivosSatService`: opiniones y `declaraciones.json`.
- `Storage/Cif/{empresa}/constancia.json`.
- `configuracion_app` `isr_enterado:{empresa}:{año}`.
- `nomina_recibos`, `nomina_percepciones` e `isn_*`.

| Regla | Nombre | Fórmula de x | Ventana | umbral | Puntos | Crítico |
|---|---|---|---|---|---|---|
| C01 | Opinión 32-D SAT | NEGATIVA → x = 1. Sin opinión, sentido no reconocido o emitida hace más de 30 días → aviso sin puntos | ACTUAL | lineal 0 → 1 | 100 | +15 si NEGATIVA |
| C02 | Opinión IMSS | Solo si la empresa timbró nómina en la ventana. Mismos valores de x que C01 | ACTUAL | lineal 0 → 1 | 60 | +10 si NEGATIVA |
| C03 | Estatus en el padrón | Estatus de la constancia distinto de ACTIVO, o domicilio no localizado → x = 1 | ACTUAL | escalón | 100 | +40 |
| C04 | Declaraciones mensuales sin acuse | # meses vencidos (día 17 del mes siguiente) de la ventana sin acuse MENSUAL en `declaraciones.json` | DOCE_MESES | 0 → 3 | 40 | — |
| C05 | DIOT sin acuse | # meses vencidos con recibidos con IVA y sin acuse DIOT | DOCE_MESES | 0 → 3 | 20 | — |
| C06 | ISR de nómina no enterado | Por mes: `R` = ISR retenido y `E` = ISR enterado, tomados del visor de nómina del SAT (`VisorNominaSat`, sueldos + asimilados). Si no se ha traído el visor de ese año: `R` = Σ `nomina_recibos.isr_retenido` por `fecha_pago` y `E` = ISR enterado capturado. x = máx(0, R − E) / R. Mes sin captura → no suma; si ningún mes capturado tiene diferencia, aviso sin puntos con los meses sin captura | DOCE_MESES (peor mes) | 0.01 → 0.10 | 40 | — |
| C07 | ISN pagado menor al calculado | Por estado y mes (sección 5): x = máx(0, ISN_calc − ISN_pagado) / ISN_calc. Periodo sin captura → no suma; si ninguno capturado tiene diferencia, aviso sin puntos | DOCE_MESES (peor estado y mes) | 0.02 → 0.15 | 30 | — |
| C08 | ISN pagado después del vencimiento | # pagos con `fecha_pago > dia_vencimiento` del periodo / # pagos capturados | DOCE_MESES | 0 → 0.25 | 10 | — |
| C09 | Declaración anual sin acuse | # ejercicios cuya anual venció (31/03 morales, 30/04 físicas) en la ventana y antes del corte sin acuse ANUAL, desde el primer acuse anual cargado (13/12/2026) | CINCO_ANIOS | escalón | 40 | — |

Notas de implementación (entregable 7, 11/12/2026):
- **Sin historial de documentos:** opiniones, constancia y acuses son los últimos cargados. C01–C03 no aplican si el documento se emitió más de 30 días después del corte. Una opinión POSITIVA con más de 30 días al corte, "sin opinión" o sentido no reconocido → aviso sin puntos (`ResultadoRegla.ConAviso`; decisión del usuario 11/12/2026); solo NEGATIVA puntúa y lleva la penalización.
- **C03:** ACTIVO y REACTIVADO están bien. El domicilio no localizado ya lo cubre T06 (lista del Art. 69).
- **C04/C05:** solo cuentan los meses desde el primer acuse de ese tipo cargado; sin ningún acuse del tipo, la regla no aplica. C04 marca el supuesto de restricción del CSD del art. 17-H Bis, fr. I (clave `17-H Bis AAAA`) con 2 o más declaraciones omitidas en un mismo año calendario, o 3 o más pagos mensuales en RESICO de personas físicas (segundo párrafo, reformado DOF 07/11/2025); la Matriz de riesgo lo usa para el riesgo de cancelación del CSD (13/12/2026). C09 usa la misma clave cuando la anual sigue sin acuse un mes después del vencimiento (mismo art. 17-H Bis, fr. I). Multas en la Matriz (Anexo 5 RMF 2026, DOF 28/12/2025): C04 y C09 $2,050 por declaración (arts. 81-I y 82-I a); C05 $14,880 por mes (DIOT: arts. 81-XXVI y 82-XXVI, de $14,880 a $29,750). La DIOT vence el último día del mes siguiente y solo se exige en meses con recibidos I/E con IVA trasladado.
- **C06:** con visor del SAT, un mes en blanco es "nada enterado" (x = 1), y solo se juzgan los meses vencidos antes de la fecha en que se consultó el visor. Sin visor de ese año: recibos de la bóveda contra `isr_enterado:{empresa}:{año}`.
- **C07/C08:** `IsnService` (estático, recibe la conexión). Recibos sin ClaveEntFed van al estado de los dos primeros dígitos del CP de expedición. Antes de la primera vigencia del catálogo (2026-01-01) se usa la primera tasa, con nota.
- **Prueba (empresas 1, 2, 4 y 6, nov 2026):** C07 = 30 puntos en las cuatro porque nadie ha capturado ISN pagado (x = 0.5); C06 = 40 en las empresas sin visor del SAT (1 y 4). La empresa 4 pasa de amarillo a rojo (79.68) por el módulo 5 lleno de "sin captura / sin opinión". Con "sin captura" como aviso (11/12/2026): empresa 1 = 11.30, 2 = 5.34, 4 = 59.68 AMARILLO, 6 = 2.67. Con capturas de ejemplo en la empresa 6, C07 y C08 dieron lo esperado (x = 0.076 → 12.92 pts; 2 de 11 tarde → 7.27 pts).

## 5. ISN

### Cálculo

```
Base(estado, mes) = Σ (gravado + exento) de nomina_percepciones
                    de los recibos con clave_ent_fed = estado y fecha_pago en el mes,
                    excluyendo tipo_percepcion en isn_percepciones_excluidas (estado o '*')

FIJA:    ISN_calc = Base · tasa · (1 + adicional_pct)
TRAMOS:  ISN_calc = Base · tasa del tramo que contiene Base
         (la tasa se aplica al total; Base = todos los recibos del estado, RFC y mes de FechaPago)
Bimestral (Oaxaca): Base y pago por bimestre; el pago se registra en el mes par que cierra el bimestre (feb, abr, ...).
```

- La tasa se toma de la fila de `isn_tasas` vigente en la fecha de pago.
- `DIF` (XML antiguos) se trata como `CMX`.
- Los recibos sin `ClaveEntFed` van al estado del `lugar_expedicion` y generan un hallazgo informativo.
- Exclusiones iniciales, con `'*'` = todos los estados: 003 PTU, 022 prima de antigüedad, 023 pagos por separación, 025 indemnizaciones, 039 y 044 jubilaciones y pensiones.
  - Las leyes estatales no coinciden en esto. Varios estados sí gravan la PTU. Por eso la exclusión se puede quitar o poner por estado.
- Los OtrosPagos (subsidio, viáticos comprobados) no entran en la base.

### Correcciones al documento de tasas recibido

1. **El estado del trabajador no está en `EntidadSNCF`.** Ese nodo es solo para entes públicos que pagan con recursos federales. El estado donde el trabajador prestó el servicio está en `nomina12:Receptor/@ClaveEntFed`, que ya leemos en `ReporteGeneral.cs`.
2. **Retención interestatal (REPSE):** las facturas que recibimos de proveedores son tipo I, no de egresos. Con los XML solo se puede ver la clave de producto del servicio, no dónde se ejecuta. Queda como alerta informativa para la Fase 2.
3. **Tasas por validar contra la ley de hacienda de cada estado antes de marcar `verificada = true`:**
   - Campeche: el adicional del 33%.
   - Aguascalientes: 2.5%.
   - Chihuahua: el 4% transitorio.
   - Sobretasas sin importe: Chiapas, Durango, Guerrero, Nayarit y Sonora. No se pueden programar sin el porcentaje.
4. **Mientras una tasa no esté verificada,** el hallazgo de C07 lo dice ("tasa sin verificar").

### Semilla de `isn_tasas` (vigente desde 2026-01-01, `verificada = false`, fuente: documento del 11/12/2026)

| Estado | Tasa | Adicional sobre impuesto | Vence | Periodicidad | Nota |
|---|---|---|---|---|---|
| AGU | 2.50% | | 17 | Mensual | |
| BCN | 4.25% | | 17 | Mensual | incluye sobretasa |
| BCS | 3.00% | | 17 | Mensual | |
| CAM | 3.00% | 33% | 17 | Mensual | efectiva ~3.99% |
| CHP | 3.00% | | 17 | Mensual | sobretasa por confirmar |
| CHH | 4.00% | | 15 | Mensual | transitoria 2026-2027 |
| CMX | 4.00% | | 17 | Mensual | |
| COA | 3.00% | | 17 | Mensual | |
| COL | 3.00% | | 17 | Mensual | |
| DUR | 3.00% | | 17 | Mensual | adicional por confirmar |
| GUA | 3.00% | | 22 | Mensual | |
| GRO | 3.00% | | 17 | Mensual | adicional por confirmar |
| HID | 3.00% | | 17 | Mensual | |
| JAL | 3.00% | | 17 | Mensual | |
| MEX | 3.00% | | 10 | Mensual | |
| MIC | 3.00% | | 17 | Mensual | |
| MOR | 3.00% | | 17 | Mensual | |
| NAY | 3.00% | | 10 | Mensual | adicional por confirmar |
| NLE | 3.00% | | 17 | Mensual | |
| OAX | 3.00% | | 17 | Bimestral | |
| PUE | 3.00% | | 17 | Mensual | |
| QUE | 3.00% | | 22 | Mensual | |
| ROO | 4.00% | | 10 | Mensual | |
| SLP | 3.00% | | 15 | Mensual | |
| SIN | TRAMOS 2.40%–3.00% | | 17 | Mensual | verificada (Art. 18 LHES): hasta 500 mil 2.4%, hasta 700 mil 2.6%, hasta 900 mil 2.8%, más de 900 mil 3.0% |
| SON | 3.00% | | 17 | Mensual | sobretasa por confirmar |
| TAB | 3.00% | | 17 | Mensual | |
| TAM | 4.00% | | 15 | Mensual | |
| TLA | 3.00% | | 17 | Mensual | |
| VER | 3.00% | | 17 | Mensual | |
| YUC | 3.75% | | 10 | Mensual | |
| ZAC | 3.50% | | 17 | Mensual | |

## 6. Componentes y orden de trabajo

| # | Entregable | Archivos | Estado |
|---|---|---|---|
| 1 | Tablas, vista y semillas: módulos, pesos, regímenes, reglas, tasas ISN y exclusiones | `CFDIParser/Services/PostgreSqlRepository.Riesgo.cs` | Hecho 11/12/2026, sin commit |
| 2 | Preparación de datos: el lector de REP guarda fecha_pago, parcialidad y forma de pago (versión 2); lector de nómina que llena `nomina_recibos` y `nomina_percepciones` | `PostgreSqlRepository.ProyeccionIva.cs` (REP versión 2), `PostgreSqlRepository.Riesgo.cs` (`PrepararDatosRiesgo`, guarda los recibos), `XmlCfdiParser.cs` (lectura del complemento de nómina: `ReciboNominaXml`) | Hecho 11/12/2026, sin commit |
| 3 | Listas del SAT: Art. 69 (8 CSV), CSD sin efectos y 69-B Bis (datos abiertos del SAT, URLs en `Lista69Service.ArchivosSat`), descarga o carga manual. Extra pedido por el usuario: lista del Art. 49 Bis capturada a mano (tabla `sat_lista49bis`, sin archivo del SAT). Un RFC puede repetirse (se guarda la primera fecha) | `Services/Riesgo/Lista69Service.cs`, `CFDIParser/Services/PostgreSqlRepository.Lista69.cs`, tarjetas en `EFOS.razor` | Hecho 11/12/2026, sin commit |
| 4 | Motor: `IReglaRiesgo` (Id, Evaluar(contexto) → valor + UUID), cálculo de S_i, W'_i, P_crítico y semáforo, y guardado | `Services/Riesgo/IReglaRiesgo.cs`, `Services/Riesgo/MotorRiesgoService.cs`, `CFDIParser/Services/PostgreSqlRepository.RiesgoMotor.cs`; registro de las reglas por reflexión en `Program.cs` | Hecho 11/12/2026, sin commit |
| 5 | Reglas del módulo 2 (T01–T14). Validación: los UUID de T01 y T02 coinciden con la página EFOS | `Services/Riesgo/Reglas/Terceros.cs` | Hecho 11/12/2026, sin commit |
| 6 | Reglas del módulo 3 (F01–F13) | `Services/Riesgo/Reglas/Facturacion.cs` | Hecho 11/12/2026, sin commit |
| 7 | Reglas del módulo 5 (C01–C08) y servicio de ISN; captura de ISN pagado en la pestaña **ISN por estado** del Visor de nóminas | `Services/Riesgo/Reglas/Cumplimiento.cs`, `Services/Riesgo/IsnService.cs`, `CFDIParser/Services/PostgreSqlRepository.Isn.cs`, `Components/Riesgo/IsnPagadoPanel.razor`, `VisorNominas.razor` | Hecho 11/12/2026, sin commit |
| 8 | Página Riesgo fiscal: Tablero (empresas activas permitidas × semáforo del mes, tendencia de 12 meses, Evaluar todas) y Detalle (módulos, hallazgos, CFDI con XML/PDF, Justificar → `riesgo_excepciones`, Evaluar), Excel con hoja Resumen y una por regla. Opción de menú `riesgo-fiscal` (Consulta, todos los roles) | `Components/Pages/RiesgoFiscal.razor` (+ `.css`), `Services/Riesgo/ExcelRiesgo.cs`, `PostgreSqlRepository.RiesgoMotor.cs` (tablero y excepciones), `Services/Seguridad/Tareas.cs` | Hecho 11/12/2026, sin commit |
| 9 | Evaluación automática: `EvaluacionRiesgoHostedService` evalúa una vez al día (EvaluacionRiesgo:Hora, 03:00) el mes anterior y el actual de las empresas activas (origen AUTOMATICO); marca del día en `configuracion_app` `riesgo_evaluacion_diaria` (no repite al reiniciar ni con dos instancias; la primera vez espera al siguiente horario; si se perdió el horario, se pone al corriente). "Evaluar todas" se encola en el servicio (`EstadoEvaluacionRiesgo`) y la página muestra el avance. EvaluacionRiesgo:Habilitada = false lo apaga (la página evalúa entonces ella misma) | `Services/Riesgo/EvaluacionRiesgoHostedService.cs`, `Program.cs`, `RiesgoFiscal.razor` | Hecho 11/12/2026, sin commit |
| 10 | Manual, Novedades y bitácora | `Ayuda/Manual.md`, `Novedades.md`, `Historial_CFDIManagerBoveda.md` | Al día hasta el 9 |

Contenido de la página Riesgo fiscal (entregable 8):
- **Tablero:** empresas × semáforo del último mes, con la tendencia de 12 meses.
- **Detalle de una evaluación:** módulos con su S_i, hallazgos y UUID. Cada UUID abre su XML y PDF (los mismos endpoints que EFOS; Administración de XML no acepta un UUID por liga) y se puede marcar como justificado.

Reglas de diseño del motor:
- Cada regla es una consulta SQL parametrizada que devuelve `x` y los UUID.
- Los umbrales y puntos se leen de `riesgo_reglas`, así que se calibran sin recompilar.
- La evaluación es inmutable: volver a evaluar crea otra fila, y la página muestra la última.

## 7. Validación y calibración

1. Evaluar 2 o 3 empresas reales de distinto régimen sobre 2025 y 2026.
2. Revisar los hallazgos con el contador. Por cada regla, anotar falsos positivos y ajustar umbrales y puntos.
3. Confirmar que una empresa sin problemas conocidos queda en verde, y una con proveedor definitivo queda en amarillo o rojo.
4. Verificar las tasas de ISN de los estados donde hay trabajadores, en ese orden de prioridad.

## 8. Decisiones tomadas (11/12/2026)

1. **Denominador del módulo 2:** el gasto con CFDI (recibidos I − E).
2. **Créditos firmes y demás supuestos del Art. 69 de la propia empresa:** solo aviso (T09, 0 puntos). No localizado sigue en T06 con puntos y penalización.
3. **ISN:** el usuario verifica las tasas estatales. Los tramos de Sinaloa ya están verificados (Art. 18 LHES). Faltan las ligas de los portales.
4. **ISR enterado:** se toma del visor de nómina del SAT, que ya trae el ISR enterado por mes de los pagos provisionales. La captura manual solo cubre los años sin visor.
5. **Captura de ISN pagado:** pestaña **ISN por estado** del Visor de nóminas (componente `Components/Riesgo/IsnPagadoPanel.razor`), con importe y fecha de pago por estado y periodo.
6. **Criterio de terceros (el usuario pidió "el criterio que dé el resultado correcto"):** situación de las listas al corte; T01 y T10 sobre 5 años con penalización solo por CFDI posteriores a la publicación o materialidad ≥ 1%; T04 solo créditos de los últimos 5 años. Con esto la empresa 4 (proveedor definitivo desde 07/2025, último CFDI 06/2025) queda en amarillo (50) y no en rojo, y en dic-2024, cuando el proveedor era presunto, en verde.
