using System.IO.Compression;
using System.Text;
using System.Text.Json;
using CFDIManager.Web.Services.Respaldo;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace CFDIManager.Web.Services.Migracion;

/// <summary>
/// Arma el paquete de migración (Herramientas → Migración): las empresas elegidas con sus CFDI, metadatos, SINUBE,
/// configuración, archivos de Storage, contraseñas guardadas y los usuarios que las usan, para importarlas en otro
/// CFDI Manager (el servidor) con <see cref="ImportacionMigracionService"/>. No cambia nada en este equipo.
/// </summary>
public sealed class ExportacionMigracionService(IConfiguration configuracion, IDataProtectionProvider proteccion,
    ILogger<ExportacionMigracionService> log)
{
    private readonly SemaphoreSlim _candado = new(1, 1);

    public bool EnCurso { get; private set; }

    public string Paso { get; private set; } = "";

    public event Action? Cambio;

    /// <summary>
    /// Tablas en el orden en que se importan. {E}: ids de las empresas; {C}: CFDI de esas empresas; {U}: usuarios del
    /// paquete. Las que no existen en esta base se omiten.
    /// </summary>
    internal static readonly (string Tabla, string Filtro)[] Tablas =
    [
        ("empresas", "empresa_id = ANY({E})"),
        ("empresas_sat", "empresa_id = ANY({E})"),
        ("empresas_sinube", "empresa_id = ANY({E})"),
        ("personas_fiscales", "persona_id IN (SELECT emisor_id FROM cfdi WHERE empresa_id = ANY({E}) UNION SELECT receptor_id FROM cfdi WHERE empresa_id = ANY({E}))"),
        ("cfdi", "empresa_id = ANY({E})"),
        ("cfdi_conceptos", "cfdi_id IN ({C})"),
        ("cfdi_impuestos", "concepto_id IN (SELECT concepto_id FROM cfdi_conceptos WHERE cfdi_id IN ({C}))"),
        ("cfdi_impuestos_globales", "cfdi_id IN ({C})"),
        ("cfdi_relacionados", "cfdi_id IN ({C})"),
        ("cfdi_pagos_doctos", "cfdi_id IN ({C})"),
        ("nomina_recibos", "cfdi_id IN ({C})"),
        ("nomina_percepciones", "cfdi_id IN ({C})"),
        ("cfdi_verificados", "cfdi_id IN ({C})"),
        ("archivos_cfdi", "cfdi_id IN ({C})"),
        ("retenciones", "empresa_id = ANY({E})"),
        ("sat_metadatos", "empresa_id = ANY({E})"),
        ("sat_metadatos_periodos", "empresa_id = ANY({E})"),
        ("sat_cierres", "empresa_id = ANY({E})"),
        ("sat_descargas", "empresa_id = ANY({E})"),
        ("sinube_envios", "empresa_id = ANY({E})"),
        ("diot_proveedores", "empresa_id = ANY({E})"),
        ("iva_saldo_inicial", "empresa_id = ANY({E})"),
        ("storage_archivos", "empresa_id = ANY({E})"),
        ("correos_enviados", "empresa_id = ANY({E})"),
        ("configuracion_app", $"clave ~ '{ConfiguracionPorEmpresa.Patron}' AND split_part(clave, ':', 2)::bigint = ANY({{E}})"),
        ("usuarios", "usuario_id = ANY({U})"),
        ("usuario_tareas_denegadas", "usuario_id = ANY({U})"),
        ("usuario_empresas", "usuario_id = ANY({U}) AND empresa_id = ANY({E})")
    ];

    /// <summary>Parámetros de sesión para que el texto de COPY sea igual en los dos equipos.</summary>
    internal const string SesionCopia =
        "SET DateStyle = 'ISO, YMD'; SET IntervalStyle = 'postgres'; SET bytea_output = 'hex'; SET extra_float_digits = 3;";

    public sealed record EmpresaElegible(long Id, string Rfc, string Nombre, int Cfdi);

    public List<EmpresaElegible> Empresas()
    {
        using var cn = new NpgsqlConnection(ConexionPostgres.Cadena(configuracion));
        cn.Open();
        using var cmd = new NpgsqlCommand("""
            SELECT e.empresa_id, e.rfc, COALESCE(NULLIF(e.nombre_corto, ''), e.razon_social),
                   (SELECT COUNT(*) FROM cfdi c WHERE c.empresa_id = e.empresa_id)::int
            FROM empresas e ORDER BY 3;
            """, cn);
        using NpgsqlDataReader dr = cmd.ExecuteReader();
        var lista = new List<EmpresaElegible>();
        while (dr.Read())
            lista.Add(new EmpresaElegible(dr.GetInt64(0), dr.GetString(1), dr.GetString(2), dr.GetInt32(3)));
        return lista;
    }

    /// <summary>Arma el ZIP en <paramref name="carpeta"/> y devuelve su ruta.</summary>
    public async Task<string> ExportarAsync(IReadOnlyCollection<long> empresas, string carpeta, string contrasena, CancellationToken ct)
    {
        if (empresas.Count == 0)
            throw new InvalidOperationException("Elige al menos una empresa.");
        if (contrasena.Length < 8)
            throw new InvalidOperationException("La contraseña del paquete debe tener al menos 8 caracteres.");
        if (!await _candado.WaitAsync(0, ct))
            throw new InvalidOperationException("Ya se está generando un paquete.");

        EnCurso = true;
        string equipo = Environment.MachineName;
        string nombre = $"{ManifiestoMigracion.PrefijoNombre}{equipo}_{DateTime.Now:yyyy-MM-dd_HHmm}.zip";
        string temporal = CarpetaStorage.Ruta("Temporal", $"migracion-{Guid.NewGuid():N}");
        string zip = Path.Combine(temporal, nombre);

        try
        {
            Directory.CreateDirectory(carpeta);
            Directory.CreateDirectory(temporal);

            await using var cn = new NpgsqlConnection(ConexionPostgres.Cadena(configuracion));
            await cn.OpenAsync(ct);
            await Ejecutar(cn, SesionCopia, ct);

            string e = $"ARRAY[{string.Join(',', empresas)}]::bigint[]";
            List<EmpresaPaquete> listaEmpresas = await LeerEmpresasAsync(cn, e, ct);
            if (listaEmpresas.Count != empresas.Count)
                throw new InvalidOperationException("Alguna de las empresas elegidas ya no existe.");

            List<UsuarioPaquete> usuarios = await LeerUsuariosAsync(cn, e, ct);
            string u = $"ARRAY[{string.Join(',', usuarios.Select(x => x.Id).DefaultIfEmpty(-1))}]::bigint[]";
            string c = $"SELECT cfdi_id FROM cfdi WHERE empresa_id = ANY({e})";
            HashSet<string> existentes = await TablasAsync(cn, ct);
            var avisos = new List<string>();
            var conteos = new Dictionary<string, int>();

            var rutas = new RutasMigracion(CarpetaStorage.Raiz, listaEmpresas.ToDictionary(x => x.Id, x => x.CarpetaXml));
            var referidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int fuera = 0;

            using (ZipArchive archivo = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach ((string tabla, string filtro) in Tablas)
                {
                    if (!existentes.Contains(tabla))
                        continue;

                    Avance($"Leyendo {tabla}…");
                    string where = filtro.Replace("{E}", e).Replace("{C}", c).Replace("{U}", u);
                    (int filas, int sinRuta) = await VolcarTablaAsync(cn, archivo, tabla, where, rutas, referidas, ct);
                    conteos[tabla] = filas;
                    fuera += sinRuta;
                }

                // Roles por nombre: el id de cada rol cambia entre instalaciones.
                conteos["usuario_roles"] = await VolcarConsultaAsync(cn, archivo, "usuario_roles",
                    $"SELECT ur.usuario_id, r.nombre_normalizado AS rol FROM usuario_roles ur JOIN roles r ON r.rol_id = ur.rol_id WHERE ur.usuario_id = ANY({u})", ct);

                Avance("Leyendo las contraseñas guardadas…");
                Dictionary<string, string> secretos = await LeerSecretosAsync(cn, e, existentes, avisos, ct);
                using (Stream s = archivo.CreateEntry(ManifiestoMigracion.ArchivoSecretos, CompressionLevel.NoCompression).Open())
                    s.Write(LlavesRespaldo.Cifrar(JsonSerializer.SerializeToUtf8Bytes(secretos), contrasena));

                Avance("Comprimiendo los archivos (XML, e.firma, CIF…)…");
                (int archivos, long bytes) = await Task.Run(() => AgregarArchivos(archivo, listaEmpresas, rutas, referidas, ct), ct);

                if (fuera > 0)
                    avisos.Add($"{fuera:N0} rutas guardadas en la base apuntan fuera de Storage y de la carpeta de XML; esos archivos no van en el paquete.");

                var manifiesto = new ManifiestoMigracion(ManifiestoMigracion.FormatoActual, Guid.NewGuid(), RespaldoService.VersionApp, equipo,
                    DateTime.Now, CarpetaStorage.Raiz.TrimEnd('\\'), listaEmpresas, usuarios, conteos, archivos, bytes, secretos.Count > 0, avisos);

                using Stream m = archivo.CreateEntry(ManifiestoMigracion.Archivo).Open();
                JsonSerializer.Serialize(m, manifiesto, new JsonSerializerOptions { WriteIndented = true });
            }

            // Se arma en Temporal y se mueve completo (OneDrive no sube un ZIP a medias).
            Avance("Copiando el paquete a la carpeta…");
            string destino = Path.Combine(carpeta, nombre);
            File.Move(zip, destino, overwrite: true);
            log.LogInformation("Paquete de migración {Archivo}: {Empresas} empresas, {Usuarios} usuarios.", destino, listaEmpresas.Count, usuarios.Count);
            return destino;
        }
        finally
        {
            try
            {
                if (Directory.Exists(temporal))
                    Directory.Delete(temporal, recursive: true);
            }
            catch (IOException)
            {
            }

            EnCurso = false;
            Paso = "";
            _candado.Release();
            Cambio?.Invoke();
        }
    }

    private void Avance(string paso)
    {
        Paso = paso;
        Cambio?.Invoke();
    }

    private static async Task Ejecutar(NpgsqlConnection cn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, cn);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<HashSet<string>> TablasAsync(NpgsqlConnection cn, CancellationToken ct)
    {
        var tablas = new HashSet<string>();
        await using var cmd = new NpgsqlCommand(
            "SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE';", cn);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
            tablas.Add(dr.GetString(0));
        return tablas;
    }

    internal static async Task<List<string>> ColumnasAsync(NpgsqlConnection cn, string tabla, CancellationToken ct)
    {
        var columnas = new List<string>();
        await using var cmd = new NpgsqlCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = 'public' AND table_name = @t ORDER BY ordinal_position;", cn);
        cmd.Parameters.AddWithValue("t", tabla);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
            columnas.Add(dr.GetString(0));
        return columnas;
    }

    /// <summary>Columnas con rutas de archivos: texto con "ruta" en el nombre o xml_path (igual que la restauración).</summary>
    internal static bool EsRuta(string columna) =>
        columna.Contains("ruta", StringComparison.OrdinalIgnoreCase) || columna == "xml_path";

    private static async Task<List<EmpresaPaquete>> LeerEmpresasAsync(NpgsqlConnection cn, string e, CancellationToken ct)
    {
        var lista = new List<EmpresaPaquete>();
        await using var cmd = new NpgsqlCommand($"""
            SELECT e.empresa_id, e.rfc, e.razon_social, COALESCE(e.nombre_corto, ''), COALESCE(e.ruta_xml, ''),
                   (SELECT COUNT(*) FROM cfdi c WHERE c.empresa_id = e.empresa_id)::int
            FROM empresas e WHERE e.empresa_id = ANY({e}) ORDER BY e.empresa_id;
            """, cn);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
        {
            string rfc = dr.GetString(1).Trim().ToUpperInvariant();
            lista.Add(new EmpresaPaquete(dr.GetInt64(0), rfc, dr.GetString(2), dr.GetString(3),
                CarpetaXml(dr.GetString(4), rfc), dr.GetInt32(5)));
        }
        return lista;
    }

    /// <summary>Carpeta de XML de una empresa: la de Empresas o Storage\XML\RFC (como ImportacionXmlService).</summary>
    internal static string CarpetaXml(string? rutaXml, string rfc) =>
        CarpetaStorage.Resolver(string.IsNullOrWhiteSpace(rutaXml) ? Path.Combine("Storage", "XML", rfc) : rutaXml.Trim());

    /// <summary>
    /// Usuarios que usan esas empresas: los asignados a alguna y los administradores (que en esta instalación las ven todas).
    /// </summary>
    private static async Task<List<UsuarioPaquete>> LeerUsuariosAsync(NpgsqlConnection cn, string e, CancellationToken ct)
    {
        var lista = new List<UsuarioPaquete>();
        await using var cmd = new NpgsqlCommand($"""
            SELECT u.usuario_id, u.nombre_usuario, u.nombre_completo, u.email, u.activo,
                   ARRAY(SELECT r.nombre_normalizado FROM usuario_roles ur JOIN roles r ON r.rol_id = ur.rol_id WHERE ur.usuario_id = u.usuario_id),
                   ARRAY(SELECT ue.empresa_id FROM usuario_empresas ue WHERE ue.usuario_id = u.usuario_id AND ue.empresa_id = ANY({e}))
            FROM usuarios u
            WHERE EXISTS (SELECT 1 FROM usuario_empresas ue WHERE ue.usuario_id = u.usuario_id AND ue.empresa_id = ANY({e}))
               OR EXISTS (SELECT 1 FROM usuario_roles ur JOIN roles r ON r.rol_id = ur.rol_id
                          WHERE ur.usuario_id = u.usuario_id AND r.nombre_normalizado = 'ADMINISTRADOR')
            ORDER BY u.usuario_id;
            """, cn);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
        {
            lista.Add(new UsuarioPaquete(dr.GetInt64(0), dr.GetString(1), dr.GetString(2), dr.GetString(3), dr.GetBoolean(4),
                [.. dr.GetFieldValue<string[]>(5)], [.. dr.GetFieldValue<long[]>(6)]));
        }
        return lista;
    }

    /// <summary>
    /// tablas/{tabla}.tsv: primer renglón con los nombres de columna y después el texto de COPY. Las contraseñas
    /// cifradas van vacías (viajan aparte). Junta las rutas de archivos para incluir esos archivos.
    /// </summary>
    private static async Task<(int Filas, int FueraDeStorage)> VolcarTablaAsync(NpgsqlConnection cn, ZipArchive archivo, string tabla,
        string where, RutasMigracion rutas, HashSet<string> referidas, CancellationToken ct)
    {
        List<string> columnas = await ColumnasAsync(cn, tabla, ct);
        string select = string.Join(", ", columnas.Select(c => SecretosMigracion.EsSecreta(tabla, c) ? $"NULL AS \"{c}\"" : $"\"{c}\""));
        var indices = columnas.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
        List<string> conRuta = columnas.Where(EsRuta).ToList();
        int filas = 0, fuera = 0;

        ZipArchiveEntry entrada = archivo.CreateEntry(ManifiestoMigracion.CarpetaTablas + tabla + ".tsv", CompressionLevel.Optimal);
        await using Stream s = entrada.Open();
        await using var escritor = new StreamWriter(s, new UTF8Encoding(false)) { NewLine = "\n" };
        await escritor.WriteLineAsync(string.Join('\t', columnas));

        using TextReader lector = await cn.BeginTextExportAsync($"COPY (SELECT {select} FROM \"{tabla}\" WHERE {where}) TO STDOUT", ct);
        while (await lector.ReadLineAsync(ct) is string linea)
        {
            await escritor.WriteLineAsync(linea);
            filas++;

            if (conRuta.Count == 0)
                continue;

            var fila = new Fila(indices, linea.Split('\t'));
            foreach (string columna in conRuta)
            {
                string? ruta = fila[columna];
                if (string.IsNullOrWhiteSpace(ruta))
                    continue;

                string? logica = rutas.Logica(ruta, CarpetaStorage.Resolver);
                if (logica is null)
                    fuera++;
                else if (Path.HasExtension(ruta))
                    referidas.Add(CarpetaStorage.Resolver(ruta));
            }
        }

        return (filas, fuera);
    }

    private static async Task<int> VolcarConsultaAsync(NpgsqlConnection cn, ZipArchive archivo, string nombre, string consulta, CancellationToken ct)
    {
        int filas = 0;
        ZipArchiveEntry entrada = archivo.CreateEntry(ManifiestoMigracion.CarpetaTablas + nombre + ".tsv", CompressionLevel.Optimal);
        await using Stream s = entrada.Open();
        await using var escritor = new StreamWriter(s, new UTF8Encoding(false)) { NewLine = "\n" };

        await using (var cmd = new NpgsqlCommand($"SELECT * FROM ({consulta}) q LIMIT 0", cn))
        await using (NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct))
            await escritor.WriteLineAsync(string.Join('\t', Enumerable.Range(0, dr.FieldCount).Select(dr.GetName)));

        using TextReader lector = await cn.BeginTextExportAsync($"COPY ({consulta}) TO STDOUT", ct);
        while (await lector.ReadLineAsync(ct) is string linea)
        {
            await escritor.WriteLineAsync(linea);
            filas++;
        }

        return filas;
    }

    /// <summary>CIEC, contraseña de la e.firma y de SINUBE, descifradas con las llaves de esta instalación.</summary>
    private async Task<Dictionary<string, string>> LeerSecretosAsync(NpgsqlConnection cn, string e, HashSet<string> existentes,
        List<string> avisos, CancellationToken ct)
    {
        var secretos = new Dictionary<string, string>();
        var ilegibles = new List<string>();

        foreach ((string tabla, string columna, string proposito) in SecretosMigracion.Columnas)
        {
            if (!existentes.Contains(tabla))
                continue;

            IDataProtector protector = proteccion.CreateProtector(proposito);
            await using var cmd = new NpgsqlCommand(
                $"SELECT t.empresa_id, t.\"{columna}\", e.rfc FROM \"{tabla}\" t JOIN empresas e ON e.empresa_id = t.empresa_id WHERE t.empresa_id = ANY({e}) AND COALESCE(t.\"{columna}\", '') <> '';", cn);
            await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
            while (await dr.ReadAsync(ct))
            {
                string guardada = dr.GetString(1);
                try
                {
                    secretos[SecretosMigracion.Clave(tabla, columna, dr.GetInt64(0))] = guardada.StartsWith(SecretosMigracion.Prefijo)
                        ? protector.Unprotect(guardada[SecretosMigracion.Prefijo.Length..])
                        : guardada;
                }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    ilegibles.Add($"{dr.GetString(2)} ({columna})");
                }
            }
        }

        if (ilegibles.Count > 0)
            avisos.Add($"No se pudieron leer estas contraseñas guardadas; habrá que capturarlas en el servidor: {string.Join(", ", ilegibles)}.");

        return secretos;
    }

    /// <summary>
    /// archivos/{ruta lógica}: la carpeta de XML de cada empresa, sus carpetas por id en Storage (e.firma, CIF,
    /// archivos del SAT…), su logo y XML de Azulejeras, y cualquier otro archivo de Storage que la base mencione.
    /// </summary>
    private static (int Archivos, long Bytes) AgregarArchivos(ZipArchive archivo, List<EmpresaPaquete> empresas, RutasMigracion rutas,
        HashSet<string> referidas, CancellationToken ct)
    {
        var candidatos = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Carpeta(string ruta)
        {
            if (Directory.Exists(ruta))
                candidatos.UnionWith(Directory.EnumerateFiles(ruta, "*", SearchOption.AllDirectories));
        }

        foreach (EmpresaPaquete empresa in empresas)
        {
            Carpeta(empresa.CarpetaXml);
            foreach (string porId in RutasMigracion.CarpetasPorId)
                Carpeta(CarpetaStorage.Ruta(porId, empresa.Id.ToString()));
            Carpeta(CarpetaStorage.Ruta("Azulejeras", empresa.Rfc));

            string logos = CarpetaStorage.Ruta("Logos");
            if (Directory.Exists(logos))
                candidatos.UnionWith(Directory.EnumerateFiles(logos, empresa.Rfc + ".*"));
        }

        candidatos.UnionWith(referidas.Where(File.Exists));

        var agregados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long bytes = 0;

        foreach (string ruta in candidatos)
        {
            ct.ThrowIfCancellationRequested();

            if (rutas.Logica(ruta, r => r) is not string logica || !agregados.Add(logica))
                continue;

            try
            {
                archivo.CreateEntryFromFile(ruta, ManifiestoMigracion.CarpetaArchivos + logica, CompressionLevel.Fastest);
                bytes += new FileInfo(ruta).Length;
            }
            catch (IOException)
            {
                agregados.Remove(logica); // en uso en ese momento
            }
        }

        return (agregados.Count, bytes);
    }
}
