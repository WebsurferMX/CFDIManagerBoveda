using CFDIParser.Models;
using Npgsql;

namespace CFDIParser.Services;

public partial class PostgreSqlRepository
{
    /// <summary>
    /// Tablas, vista y catálogos iniciales del motor de riesgo fiscal (Fase 1, ver Documentacion/Plan_Riesgo_Fiscal_Fase1.md).
    /// Las semillas usan ON CONFLICT DO NOTHING: lo que se ajuste después en pesos, reglas o tasas no se sobrescribe.
    /// </summary>
    public void AsegurarRiesgo()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using NpgsqlTransaction tx = conn.BeginTransaction();

        Ejecutar(conn, tx, TablasMotor);
        Ejecutar(conn, tx, TablasDatos);
        Ejecutar(conn, tx, VistaCfdi);
        Ejecutar(conn, tx, SemillaMotor);
        Ejecutar(conn, tx, SemillaReglas);
        Ejecutar(conn, tx, SemillaIsn);

        tx.Commit();
    }

    private static void Ejecutar(NpgsqlConnection conn, NpgsqlTransaction tx, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, conn, tx);
        cmd.ExecuteNonQuery();
    }

    /// <summary>
    /// Deja listos los datos que el motor lee de los XML (entregable 2 del plan):
    /// complementos de pago de [desde, hasta) con fecha de pago (relee los de la versión anterior) y todos los recibos
    /// de nómina de la empresa que no se han leído. Cada XML se lee una sola vez; los que no están se reintentan.
    /// </summary>
    public PreparacionRiesgoDto PrepararDatosRiesgo(long empresaId, DateTime desde, DateTime hasta, CancellationToken ct = default)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        (int pagos, int pagosSinXml) = LlenarDoctosPagos(conn, empresaId, desde, hasta, releerVersionAnterior: true);
        (int nominas, int nominasSinXml) = LlenarRecibosNomina(conn, empresaId, ct);

        return new PreparacionRiesgoDto
        {
            PagosLeidos = pagos,
            NominasLeidas = nominas,
            SinXml = pagosSinXml + nominasSinXml
        };
    }

    // Recibos por transacción: suficiente para no hacer una transacción por recibo con miles de recibos.
    private const int RecibosPorLote = 200;

    private static (int Leidos, int SinXml) LlenarRecibosNomina(NpgsqlConnection conn, long empresaId, CancellationToken ct)
    {
        var pendientes = new List<(long CfdiId, string Ruta, DateTime FechaEmision)>();

        using (var cmd = new NpgsqlCommand(@"
            SELECT cfdi_id, COALESCE(ruta_xml, ''), fecha_emision
            FROM cfdi
            WHERE empresa_id = @empresa_id
              AND tipo_cfdi = 'N'
              AND NOT nomina_leida
            ORDER BY cfdi_id;", conn))
        {
            cmd.Parameters.AddWithValue("@empresa_id", empresaId);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                pendientes.Add((reader.GetInt64(0), reader.GetString(1), reader.GetDateTime(2)));
            }
        }

        int leidos = 0, sinXml = 0;

        foreach (var lote in pendientes.Chunk(RecibosPorLote))
        {
            ct.ThrowIfCancellationRequested();

            var recibos = new List<(long CfdiId, DateTime FechaEmision, ReciboNominaXml? Recibo)>();
            foreach ((long cfdiId, string rutaGuardada, DateTime fechaEmision) in lote)
            {
                string ruta = RutaXmlLocal.Resolver(rutaGuardada);
                if (!File.Exists(ruta))
                {
                    sinXml++;
                    continue;
                }

                try
                {
                    recibos.Add((cfdiId, fechaEmision, XmlCfdiParser.LeerReciboNomina(ruta)));
                }
                catch
                {
                    sinXml++;
                }
            }

            using NpgsqlTransaction tx = conn.BeginTransaction();

            foreach ((long cfdiId, DateTime fechaEmision, ReciboNominaXml? recibo) in recibos)
            {
                GuardarReciboNomina(conn, tx, cfdiId, fechaEmision, recibo);
                leidos++;
            }

            tx.Commit();
        }

        return (leidos, sinXml);
    }

    // Un CFDI tipo N sin complemento de nómina queda marcado como leído, sin renglones.
    private static void GuardarReciboNomina(NpgsqlConnection conn, NpgsqlTransaction tx, long cfdiId, DateTime fechaEmision, ReciboNominaXml? recibo)
    {
        using (var borrar = new NpgsqlCommand(@"
            DELETE FROM nomina_percepciones WHERE cfdi_id = @cfdi_id;
            DELETE FROM nomina_recibos WHERE cfdi_id = @cfdi_id;", conn, tx))
        {
            borrar.Parameters.AddWithValue("@cfdi_id", cfdiId);
            borrar.ExecuteNonQuery();
        }

        if (recibo is not null)
        {
            DateTime fechaPago = (recibo.FechaPago ?? fechaEmision).Date;

            using (var insertar = new NpgsqlCommand(@"
                INSERT INTO nomina_recibos (cfdi_id, fecha_pago, rfc_empleado, clave_ent_fed, isr_retenido)
                VALUES (@cfdi_id, @fecha_pago, @rfc, @clave, @isr);", conn, tx))
            {
                insertar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                insertar.Parameters.Add(new NpgsqlParameter("@fecha_pago", NpgsqlTypes.NpgsqlDbType.Date) { Value = fechaPago });
                insertar.Parameters.Add(new NpgsqlParameter("@rfc", NpgsqlTypes.NpgsqlDbType.Varchar) { Value = (object?)recibo.RfcEmpleado ?? DBNull.Value });
                insertar.Parameters.Add(new NpgsqlParameter("@clave", NpgsqlTypes.NpgsqlDbType.Varchar) { Value = (object?)recibo.ClaveEntFed ?? DBNull.Value });
                insertar.Parameters.AddWithValue("@isr", recibo.IsrRetenido);
                insertar.ExecuteNonQuery();
            }

            foreach (PercepcionNominaXml p in recibo.Percepciones)
            {
                using var insertar = new NpgsqlCommand(@"
                    INSERT INTO nomina_percepciones (cfdi_id, tipo_percepcion, gravado, exento)
                    VALUES (@cfdi_id, @tipo, @gravado, @exento);", conn, tx);
                insertar.Parameters.AddWithValue("@cfdi_id", cfdiId);
                insertar.Parameters.AddWithValue("@tipo", p.Tipo.Length > 3 ? p.Tipo[..3] : p.Tipo);
                insertar.Parameters.AddWithValue("@gravado", p.Gravado);
                insertar.Parameters.AddWithValue("@exento", p.Exento);
                insertar.ExecuteNonQuery();
            }
        }

        // De paso se llena fecha_pago_nomina, que también usa Administración de XML.
        using var marcar = new NpgsqlCommand(@"
            UPDATE cfdi SET nomina_leida = TRUE,
                fecha_pago_nomina = COALESCE(fecha_pago_nomina, @fecha_pago)
            WHERE cfdi_id = @cfdi_id;", conn, tx);
        marcar.Parameters.AddWithValue("@cfdi_id", cfdiId);
        marcar.Parameters.Add(new NpgsqlParameter("@fecha_pago", NpgsqlTypes.NpgsqlDbType.Date) { Value = (object?)recibo?.FechaPago?.Date ?? DBNull.Value });
        marcar.ExecuteNonQuery();
    }

    private const string TablasMotor = @"
        CREATE TABLE IF NOT EXISTS riesgo_modulos (
            modulo_id   SMALLINT PRIMARY KEY,
            nombre      VARCHAR(80) NOT NULL,
            activo      BOOLEAN NOT NULL DEFAULT TRUE
        );

        CREATE TABLE IF NOT EXISTS riesgo_pesos (
            esquema     VARCHAR(10) NOT NULL,
            modulo_id   SMALLINT NOT NULL REFERENCES riesgo_modulos (modulo_id),
            peso        NUMERIC(6,4) NOT NULL,
            PRIMARY KEY (esquema, modulo_id)
        );

        CREATE TABLE IF NOT EXISTS riesgo_regimenes (
            regimen         VARCHAR(3) NOT NULL,
            tipo_persona    CHAR(1) NOT NULL,
            esquema         VARCHAR(10) NOT NULL,
            PRIMARY KEY (regimen, tipo_persona)
        );

        CREATE TABLE IF NOT EXISTS riesgo_reglas (
            regla_id              VARCHAR(6) PRIMARY KEY,
            modulo_id             SMALLINT NOT NULL REFERENCES riesgo_modulos (modulo_id),
            nombre                VARCHAR(120) NOT NULL,
            ventana               VARCHAR(12) NOT NULL,
            umbral_min            NUMERIC(12,6) NOT NULL DEFAULT 0,
            umbral_max            NUMERIC(12,6) NOT NULL DEFAULT 0,
            puntos_max            NUMERIC(6,2) NOT NULL,
            penalizacion_critica  NUMERIC(6,2) NOT NULL DEFAULT 0,
            activa                BOOLEAN NOT NULL DEFAULT TRUE,
            version               INT NOT NULL DEFAULT 1
        );

        CREATE TABLE IF NOT EXISTS riesgo_evaluaciones (
            evaluacion_id   BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            empresa_id      BIGINT NOT NULL REFERENCES empresas (empresa_id) ON DELETE CASCADE,
            anio            SMALLINT NOT NULL,
            mes             SMALLINT NOT NULL,
            esquema         VARCHAR(10) NOT NULL,
            regimen         VARCHAR(3),
            puntaje         NUMERIC(5,2) NOT NULL,
            penalizacion    NUMERIC(6,2) NOT NULL DEFAULT 0,
            semaforo        VARCHAR(8) NOT NULL,
            origen          VARCHAR(10) NOT NULL,
            usuario         VARCHAR(100),
            fecha           TIMESTAMP NOT NULL DEFAULT NOW(),
            duracion_ms     INT
        );
        CREATE INDEX IF NOT EXISTS ix_riesgo_eval_empresa ON riesgo_evaluaciones (empresa_id, anio, mes, fecha DESC);

        CREATE TABLE IF NOT EXISTS riesgo_evaluacion_modulos (
            evaluacion_id   BIGINT NOT NULL REFERENCES riesgo_evaluaciones (evaluacion_id) ON DELETE CASCADE,
            modulo_id       SMALLINT NOT NULL,
            puntaje         NUMERIC(5,2) NOT NULL,
            peso            NUMERIC(6,4) NOT NULL,
            PRIMARY KEY (evaluacion_id, modulo_id)
        );

        CREATE TABLE IF NOT EXISTS riesgo_hallazgos (
            hallazgo_id     BIGINT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            evaluacion_id   BIGINT NOT NULL REFERENCES riesgo_evaluaciones (evaluacion_id) ON DELETE CASCADE,
            regla_id        VARCHAR(6) NOT NULL,
            valor           NUMERIC(18,6) NOT NULL,
            puntos          NUMERIC(6,2) NOT NULL,
            critico         BOOLEAN NOT NULL DEFAULT FALSE,
            penalizacion    NUMERIC(6,2) NOT NULL DEFAULT 0,
            monto           NUMERIC(18,2),
            num_cfdi        INT NOT NULL DEFAULT 0,
            mensaje         TEXT NOT NULL,
            clave           VARCHAR(40)
        );
        CREATE INDEX IF NOT EXISTS ix_riesgo_hallazgos_eval ON riesgo_hallazgos (evaluacion_id);
        ALTER TABLE riesgo_hallazgos ADD COLUMN IF NOT EXISTS penalizacion NUMERIC(6,2) NOT NULL DEFAULT 0;

        CREATE TABLE IF NOT EXISTS riesgo_hallazgo_cfdi (
            hallazgo_id     BIGINT NOT NULL REFERENCES riesgo_hallazgos (hallazgo_id) ON DELETE CASCADE,
            uuid            VARCHAR(36) NOT NULL,
            cfdi_id         BIGINT,
            monto           NUMERIC(18,2),
            detalle         TEXT
        );
        CREATE INDEX IF NOT EXISTS ix_riesgo_hallazgo_cfdi ON riesgo_hallazgo_cfdi (hallazgo_id);

        CREATE TABLE IF NOT EXISTS riesgo_excepciones (
            empresa_id      BIGINT NOT NULL REFERENCES empresas (empresa_id) ON DELETE CASCADE,
            regla_id        VARCHAR(6) NOT NULL,
            uuid            VARCHAR(36) NOT NULL,
            motivo          TEXT NOT NULL,
            usuario         VARCHAR(100) NOT NULL,
            fecha           TIMESTAMP NOT NULL DEFAULT NOW(),
            PRIMARY KEY (empresa_id, regla_id, uuid)
        );";

    private const string TablasDatos = @"
        -- Lista del Art. 69 CFF.
        CREATE TABLE IF NOT EXISTS sat_lista69_cargas (
            carga_id    INT GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,
            supuesto    VARCHAR(30) NOT NULL,
            archivo     TEXT,
            registros   INT NOT NULL,
            fecha       TIMESTAMP NOT NULL DEFAULT NOW()
        );
        CREATE TABLE IF NOT EXISTS sat_lista69 (
            rfc                 VARCHAR(13) NOT NULL,
            razon_social        TEXT,
            supuesto            VARCHAR(30) NOT NULL,
            fecha_publicacion   DATE,
            monto               NUMERIC(18,2),
            carga_id            INT NOT NULL REFERENCES sat_lista69_cargas (carga_id),
            PRIMARY KEY (rfc, supuesto)
        );

        -- Art. 49 Bis CFF (CFDI falsos, vigente desde 2026): el SAT no da archivo; se publica en el DOF por oficio,
        -- así que se captura a mano. fecha_oficio = oficio que comunica nombre y RFC; fecha_efectos = de la resolución.
        CREATE TABLE IF NOT EXISTS sat_lista49bis (
            rfc             VARCHAR(13) PRIMARY KEY,
            razon_social    TEXT NOT NULL DEFAULT '',
            oficio          TEXT NOT NULL DEFAULT '',
            fecha_oficio    DATE,
            fecha_efectos   DATE,
            fuente          TEXT NOT NULL DEFAULT '',
            usuario         VARCHAR(100),
            fecha_captura   TIMESTAMP NOT NULL DEFAULT NOW()
        );

        -- Las columnas del complemento de pago (fecha_pago, num_parcialidad, forma_pago_p, pago_doctos_version)
        -- las crea AsegurarProyeccionIva, junto con su tabla.

        -- Nómina guardada en la base (ISN por estado e ISR retenido por recibo).
        CREATE TABLE IF NOT EXISTS nomina_recibos (
            cfdi_id         BIGINT PRIMARY KEY REFERENCES cfdi (cfdi_id) ON DELETE CASCADE,
            fecha_pago      DATE NOT NULL,
            rfc_empleado    VARCHAR(13),
            clave_ent_fed   VARCHAR(3),
            isr_retenido    NUMERIC(18,2) NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS ix_nomina_recibos_fecha ON nomina_recibos (fecha_pago);
        CREATE TABLE IF NOT EXISTS nomina_percepciones (
            cfdi_id         BIGINT NOT NULL REFERENCES cfdi (cfdi_id) ON DELETE CASCADE,
            tipo_percepcion VARCHAR(3) NOT NULL,
            gravado         NUMERIC(18,2) NOT NULL,
            exento          NUMERIC(18,2) NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_nomina_percepciones ON nomina_percepciones (cfdi_id);
        ALTER TABLE cfdi ADD COLUMN IF NOT EXISTS nomina_leida BOOLEAN NOT NULL DEFAULT FALSE;

        -- ISN. Catálogo de entidades (c_Estado) con su portal tributario.
        CREATE TABLE IF NOT EXISTS isn_estados (
            clave_estado      VARCHAR(3) PRIMARY KEY,
            nombre            VARCHAR(60) NOT NULL,
            dependencia       VARCHAR(150),
            portal_url        TEXT,
            portal_verificado BOOLEAN NOT NULL DEFAULT FALSE,
            notas             TEXT
        );

        -- TRAMOS = la tasa del tramo se aplica al total de la base mensual (Sinaloa).
        CREATE TABLE IF NOT EXISTS isn_tasas (
            clave_estado      VARCHAR(3) NOT NULL,
            vigente_desde     DATE NOT NULL,
            vigente_hasta     DATE,
            tipo              VARCHAR(6) NOT NULL,
            tasa              NUMERIC(7,5),
            adicional_pct     NUMERIC(7,5) NOT NULL DEFAULT 0,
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
            tasa              NUMERIC(7,5) NOT NULL,
            PRIMARY KEY (clave_estado, vigente_desde, limite_inferior)
        );
        CREATE TABLE IF NOT EXISTS isn_percepciones_excluidas (
            clave_estado      VARCHAR(3) NOT NULL,
            tipo_percepcion   VARCHAR(3) NOT NULL,
            PRIMARY KEY (clave_estado, tipo_percepcion)
        );
        CREATE TABLE IF NOT EXISTS isn_pagos (
            empresa_id        BIGINT NOT NULL REFERENCES empresas (empresa_id) ON DELETE CASCADE,
            clave_estado      VARCHAR(3) NOT NULL,
            anio              SMALLINT NOT NULL,
            mes               SMALLINT NOT NULL,
            importe           NUMERIC(18,2) NOT NULL,
            fecha_pago        DATE,
            usuario           VARCHAR(100),
            PRIMARY KEY (empresa_id, clave_estado, anio, mes)
        );

        -- La vista busca los metadatos por empresa y UUID sin pasar por recibido.
        CREATE INDEX IF NOT EXISTS ix_sat_metadatos_empresa_uuid ON sat_metadatos (empresa_id, uuid);";

    // estado_sat queda en PENDIENTE en muchos CFDI: cancelado también se toma de los metadatos del SAT
    // (un CFDI PROPIO puede tener dos renglones de metadatos, por eso el LATERAL agrupado).
    private const string VistaCfdi = @"
        CREATE OR REPLACE VIEW v_riesgo_cfdi AS
        SELECT c.cfdi_id, c.empresa_id, UPPER(c.uuid) AS uuid, c.tipo_cfdi, c.clasificacion,
               c.metodo_pago, c.forma_pago, c.fecha_emision,
               pe.rfc AS rfc_emisor, pr.rfc AS rfc_receptor,
               (COALESCE(c.subtotal, 0) - COALESCE(c.descuento, 0))
                 * CASE WHEN COALESCE(c.moneda, 'MXN') IN ('MXN', '') THEN 1 ELSE COALESCE(c.tipo_cambio, 1) END AS base_mxn,
               COALESCE(c.total, 0)
                 * CASE WHEN COALESCE(c.moneda, 'MXN') IN ('MXN', '') THEN 1 ELSE COALESCE(c.tipo_cambio, 1) END AS total_mxn,
               (c.estado_sat = 'Cancelado' OR COALESCE(m.cancelado, FALSE)) AS cancelado,
               m.fecha_cancelacion
        FROM cfdi c
        LEFT JOIN personas_fiscales pe ON pe.persona_id = c.emisor_id
        LEFT JOIN personas_fiscales pr ON pr.persona_id = c.receptor_id
        LEFT JOIN LATERAL (
            SELECT BOOL_OR(sm.estatus = 'Cancelado') AS cancelado, MAX(sm.fecha_cancelacion) AS fecha_cancelacion
            FROM sat_metadatos sm
            WHERE sm.empresa_id = c.empresa_id AND sm.uuid = UPPER(c.uuid)
        ) m ON TRUE;";

    private const string SemillaMotor = @"
        INSERT INTO riesgo_modulos (modulo_id, nombre, activo) VALUES
            (1, 'Conciliación CFDI vs declarado', FALSE),
            (2, 'Riesgo de terceros (69 y 69-B)', TRUE),
            (3, 'Comportamiento de facturación', TRUE),
            (4, 'Tasa efectiva de ISR', FALSE),
            (5, 'Cumplimiento formal y nómina', TRUE)
        ON CONFLICT (modulo_id) DO NOTHING;

        INSERT INTO riesgo_pesos (esquema, modulo_id, peso) VALUES
            ('FLUJO', 1, 0.3500), ('FLUJO', 2, 0.2500), ('FLUJO', 3, 0.2000), ('FLUJO', 4, 0.1000), ('FLUJO', 5, 0.1000),
            ('RESICO', 1, 0.3889), ('RESICO', 2, 0.2778), ('RESICO', 3, 0.2222), ('RESICO', 4, 0.0000), ('RESICO', 5, 0.1111),
            ('DEVENGADO', 1, 0.3000), ('DEVENGADO', 2, 0.2500), ('DEVENGADO', 3, 0.1500), ('DEVENGADO', 4, 0.2000), ('DEVENGADO', 5, 0.1000)
        ON CONFLICT (esquema, modulo_id) DO NOTHING;

        INSERT INTO riesgo_regimenes (regimen, tipo_persona, esquema) VALUES
            ('601', 'M', 'DEVENGADO'), ('603', 'M', 'DEVENGADO'), ('620', 'M', 'DEVENGADO'),
            ('622', 'M', 'DEVENGADO'), ('623', 'M', 'DEVENGADO'), ('624', 'M', 'DEVENGADO'),
            ('626', 'M', 'RESICO'), ('626', 'F', 'RESICO'),
            ('605', 'F', 'FLUJO'), ('606', 'F', 'FLUJO'), ('612', 'F', 'FLUJO'), ('621', 'F', 'FLUJO'), ('625', 'F', 'FLUJO')
        ON CONFLICT (regimen, tipo_persona) DO NOTHING;";

    // Valores iniciales del plan (sección 4); se calibran en riesgo_reglas sin recompilar.
    private const string SemillaReglas = @"
        INSERT INTO riesgo_reglas (regla_id, modulo_id, nombre, ventana, umbral_min, umbral_max, puntos_max, penalizacion_critica) VALUES
            ('T01', 2, 'Proveedor 69-B definitivo', 'CINCO_ANIOS', 0, 0, 100, 40),
            ('T02', 2, 'Proveedor 69-B presunto', 'DOCE_MESES', 0, 0.05, 60, 0),
            ('T03', 2, 'Proveedor no localizado (Art. 69)', 'DOCE_MESES', 0, 0.05, 40, 0),
            ('T04', 2, 'Proveedor con créditos firmes, exigibles o cancelados, o con sentencia (Art. 69)', 'DOCE_MESES', 0, 0.10, 20, 0),
            ('T05', 2, 'La empresa está en la 69-B', 'ACTUAL', 0, 0, 100, 50),
            ('T06', 2, 'La empresa está como no localizada (Art. 69)', 'ACTUAL', 0, 0, 60, 30),
            ('T07', 2, 'Clientes en la 69-B', 'DOCE_MESES', 0, 0.10, 20, 0),
            ('T08', 2, 'Proveedores desvirtuados o con sentencia favorable', 'DOCE_MESES', 0, 0, 0, 0),
            ('T09', 2, 'La empresa tiene créditos firmes, exigibles, cancelados o condonados (Art. 69)', 'ACTUAL', 0, 0, 0, 0),
            ('T10', 2, 'Proveedor señalado por el Art. 49 Bis (CFDI falsos)', 'CINCO_ANIOS', 0, 0, 100, 40),
            ('T11', 2, 'La empresa está señalada por el Art. 49 Bis', 'ACTUAL', 0, 0, 100, 50),
            ('T12', 2, 'Proveedor con CSD sin efectos', 'DOCE_MESES', 0, 0.05, 30, 0),
            ('T13', 2, 'La empresa tiene su CSD sin efectos', 'ACTUAL', 0, 0, 100, 40),
            ('T14', 2, 'La empresa está en la 69-B Bis (pérdidas fiscales)', 'ACTUAL', 0, 0, 60, 20),
            ('F01', 3, 'PUE con forma de pago 99', 'MES', 0, 0.02, 30, 0),
            ('F02', 3, 'PPD con forma de pago distinta de 99', 'MES', 0, 0.02, 15, 0),
            ('F03', 3, 'PUE con complemento de pago', 'DOCE_MESES', 0, 0.02, 25, 0),
            ('F04', 3, 'PPD emitidos sin ningún pago después de 90 días', 'DOCE_MESES', 0.05, 0.30, 20, 0),
            ('F05', 3, 'Complemento de pago extemporáneo', 'DOCE_MESES', 0, 0.10, 15, 0),
            ('F06', 3, 'Cancelación fuera de plazo (Art. 29-A CFF)', 'DOCE_MESES', 0, 0, 30, 0),
            ('F07', 3, 'Tasa de cancelación alta', 'DOCE_MESES', 0.03, 0.15, 25, 0),
            ('F08', 3, 'Cancelados sin CFDI sustituto (informativa: no se guarda el motivo de cancelación)', 'DOCE_MESES', 0.20, 0.80, 0, 0),
            ('F09', 3, 'Notas de crédito sin CFDI relacionado', 'DOCE_MESES', 0, 0.05, 20, 0),
            ('F10', 3, 'Complemento de pago que paga un CFDI cancelado', 'DOCE_MESES', 0, 0, 20, 0),
            ('F11', 3, 'Gastos PPD sin complemento de pago recibido', 'DOCE_MESES', 0.05, 0.25, 15, 0),
            ('F12', 3, 'Gastos PUE con forma de pago 99', 'DOCE_MESES', 0, 0.05, 10, 0),
            ('F13', 3, 'Meses sin CFDI en la bóveda (resultado parcial)', 'DOCE_MESES', 0, 0, 0, 0),
            ('C01', 5, 'Opinión de cumplimiento SAT (32-D)', 'ACTUAL', 0, 1, 100, 15),
            ('C02', 5, 'Opinión de cumplimiento IMSS', 'ACTUAL', 0, 1, 60, 10),
            ('C03', 5, 'Estatus en el padrón', 'ACTUAL', 0, 0, 100, 40),
            ('C04', 5, 'Declaraciones mensuales sin acuse', 'DOCE_MESES', 0, 3, 40, 0),
            ('C05', 5, 'DIOT sin acuse', 'DOCE_MESES', 0, 3, 20, 0),
            ('C06', 5, 'ISR de nómina no enterado', 'DOCE_MESES', 0.01, 0.10, 40, 0),
            ('C07', 5, 'ISN pagado menor al calculado', 'DOCE_MESES', 0.02, 0.15, 30, 0),
            ('C08', 5, 'ISN pagado después del vencimiento', 'DOCE_MESES', 0, 0.25, 10, 0),
            ('C09', 5, 'Declaración anual sin acuse', 'CINCO_ANIOS', 0, 0, 40, 0)
        ON CONFLICT (regla_id) DO NOTHING;

        -- Oficios del DOF confirmados el 11/12/2026 (sidof.segob.gob.mx). El de la resolución 500-05-00-00-00-2026-16368
        -- (15/06/2026), citado en la prensa del 14/07/2026, no se encontró publicado.
        INSERT INTO sat_lista49bis (rfc, razon_social, oficio, fecha_oficio, fecha_efectos, fuente, usuario) VALUES
            ('CSP170608IV8', 'CONFEDERACION DE SERVIDORES PUBLICOS DE LOS PODERES DE LOS ESTADOS, MUNICIPIOS E INSTITUCIONES DESCENTRALIZADAS DE LA REPUBLICA MEXICANA',
             '500-05-00-00-00-2026-21471', '2026-06-24', '2026-06-23', 'https://sidof.segob.gob.mx/notas/docFuente/5793259', 'carga inicial'),
            ('APR181217P21', 'ASOCIACIÓN PATRONAL REGIÓN ZAMORA, A.C.',
             '500-05-00-00-00-2026-21469', '2026-06-22', '2026-06-19', 'https://sidof.segob.gob.mx/notas/docFuente/5793258', 'carga inicial'),
            ('AHM221219SQ0', 'ASOCIACION HATRES MEXICANA, A.C.',
             '500-05-00-00-00-2026-24417', '2026-08-04', '2026-08-04', 'https://sidof.segob.gob.mx/notas/docFuente/5796305', 'carga inicial')
        ON CONFLICT (rfc) DO NOTHING;";

    // Tasas del documento recibido el 11/12/2026: sin verificar salvo los tramos de Sinaloa (Art. 18 LHES).
    // Portales del documento portales.docx (11/12/2026). Notas = lo que se vio al abrir la liga ese día.
    private const string SemillaIsn = @"
        INSERT INTO isn_estados (clave_estado, nombre, dependencia, portal_url, notas) VALUES
            ('AGU', 'Aguascalientes', 'Secretaría de Finanzas (SEFI)', 'https://www.aguascalientes.gob.mx/sefi/', NULL),
            ('BCN', 'Baja California', 'Secretaría de Hacienda', 'https://www.bajacalifornia.gob.mx/hacienda', NULL),
            ('BCS', 'Baja California Sur', 'Secretaría de Finanzas y Administración', 'https://secfin.bcs.gob.mx/', NULL),
            ('CAM', 'Campeche', 'Servicio de Administración Fiscal del Estado (SEAFI)', 'https://seafi.campeche.gob.mx/', NULL),
            ('CHP', 'Chiapas', 'Secretaría de Hacienda', 'https://www.haciendachiapas.gob.mx/', 'No respondió el 11/12/2026'),
            ('CHH', 'Chihuahua', 'Portal de Pagos e Impuestos (ipagos)', 'https://ipagos.chihuahua.gob.mx/', NULL),
            ('CMX', 'Ciudad de México', 'Secretaría de Administración y Finanzas (SAF)', 'https://data.finanzas.cdmx.gob.mx/', 'Es el portal de datos de finanzas; confirmar el de pagos'),
            ('COA', 'Coahuila', 'Administración Fiscal General (Paga Fácil)', 'https://www.pagafacil.gob.mx/', 'Rechaza consultas automáticas (403); abrir en el navegador'),
            ('COL', 'Colima', 'Secretaría de Planeación, Finanzas y Administración', 'https://www.col.gob.mx/finanzas', NULL),
            ('DUR', 'Durango', 'Durango Digital (Pagos y Trámites)', 'https://www.pagos.durango.gob.mx/', NULL),
            ('GUA', 'Guanajuato', 'Servicio de Administración Tributaria del Estado (SATEG)', 'https://sateg.gob.mx/', NULL),
            ('GRO', 'Guerrero', 'Secretaría de Finanzas y Administración', 'https://www.guerrero.gob.mx/dependencia/sector-central/secretaria-de-finanzas-y-administracion/', NULL),
            ('HID', 'Hidalgo', 'Portal Tributario de Hidalgo', 'https://portaltributario.hidalgo.gob.mx/', NULL),
            ('JAL', 'Jalisco', 'Secretaría de la Hacienda Pública', 'https://hacienda.jalisco.gob.mx/tramites-y-servicios', NULL),
            ('MEX', 'Estado de México', 'Portal de Servicios al Contribuyente', 'https://sfpya.edomexico.gob.mx/recaudacion/', 'No respondió el 11/12/2026'),
            ('MIC', 'Michoacán', 'Secretaría de Finanzas y Administración', NULL, 'El documento solo trae su página de Facebook'),
            ('MOR', 'Morelos', 'Secretaría de Hacienda', 'https://www.morelos.gob.mx/inicio/secretaria-de-hacienda', NULL),
            ('NAY', 'Nayarit', 'Secretaría de Administración y Finanzas', 'https://www.hacienda-nayarit.gob.mx/', NULL),
            ('NLE', 'Nuevo León', 'Tesorería Virtual', 'https://egobierno.nl.gob.mx/', NULL),
            ('OAX', 'Oaxaca', 'Secretaría de Finanzas (SEFIN)', 'https://www.finanzasoaxaca.gob.mx/', NULL),
            ('PUE', 'Puebla', 'Portal de Pagos en Línea', 'https://rl.puebla.gob.mx/', NULL),
            ('QUE', 'Querétaro', 'Portal Tributario', 'https://queretaro.gob.mx/web/educacion/portal-tributario', 'La ruta dice educacion; confirmar'),
            ('ROO', 'Quintana Roo', 'Servicio de Administración Tributaria (SATQ)', 'https://satq.qroo.gob.mx/', NULL),
            ('SLP', 'San Luis Potosí', 'Secretaría de Finanzas', 'https://www.slpfinanzas.gob.mx/', 'No respondió el 11/12/2026'),
            ('SIN', 'Sinaloa', 'Portal Ciudadano (Trámites y Pagos)', 'https://ciudadano.sinaloa.gob.mx/', NULL),
            ('SON', 'Sonora', 'Hacienda Sonora', 'https://hacienda.sonora.gob.mx/', NULL),
            ('TAB', 'Tabasco', 'Secretaría de Finanzas', 'https://tabasco.gob.mx/finanzas', NULL),
            ('TAM', 'Tamaulipas', 'Secretaría de Finanzas', 'https://finanzas.tamaulipas.gob.mx/', NULL),
            ('TLA', 'Tlaxcala', 'Secretaría de Finanzas', NULL, 'El documento no trae liga'),
            ('VER', 'Veracruz', 'Oficina Virtual de Hacienda (OVH)', 'https://www.ovh.gob.mx/', NULL),
            ('YUC', 'Yucatán', 'Agencia de Administración Fiscal (AAFY)', 'https://aafy.yucatan.gob.mx/', NULL),
            ('ZAC', 'Zacatecas', 'Secretaría de Finanzas (SEFIN)', 'https://sefin.zacatecas.gob.mx/tramites-y-servicios/', NULL)
        ON CONFLICT (clave_estado) DO NOTHING;

        INSERT INTO isn_tasas (clave_estado, vigente_desde, tipo, tasa, adicional_pct, periodicidad, dia_vencimiento, notas, verificada, fuente) VALUES
            ('AGU', '2026-01-01', 'FIJA', 0.02500, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('BCN', '2026-01-01', 'FIJA', 0.04250, 0, 'MENSUAL', 17, 'Incluye sobretasa educativa', FALSE, 'Documento 11/12/2026'),
            ('BCS', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('CAM', '2026-01-01', 'FIJA', 0.03000, 0.33000, 'MENSUAL', 17, 'Adicional de 33% sobre el impuesto (efectiva ~3.99%)', FALSE, 'Documento 11/12/2026'),
            ('CHP', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, 'Sobretasa de fomento educativo por confirmar', FALSE, 'Documento 11/12/2026'),
            ('CHH', '2026-01-01', 'FIJA', 0.04000, 0, 'MENSUAL', 15, 'Tasa transitoria 2026-2027', FALSE, 'Documento 11/12/2026'),
            ('CMX', '2026-01-01', 'FIJA', 0.04000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('COA', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('COL', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('DUR', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, 'Adicional de fomento educativo por confirmar', FALSE, 'Documento 11/12/2026'),
            ('GUA', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 22, NULL, FALSE, 'Documento 11/12/2026'),
            ('GRO', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, 'Adicionales locales por confirmar', FALSE, 'Documento 11/12/2026'),
            ('HID', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('JAL', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('MEX', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 10, NULL, FALSE, 'Documento 11/12/2026'),
            ('MIC', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('MOR', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('NAY', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 10, 'Adicionales estatales por confirmar', FALSE, 'Documento 11/12/2026'),
            ('NLE', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('OAX', '2026-01-01', 'FIJA', 0.03000, 0, 'BIMESTRAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('PUE', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('QUE', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 22, NULL, FALSE, 'Documento 11/12/2026'),
            ('ROO', '2026-01-01', 'FIJA', 0.04000, 0, 'MENSUAL', 10, NULL, FALSE, 'Documento 11/12/2026'),
            ('SLP', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 15, NULL, FALSE, 'Documento 11/12/2026'),
            ('SIN', '2026-01-01', 'TRAMOS', NULL, 0, 'MENSUAL', 17, 'Tasa del tramo sobre el total mensual por RFC', TRUE, 'Art. 18 LHES'),
            ('SON', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, 'Sobretasas por confirmar', FALSE, 'Documento 11/12/2026'),
            ('TAB', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('TAM', '2026-01-01', 'FIJA', 0.04000, 0, 'MENSUAL', 15, NULL, FALSE, 'Documento 11/12/2026'),
            ('TLA', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('VER', '2026-01-01', 'FIJA', 0.03000, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026'),
            ('YUC', '2026-01-01', 'FIJA', 0.03750, 0, 'MENSUAL', 10, NULL, FALSE, 'Documento 11/12/2026'),
            ('ZAC', '2026-01-01', 'FIJA', 0.03500, 0, 'MENSUAL', 17, NULL, FALSE, 'Documento 11/12/2026')
        ON CONFLICT (clave_estado, vigente_desde) DO NOTHING;

        INSERT INTO isn_tramos (clave_estado, vigente_desde, limite_inferior, limite_superior, tasa) VALUES
            ('SIN', '2026-01-01', 0.00, 500000.00, 0.02400),
            ('SIN', '2026-01-01', 500000.01, 700000.00, 0.02600),
            ('SIN', '2026-01-01', 700000.01, 900000.00, 0.02800),
            ('SIN', '2026-01-01', 900000.01, NULL, 0.03000)
        ON CONFLICT (clave_estado, vigente_desde, limite_inferior) DO NOTHING;

        -- PTU, prima de antigüedad, separación, indemnizaciones, jubilaciones y pensiones; se quitan o ponen por estado.
        INSERT INTO isn_percepciones_excluidas (clave_estado, tipo_percepcion) VALUES
            ('*', '003'), ('*', '022'), ('*', '023'), ('*', '025'), ('*', '039'), ('*', '044')
        ON CONFLICT (clave_estado, tipo_percepcion) DO NOTHING;";
}
