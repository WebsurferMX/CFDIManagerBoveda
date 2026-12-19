using CFDIParser.Models;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace CFDIParser.Services;

public partial class PostgreSqlRepository
{
    /// <summary>Catálogo de trabajadores importado del sistema de nómina, por RFC del patrón.</summary>
    public void AsegurarEmpleadosNomina()
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            CREATE TABLE IF NOT EXISTS nomina_empleados (
                rfc_patron VARCHAR(13) NOT NULL,
                rfc VARCHAR(13) NOT NULL,
                curp VARCHAR(18) NOT NULL DEFAULT '',
                num_empleado VARCHAR(30) NOT NULL DEFAULT '',
                nombre VARCHAR(300) NOT NULL DEFAULT '',
                nss VARCHAR(20) NOT NULL DEFAULT '',
                registro_patronal VARCHAR(20) NOT NULL DEFAULT '',
                departamento VARCHAR(150) NOT NULL DEFAULT '',
                puesto VARCHAR(150) NOT NULL DEFAULT '',
                fecha_ingreso DATE,
                activo BOOLEAN NOT NULL DEFAULT TRUE,
                salario_diario NUMERIC(18,4),
                salario_mensual NUMERIC(18,4),
                salario_integrado NUMERIC(18,4),
                actualizado TIMESTAMP NOT NULL DEFAULT NOW(),
                PRIMARY KEY (rfc_patron, rfc)
            );
            CREATE INDEX IF NOT EXISTS ix_nomina_empleados_curp ON nomina_empleados (rfc_patron, curp);
            ALTER TABLE nomina_empleados ADD COLUMN IF NOT EXISTS datos JSONB;", conn);
        cmd.ExecuteNonQuery();
    }

    /// <summary>Alta o actualización de los trabajadores del patrón (los que no vienen en el archivo se conservan).</summary>
    public int GuardarEmpleadosNomina(string rfcPatron, IReadOnlyCollection<EmpleadoNominaDto> empleados)
    {
        AsegurarEmpleadosNomina();

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();
        using NpgsqlTransaction tx = conn.BeginTransaction();

        int guardados = 0;
        foreach (EmpleadoNominaDto e in empleados)
        {
            using var cmd = new NpgsqlCommand(@"
                INSERT INTO nomina_empleados (rfc_patron, rfc, curp, num_empleado, nombre, nss, registro_patronal,
                    departamento, puesto, fecha_ingreso, activo, salario_diario, salario_mensual, salario_integrado, datos, actualizado)
                VALUES (@patron, @rfc, @curp, @num, @nombre, @nss, @registro, @depto, @puesto, @ingreso, @activo,
                    @diario, @mensual, @integrado, @datos, NOW())
                ON CONFLICT (rfc_patron, rfc) DO UPDATE SET
                    curp = EXCLUDED.curp, num_empleado = EXCLUDED.num_empleado, nombre = EXCLUDED.nombre,
                    nss = EXCLUDED.nss, registro_patronal = EXCLUDED.registro_patronal,
                    departamento = EXCLUDED.departamento, puesto = EXCLUDED.puesto,
                    fecha_ingreso = EXCLUDED.fecha_ingreso, activo = EXCLUDED.activo,
                    salario_diario = EXCLUDED.salario_diario, salario_mensual = EXCLUDED.salario_mensual,
                    salario_integrado = EXCLUDED.salario_integrado,
                    datos = COALESCE(EXCLUDED.datos, nomina_empleados.datos), actualizado = NOW();", conn, tx);
            cmd.Parameters.AddWithValue("patron", rfcPatron.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("rfc", e.Rfc.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("curp", e.Curp.Trim().ToUpperInvariant());
            cmd.Parameters.AddWithValue("num", e.NumEmpleado);
            cmd.Parameters.AddWithValue("nombre", e.Nombre);
            cmd.Parameters.AddWithValue("nss", e.Nss);
            cmd.Parameters.AddWithValue("registro", e.RegistroPatronal);
            cmd.Parameters.AddWithValue("depto", e.Departamento);
            cmd.Parameters.AddWithValue("puesto", e.Puesto);
            cmd.Parameters.AddWithValue("ingreso", (object?)e.FechaIngreso?.Date ?? DBNull.Value);
            cmd.Parameters.AddWithValue("activo", e.Activo);
            cmd.Parameters.AddWithValue("diario", (object?)e.SalarioDiario ?? DBNull.Value);
            cmd.Parameters.AddWithValue("mensual", (object?)e.SalarioMensual ?? DBNull.Value);
            cmd.Parameters.AddWithValue("integrado", (object?)e.SalarioIntegrado ?? DBNull.Value);
            cmd.Parameters.Add(new NpgsqlParameter("datos", NpgsqlDbType.Jsonb)
                { Value = e.Datos.Count > 0 ? JsonSerializer.Serialize(e.Datos) : DBNull.Value });
            guardados += cmd.ExecuteNonQuery();
        }

        tx.Commit();
        return guardados;
    }

    /// <summary>Trabajadores importados de los patrones indicados (todos si la lista viene vacía).</summary>
    public List<EmpleadoNominaDto> ObtenerEmpleadosNomina(IReadOnlyCollection<string> rfcsPatron)
    {
        AsegurarEmpleadosNomina();

        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT rfc_patron, rfc, curp, num_empleado, nombre, nss, registro_patronal, departamento, puesto,
                   fecha_ingreso, activo, salario_diario, salario_mensual, salario_integrado, actualizado, datos::text
            FROM nomina_empleados
            WHERE cardinality(@patrones) = 0 OR rfc_patron = ANY(@patrones)
            ORDER BY rfc_patron, nombre;", conn);
        cmd.Parameters.AddWithValue("patrones", rfcsPatron.Select(r => r.Trim().ToUpperInvariant()).Distinct().ToArray());

        var lista = new List<EmpleadoNominaDto>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
        {
            lista.Add(new EmpleadoNominaDto
            {
                RfcPatron = dr.GetString(0),
                Rfc = dr.GetString(1),
                Curp = dr.GetString(2),
                NumEmpleado = dr.GetString(3),
                Nombre = dr.GetString(4),
                Nss = dr.GetString(5),
                RegistroPatronal = dr.GetString(6),
                Departamento = dr.GetString(7),
                Puesto = dr.GetString(8),
                FechaIngreso = dr.IsDBNull(9) ? null : dr.GetDateTime(9),
                Activo = dr.GetBoolean(10),
                SalarioDiario = dr.IsDBNull(11) ? null : dr.GetDecimal(11),
                SalarioMensual = dr.IsDBNull(12) ? null : dr.GetDecimal(12),
                SalarioIntegrado = dr.IsDBNull(13) ? null : dr.GetDecimal(13),
                Actualizado = dr.GetDateTime(14),
                Datos = dr.IsDBNull(15) ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(dr.GetString(15)) ?? []
            });
        }

        return lista;
    }

    /// <summary>RFC de los trabajadores a los que la empresa les ha timbrado nómina (en mayúsculas).</summary>
    public HashSet<string> ObtenerRfcsTrabajadoresNomina(long empresaId)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT DISTINCT UPPER(r.rfc)
            FROM cfdi c
            JOIN personas_fiscales r ON r.persona_id = c.receptor_id
            WHERE c.empresa_id = @empresa AND c.clasificacion = 'EMITIDO' AND c.tipo_cfdi = 'N';", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);

        var rfcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            rfcs.Add(dr.GetString(0));
        return rfcs;
    }

    /// <summary>
    /// Últimos recibos de nómina vigentes (no cancelados) que la empresa le timbró a cada trabajador, hasta
    /// <paramref name="porTrabajador"/> por trabajador, del más reciente al más antiguo por fecha de pago (o de emisión
    /// si no está leída): RFC del trabajador en mayúsculas, fecha y ruta del XML.
    /// </summary>
    public List<(string Rfc, DateTime Fecha, string RutaXml)> ObtenerUltimosRecibosNomina(long empresaId, int porTrabajador)
    {
        using var conn = new NpgsqlConnection(_connectionString);
        conn.Open();

        using var cmd = new NpgsqlCommand(@"
            SELECT rfc, fecha, ruta_xml
            FROM (
                SELECT UPPER(r.rfc) AS rfc, COALESCE(c.fecha_pago_nomina, c.fecha_emision::date) AS fecha, c.ruta_xml,
                       ROW_NUMBER() OVER (PARTITION BY UPPER(r.rfc)
                                          ORDER BY COALESCE(c.fecha_pago_nomina, c.fecha_emision::date) DESC, c.fecha_emision DESC) AS n
                FROM cfdi c
                JOIN personas_fiscales r ON r.persona_id = c.receptor_id
                WHERE c.empresa_id = @empresa AND c.clasificacion = 'EMITIDO' AND c.tipo_cfdi = 'N'
                  AND COALESCE(c.ruta_xml, '') <> '' AND COALESCE(c.estado_sat, '') NOT ILIKE 'cancel%'
            ) t
            WHERE n <= @por
            ORDER BY rfc, n;", conn);
        cmd.Parameters.AddWithValue("empresa", empresaId);
        cmd.Parameters.AddWithValue("por", porTrabajador);

        var lista = new List<(string, DateTime, string)>();
        using var dr = cmd.ExecuteReader();
        while (dr.Read())
            lista.Add((dr.GetString(0), dr.GetDateTime(1), dr.GetString(2)));
        return lista;
    }
}
