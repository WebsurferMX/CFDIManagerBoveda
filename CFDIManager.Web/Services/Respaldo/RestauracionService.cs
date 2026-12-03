using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using CFDIManager.Web.Services.Seguridad;
using Npgsql;

namespace CFDIManager.Web.Services.Respaldo;

/// <summary>Un ZIP de respaldo encontrado en una carpeta, con lo que dice su respaldo.json (los anteriores no lo traen).</summary>
public sealed record InfoRespaldo(string Archivo, long Tamano, DateTime Modificado, ManifiestoRespaldo? Manifiesto, bool TieneBase, bool TieneLlaves);

public sealed record ResultadoRestauracion(string Detalle, string? CarpetaAnterior);

/// <summary>
/// Restaura en la app de escritorio un respaldo de Herramientas (de esta u otra PC): reemplaza la base y Storage.
/// Primero lo que se puede deshacer (base en una base temporal, rutas corregidas, Storage actual apartado) y al final
/// el cambio de base y las llaves de cifrado. Después la app de escritorio reinicia la web.
/// </summary>
public sealed class RestauracionService(IServiceProvider servicios, IConfiguration configuracion, RespaldoService respaldos,
    ILogger<RestauracionService> log)
{
    private const string Respaldo = "cfdi_manager.backup";
    private readonly SemaphoreSlim _candado = new(1, 1);

    public bool EnCurso { get; private set; }

    public string Paso { get; private set; } = "";

    public event Action? Cambio;

    /// <summary>ZIP de respaldo en la carpeta y en sus subcarpetas Diarios y Mensuales, del más reciente al más antiguo.</summary>
    public List<InfoRespaldo> Buscar(string carpeta)
    {
        if (!Directory.Exists(carpeta))
            return [];

        return new[] { carpeta, Path.Combine(carpeta, "Diarios"), Path.Combine(carpeta, "Mensuales") }
            .Where(Directory.Exists)
            .SelectMany(c => Directory.EnumerateFiles(c, "*.zip"))
            .Select(Inspeccionar)
            .OfType<InfoRespaldo>()
            .Where(i => i.TieneBase)
            .OrderByDescending(i => i.Manifiesto?.Fecha ?? i.Modificado)
            .ToList();
    }

    public static InfoRespaldo? Inspeccionar(string zip)
    {
        try
        {
            var info = new FileInfo(zip);
            using ZipArchive archivo = ZipFile.OpenRead(zip);
            ManifiestoRespaldo? manifiesto = null;

            if (archivo.GetEntry(ManifiestoRespaldo.Archivo) is ZipArchiveEntry m)
            {
                using Stream s = m.Open();
                manifiesto = JsonSerializer.Deserialize<ManifiestoRespaldo>(s);
            }

            return new InfoRespaldo(zip, info.Length, info.LastWriteTime, manifiesto,
                archivo.GetEntry(Respaldo) is not null, archivo.GetEntry(LlavesRespaldo.Archivo) is not null);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Restaura el ZIP. Con contraseña importa las llaves de cifrado del respaldo (lanza si no es la correcta, antes de
    /// tocar nada); sin ella, la CIEC, SINUBE, el correo y la e.firma se vuelven a capturar.
    /// </summary>
    public async Task<ResultadoRestauracion> RestaurarAsync(string zip, string? contrasena, CancellationToken ct)
    {
        if (!ModoApp.Escritorio)
            throw new InvalidOperationException("Restaurar solo está disponible en la app de escritorio.");
        if (respaldos.EnCurso)
            throw new InvalidOperationException("Hay un respaldo en curso; espera a que termine.");
        if (!await _candado.WaitAsync(0, ct))
            throw new InvalidOperationException("Ya hay una restauración en curso.");

        EnCurso = true;
        var cadena = new NpgsqlConnectionStringBuilder(ConexionPostgres.Cadena(configuracion));
        string baseActual = cadena.Database ?? "cfdi_manager";
        string baseNueva = baseActual + "_restaurando";
        string raiz = CarpetaStorage.Raiz.TrimEnd('\\');
        string temporal = CarpetaStorage.Ruta("Temporal", $"restaurar-{Guid.NewGuid():N}");
        string? apartado = null;
        bool storageCambiado = false, baseCambiada = false;

        try
        {
            Directory.CreateDirectory(temporal);
            using ZipArchive archivo = ZipFile.OpenRead(zip);

            ManifiestoRespaldo? manifiesto = Inspeccionar(zip)?.Manifiesto;
            ZipArchiveEntry entradaBase = archivo.GetEntry(Respaldo)
                ?? throw new InvalidOperationException("Ese ZIP no es un respaldo de CFDI Manager (no trae la base de datos).");

            // 1. Llaves: si la contraseña no es la correcta, se detiene aquí sin haber tocado nada.
            List<XElement>? llaves = null;
            if (!string.IsNullOrEmpty(contrasena) && archivo.GetEntry(LlavesRespaldo.Archivo) is ZipArchiveEntry entradaLlaves)
            {
                Avance("Revisando la contraseña…");
                using var memoria = new MemoryStream();
                using (Stream s = entradaLlaves.Open())
                    await s.CopyToAsync(memoria, ct);
                llaves = LlavesRespaldo.Leer(memoria.ToArray(), contrasena);
            }

            // 2. La base del respaldo en una base aparte.
            Avance("Restaurando la base de datos…");
            string dump = Path.Combine(temporal, Respaldo);
            entradaBase.ExtractToFile(dump);
            await EjecutarAsync(cadena, "postgres", $"DROP DATABASE IF EXISTS \"{baseNueva}\" WITH (FORCE);", ct);
            await EjecutarAsync(cadena, "postgres", $"CREATE DATABASE \"{baseNueva}\" TEMPLATE template0;", ct);
            await PgRestoreAsync(cadena, baseNueva, dump, ct);
            File.Delete(dump);

            // 3. Rutas de los XML y de la e.firma guardadas con la carpeta de datos de la otra PC.
            string anterior = manifiesto?.Storage ?? await InferirStorageAsync(cadena, baseNueva, ct) ?? "";
            int rutas = 0;
            if (anterior.Length > 0 && !anterior.TrimEnd('\\').Equals(raiz, StringComparison.OrdinalIgnoreCase))
            {
                Avance("Actualizando las rutas de los archivos…");
                rutas = await ActualizarRutasAsync(cadena, baseNueva, anterior.TrimEnd('\\'), raiz, ct);
            }

            // 4. Storage: el actual se aparta (no se borra) y se extrae el del respaldo.
            Avance("Restaurando los archivos (XML, e.firmas…)…");
            apartado = ApartarStorage(raiz);
            storageCambiado = true;
            int archivos = await Task.Run(() => ExtraerStorage(archivo, raiz, ct), ct);

            // 5. Se cambia la base: desde aquí ya no hay vuelta atrás.
            Avance("Cambiando a la base restaurada…");
            NpgsqlConnection.ClearAllPools();
            await EjecutarAsync(cadena, "postgres", $"DROP DATABASE \"{baseActual}\" WITH (FORCE);", ct);
            await EjecutarAsync(cadena, "postgres", $"ALTER DATABASE \"{baseNueva}\" RENAME TO \"{baseActual}\";", ct);
            baseCambiada = true;

            // 6. Llaves del respaldo, protegidas con lo de esta PC.
            int importadas = 0;
            if (llaves is not null)
            {
                Avance("Importando las llaves de cifrado…");
                await QuitarLlavesAnterioresAsync(cadena, ct);
                importadas = LlavesRespaldo.Importar(servicios, llaves);
            }

            string origen = manifiesto is null ? Path.GetFileName(zip) : $"{manifiesto.Equipo} del {manifiesto.Fecha:dd/MM/yyyy HH:mm}";
            string detalle = $"Restaurado el respaldo de {origen}: base de datos y {archivos:N0} archivos." +
                (rutas > 0 ? $" {rutas:N0} rutas de archivos cambiadas a {raiz}." : "") +
                (importadas > 0 ? " Contraseñas guardadas (CIEC, SINUBE, correo, e.firma) incluidas."
                    : " Las contraseñas guardadas (CIEC, SINUBE, correo, e.firma) hay que volver a capturarlas.");

            log.LogInformation("Restauración correcta desde {Zip}: {Detalle} Storage anterior en {Apartado}.", zip, detalle, apartado);
            return new ResultadoRestauracion(detalle, apartado);
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Falló la restauración desde {Zip}.", zip);

            if (!baseCambiada)
            {
                if (storageCambiado && apartado is not null)
                    RegresarStorage(raiz, apartado);
                try { await EjecutarAsync(cadena, "postgres", $"DROP DATABASE IF EXISTS \"{baseNueva}\" WITH (FORCE);", CancellationToken.None); }
                catch (Exception) { }
            }

            throw new InvalidOperationException(baseCambiada
                ? $"La base y los archivos ya se restauraron, pero falló el último paso: {ex.Message}"
                : $"No se restauró; la información de esta PC quedó como estaba. {ex.Message}", ex);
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

    private static async Task EjecutarAsync(NpgsqlConnectionStringBuilder cadena, string baseDatos, string sql, CancellationToken ct)
    {
        var c = new NpgsqlConnectionStringBuilder(cadena.ConnectionString) { Database = baseDatos, Pooling = false };
        await using var cn = new NpgsqlConnection(c.ConnectionString);
        await cn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(sql, cn) { CommandTimeout = 300 };
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private async Task PgRestoreAsync(NpgsqlConnectionStringBuilder cadena, string baseDatos, string dump, CancellationToken ct)
    {
        string pgRestore = Path.Combine(Path.GetDirectoryName(RespaldoService.RutaPgDump(configuracion))!, "pg_restore.exe");
        if (!File.Exists(pgRestore))
            throw new InvalidOperationException($"No se encontró {pgRestore}.");

        var inicio = new ProcessStartInfo(pgRestore) { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string arg in new[] { "-h", cadena.Host ?? "localhost", "-p", cadena.Port.ToString(), "-U", cadena.Username ?? "postgres",
                                       "-w", "--no-owner", "--no-acl", "-d", baseDatos, dump })
        {
            inicio.ArgumentList.Add(arg);
        }

        inicio.Environment["PGPASSWORD"] = cadena.Password ?? "";

        using Process proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No se pudo ejecutar pg_restore.");
        string errores = await proceso.StandardError.ReadToEndAsync(ct);
        await proceso.WaitForExitAsync(ct);

        if (proceso.ExitCode != 0)
            throw new InvalidOperationException($"pg_restore terminó con error: {string.Join(" ", errores.Trim().Split('\n').TakeLast(3))}");
    }

    /// <summary>Respaldos sin respaldo.json: la carpeta de datos de la otra PC, de la ruta de un XML ("…\Storage\XML\…").</summary>
    private static async Task<string?> InferirStorageAsync(NpgsqlConnectionStringBuilder cadena, string baseDatos, CancellationToken ct)
    {
        var c = new NpgsqlConnectionStringBuilder(cadena.ConnectionString) { Database = baseDatos, Pooling = false };
        await using var cn = new NpgsqlConnection(c.ConnectionString);
        await cn.OpenAsync(ct);
        await using var cmd = new NpgsqlCommand(
            @"SELECT substring(ruta_xml from '^(.*)\\XML\\') FROM cfdi WHERE ruta_xml ~ '^[A-Za-z]:\\.*\\XML\\' LIMIT 1;", cn);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    /// <summary>Cambia el inicio de las rutas guardadas (columnas de texto "ruta…", xml_path) de la carpeta anterior a la nueva.</summary>
    private static async Task<int> ActualizarRutasAsync(NpgsqlConnectionStringBuilder cadena, string baseDatos, string anterior, string nueva,
        CancellationToken ct)
    {
        var c = new NpgsqlConnectionStringBuilder(cadena.ConnectionString) { Database = baseDatos, Pooling = false };
        await using var cn = new NpgsqlConnection(c.ConnectionString);
        await cn.OpenAsync(ct);

        var columnas = new List<(string Tabla, string Columna)>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT table_name, column_name FROM information_schema.columns
            WHERE table_schema = 'public' AND data_type IN ('text', 'character varying')
              AND (column_name ILIKE '%ruta%' OR column_name = 'xml_path')
              AND table_name IN (SELECT table_name FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE');
            """, cn))
        await using (NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct))
        {
            while (await dr.ReadAsync(ct))
                columnas.Add((dr.GetString(0), dr.GetString(1)));
        }

        int total = 0;
        foreach ((string tabla, string columna) in columnas)
        {
            await using var cmd = new NpgsqlCommand($"""
                UPDATE "{tabla}" SET "{columna}" = @nueva || substr("{columna}", @n + 1)
                WHERE lower(left("{columna}", @n)) = lower(@anterior)
                  AND (length("{columna}") = @n OR substr("{columna}", @n + 1, 1) IN ('\', '/'));
                """, cn) { CommandTimeout = 600 };
            cmd.Parameters.AddWithValue("nueva", nueva);
            cmd.Parameters.AddWithValue("anterior", anterior);
            cmd.Parameters.AddWithValue("n", anterior.Length);
            total += await cmd.ExecuteNonQueryAsync(ct);
        }

        return total;
    }

    /// <summary>Mueve lo de Storage (menos Temporal) a Storage_antes_de_restaurar_…, junto a Storage. Null si estaba vacío.</summary>
    private static string? ApartarStorage(string raiz)
    {
        var entradas = new DirectoryInfo(raiz).EnumerateFileSystemInfos()
            .Where(e => !e.Name.Equals("Temporal", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (entradas.Count == 0)
            return null;

        string apartado = Path.Combine(Path.GetDirectoryName(raiz)!, $"{Path.GetFileName(raiz)}_antes_de_restaurar_{DateTime.Now:yyyyMMdd_HHmm}");
        Directory.CreateDirectory(apartado);

        foreach (FileSystemInfo e in entradas)
        {
            string destino = Path.Combine(apartado, e.Name);
            if (e is DirectoryInfo d) d.MoveTo(destino);
            else ((FileInfo)e).MoveTo(destino);
        }

        return apartado;
    }

    private static void RegresarStorage(string raiz, string apartado)
    {
        try
        {
            foreach (FileSystemInfo e in new DirectoryInfo(raiz).EnumerateFileSystemInfos()
                         .Where(e => !e.Name.Equals("Temporal", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                if (e is DirectoryInfo d) d.Delete(recursive: true);
                else e.Delete();
            }

            foreach (FileSystemInfo e in new DirectoryInfo(apartado).EnumerateFileSystemInfos().ToList())
            {
                string destino = Path.Combine(raiz, e.Name);
                if (e is DirectoryInfo d) d.MoveTo(destino);
                else ((FileInfo)e).MoveTo(destino);
            }

            Directory.Delete(apartado);
        }
        catch (Exception)
        {
            // Lo apartado sigue en su carpeta; el mensaje de error de la restauración lo menciona en el log.
        }
    }

    /// <summary>Extrae Storage/… del ZIP a la carpeta de datos (sin Temporal). Devuelve los archivos extraídos.</summary>
    private static int ExtraerStorage(ZipArchive archivo, string raiz, CancellationToken ct)
    {
        string raizCompleta = Path.GetFullPath(raiz + Path.DirectorySeparatorChar);
        int extraidos = 0;

        foreach (ZipArchiveEntry e in archivo.Entries)
        {
            ct.ThrowIfCancellationRequested();

            if (!e.FullName.StartsWith("Storage/", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith('/'))
                continue;

            string relativa = e.FullName["Storage/".Length..].Replace('/', Path.DirectorySeparatorChar);
            if (relativa.StartsWith("Temporal" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                continue;

            string destino = Path.GetFullPath(Path.Combine(raiz, relativa));
            if (!destino.StartsWith(raizCompleta, StringComparison.OrdinalIgnoreCase))
                continue; // ruta fuera de Storage en el ZIP

            Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
            e.ExtractToFile(destino, overwrite: true);
            extraidos++;
        }

        return extraidos;
    }

    /// <summary>Las llaves que trajo el respaldo protegidas para la otra PC no sirven aquí: se quitan antes de importar.</summary>
    private async Task QuitarLlavesAnterioresAsync(NpgsqlConnectionStringBuilder cadena, CancellationToken ct)
    {
        if (ClaveMaestra.Leer(configuracion) is not null)
        {
            await EjecutarAsync(cadena, cadena.Database ?? "cfdi_manager", "DELETE FROM proteccion_llaves;", ct);
            return;
        }

        string carpeta = CarpetaStorage.Ruta("Llaves");
        Directory.CreateDirectory(carpeta);
        foreach (string xml in Directory.EnumerateFiles(carpeta, "*.xml"))
            File.Delete(xml);
    }
}
