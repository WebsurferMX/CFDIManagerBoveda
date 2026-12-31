using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CFDIManager.Web.Services.Respaldo;
using Microsoft.AspNetCore.DataProtection;
using Npgsql;

namespace CFDIManager.Web.Services.Migracion;

/// <summary>Un paquete de migración encontrado en una carpeta.</summary>
public sealed record InfoPaquete(string Archivo, long Tamano, DateTime Modificado, ManifiestoMigracion Manifiesto);

/// <summary>Qué pasa con una empresa del paquete: nueva, o se combina con la del mismo RFC que ya existe.</summary>
public sealed record RevisionEmpresa(EmpresaPaquete Empresa, long? ExistenteId, string? ExistenteNombre, int CfdiNuevos);

/// <summary>Qué pasa con un usuario del paquete. Choca: ya hay uno con ese nombre (hay que darle otro u omitirlo).</summary>
public sealed record RevisionUsuario(UsuarioPaquete Usuario, bool Choca, string RolOrigen, string RolDestino, string Empresas);

public sealed record RevisionMigracion(InfoPaquete Paquete, List<RevisionEmpresa> Empresas, List<RevisionUsuario> Usuarios, bool YaImportado);

/// <summary>
/// Importa un paquete de <see cref="ExportacionMigracionService"/> sin reemplazar lo que ya hay: las empresas nuevas
/// entran completas y las que ya existen (mismo RFC) solo reciben los CFDI, metadatos y archivos que les faltan, sin
/// tocar su configuración. Todo en una transacción: si algo falla no queda nada a medias.
/// </summary>
public sealed class ImportacionMigracionService(IConfiguration configuracion, IDataProtectionProvider proteccion, RespaldoService respaldos,
    ILogger<ImportacionMigracionService> log)
{
    private readonly SemaphoreSlim _candado = new(1, 1);

    public bool EnCurso { get; private set; }

    public string Paso { get; private set; } = "";

    public event Action? Cambio;

    private static string ClaveImportado(Guid id) => $"migracion_importada:{id}";

    /// <summary>Los administradores del paquete entran como Supervisor: en el servidor el Administrador ve todas las empresas.</summary>
    public static string RolDestino(string rol) => rol == "ADMINISTRADOR" ? "SUPERVISOR" : rol;

    public static List<InfoPaquete> Buscar(string carpeta)
    {
        if (!Directory.Exists(carpeta))
            return [];

        return Directory.EnumerateFiles(carpeta, ManifiestoMigracion.PrefijoNombre + "*.zip")
            .Select(Inspeccionar)
            .OfType<InfoPaquete>()
            .OrderByDescending(p => p.Manifiesto.Fecha)
            .ToList();
    }

    public static InfoPaquete? Inspeccionar(string zip)
    {
        try
        {
            using ZipArchive archivo = ZipFile.OpenRead(zip);
            if (archivo.GetEntry(ManifiestoMigracion.Archivo) is not ZipArchiveEntry m)
                return null;

            using Stream s = m.Open();
            var info = new FileInfo(zip);
            return JsonSerializer.Deserialize<ManifiestoMigracion>(s) is ManifiestoMigracion manifiesto
                ? new InfoPaquete(zip, info.Length, info.LastWriteTime, manifiesto)
                : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Revisa la contraseña y compara el paquete con esta base, sin cambiar nada.</summary>
    public async Task<RevisionMigracion> RevisarAsync(string zip, string contrasena, CancellationToken ct)
    {
        InfoPaquete paquete = Inspeccionar(zip) ?? throw new InvalidOperationException("Ese archivo no es un paquete de migración de CFDI Manager.");
        ManifiestoMigracion m = paquete.Manifiesto;
        if (m.Formato > ManifiestoMigracion.FormatoActual)
            throw new InvalidOperationException($"El paquete es de una versión más nueva de CFDI Manager ({m.Version}). Actualiza este equipo primero.");

        using ZipArchive archivo = ZipFile.OpenRead(zip);
        LeerSecretos(archivo, contrasena);

        await using var cn = new NpgsqlConnection(ConexionPostgres.Cadena(configuracion));
        await cn.OpenAsync(ct);

        Dictionary<string, (long Id, string Nombre, string RutaXml)> existentes = await EmpresasDestinoAsync(cn, ct);
        Dictionary<long, HashSet<string>> uuids = await UuidsAsync(cn,
            m.Empresas.Where(e => existentes.ContainsKey(e.Rfc)).Select(e => existentes[e.Rfc].Id), ct);

        // CFDI del paquete que no están en la empresa existente.
        var nuevos = m.Empresas.ToDictionary(e => e.Id, _ => 0);
        LeerTabla(archivo, "cfdi", fila =>
        {
            if (fila.Id("empresa_id") is not long origen || !nuevos.ContainsKey(origen))
                return;
            EmpresaPaquete e = m.Empresas.First(x => x.Id == origen);
            if (!existentes.TryGetValue(e.Rfc, out var ex) || !uuids[ex.Id].Contains((fila["uuid"] ?? "").ToUpperInvariant()))
                nuevos[origen]++;
        });

        var empresas = m.Empresas.Select(e => existentes.TryGetValue(e.Rfc, out var ex)
                ? new RevisionEmpresa(e, ex.Id, ex.Nombre, nuevos[e.Id])
                : new RevisionEmpresa(e, null, null, nuevos[e.Id]))
            .ToList();

        HashSet<string> nombres = await NombresUsuarioAsync(cn, ct);
        var usuarios = m.Usuarios.Select(u =>
        {
            string origen = u.Roles.FirstOrDefault() ?? "";
            string empresasUsuario = origen == "ADMINISTRADOR"
                ? "Todas las del paquete"
                : string.Join(", ", u.Empresas.Select(id => m.Empresas.FirstOrDefault(e => e.Id == id)?.Rfc).OfType<string>());
            return new RevisionUsuario(u, nombres.Contains(u.Nombre.ToUpperInvariant()), Titulo(origen), Titulo(RolDestino(origen)), empresasUsuario);
        }).ToList();

        bool importado = await ExisteClaveAsync(cn, ClaveImportado(m.Id), ct);
        return new RevisionMigracion(paquete, empresas, usuarios, importado);
    }

    private static string Titulo(string rol) => rol == "" ? "—" : rol[..1] + rol[1..].ToLowerInvariant();

    /// <summary>
    /// Importa el paquete. <paramref name="nombres"/>: id de cada usuario del paquete → nombre con que entra (null u
    /// omitido: no se importa). Con <paramref name="respaldarAntes"/> hace primero el respaldo de Herramientas.
    /// </summary>
    public async Task<string> ImportarAsync(string zip, string contrasena, IReadOnlyDictionary<long, string?> nombres, bool respaldarAntes,
        CancellationToken ct)
    {
        if (!await _candado.WaitAsync(0, ct))
            throw new InvalidOperationException("Ya hay una importación en curso.");

        EnCurso = true;
        var creados = new List<string>();

        try
        {
            RevisionMigracion revision = await RevisarAsync(zip, contrasena, ct);
            if (revision.YaImportado)
                throw new InvalidOperationException("Este paquete ya se importó en este equipo.");

            Dictionary<long, string> usuariosFinales = ValidarNombres(revision, nombres);

            if (respaldarAntes && respaldos.Leer().Carpeta != "")
            {
                Avance("Respaldando este equipo antes de importar…");
                if (!await respaldos.RespaldarAsync("Antes de migración", ct))
                    throw new InvalidOperationException("Hay un respaldo en curso; espera a que termine y vuelve a importar.");
                if (respaldos.Historial(1).FirstOrDefault() is not { Estado: "Correcto" })
                    throw new InvalidOperationException("Falló el respaldo previo (ver Herramientas → Respaldo); no se importó nada.");
            }

            using ZipArchive archivo = ZipFile.OpenRead(zip);
            Dictionary<string, string> secretos = LeerSecretos(archivo, contrasena);

            await using var cn = new NpgsqlConnection(ConexionPostgres.Cadena(configuracion));
            await cn.OpenAsync(ct);
            await using (var s = new NpgsqlCommand(ExportacionMigracionService.SesionCopia, cn))
                await s.ExecuteNonQueryAsync(ct);
            await using NpgsqlTransaction tx = await cn.BeginTransactionAsync(ct);

            var corrida = new Corrida(this, cn, archivo, revision, secretos, usuariosFinales);
            string detalle = await corrida.EjecutarAsync(creados, ct);

            await using (var cmd = new NpgsqlCommand(
                "INSERT INTO configuracion_app (clave, valor) VALUES (@c, @v) ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor, actualizado = NOW();", cn))
            {
                cmd.Parameters.AddWithValue("c", ClaveImportado(revision.Paquete.Manifiesto.Id));
                cmd.Parameters.AddWithValue("v", $"{DateTime.Now:dd/MM/yyyy HH:mm} {Path.GetFileName(zip)}: {detalle}");
                await cmd.ExecuteNonQueryAsync(ct);
            }

            Avance("Guardando…");
            await tx.CommitAsync(ct);
            creados.Clear();

            log.LogInformation("Paquete de migración {Zip} importado: {Detalle}", zip, detalle);
            return detalle;
        }
        catch (Exception ex)
        {
            if (ex is InvalidOperationException)
                log.LogWarning("No se importó el paquete {Zip}: {Mensaje}", zip, ex.Message);
            else
                log.LogError(ex, "Falló la importación del paquete {Zip}.", zip);
            foreach (string ruta in creados)
            {
                try { File.Delete(ruta); }
                catch (IOException) { }
            }
            throw ex is InvalidOperationException
                ? ex
                : new InvalidOperationException($"No se importó nada; la información de este equipo quedó como estaba. {ex.Message}", ex);
        }
        finally
        {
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

    private IDataProtector Protector(string proposito) => proteccion.CreateProtector(proposito);

    /// <summary>Nombres finales válidos y sin repetir, ni entre ellos ni con los usuarios de este equipo.</summary>
    private static Dictionary<long, string> ValidarNombres(RevisionMigracion revision, IReadOnlyDictionary<long, string?> nombres)
    {
        var finales = new Dictionary<long, string>();
        var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (RevisionUsuario u in revision.Usuarios)
        {
            if (!nombres.TryGetValue(u.Usuario.Id, out string? nombre) || string.IsNullOrWhiteSpace(nombre))
                continue;

            nombre = nombre.Trim();
            bool mismo = nombre.Equals(u.Usuario.Nombre, StringComparison.OrdinalIgnoreCase);
            if (mismo && u.Choca)
                throw new InvalidOperationException($"Ya hay un usuario {u.Usuario.Nombre} en este equipo: dale otro nombre o no lo importes.");
            if (!usados.Add(nombre))
                throw new InvalidOperationException($"El nombre de usuario {nombre} está repetido.");

            finales[u.Usuario.Id] = nombre;
        }

        return finales;
    }

    private static Dictionary<string, string> LeerSecretos(ZipArchive archivo, string contrasena)
    {
        if (archivo.GetEntry(ManifiestoMigracion.ArchivoSecretos) is not ZipArchiveEntry entrada)
            throw new InvalidOperationException("El paquete está incompleto (no trae secretos.cifrados).");

        using var memoria = new MemoryStream();
        using (Stream s = entrada.Open())
            s.CopyTo(memoria);

        byte[] texto;
        try
        {
            texto = LlavesRespaldo.Descifrar(memoria.ToArray(), contrasena);
        }
        catch (InvalidOperationException)
        {
            throw new InvalidOperationException("La contraseña del paquete no es correcta.");
        }

        return JsonSerializer.Deserialize<Dictionary<string, string>>(texto) ?? [];
    }

    /// <summary>Recorre tablas/{tabla}.tsv del paquete. Devuelve los nombres de columna (vacío si no viene).</summary>
    private static string[] LeerTabla(ZipArchive archivo, string tabla, Action<Fila> accion)
    {
        if (archivo.GetEntry(ManifiestoMigracion.CarpetaTablas + tabla + ".tsv") is not ZipArchiveEntry entrada)
            return [];

        using var lector = new StreamReader(entrada.Open(), Encoding.UTF8);
        string[] columnas = (lector.ReadLine() ?? "").Split('\t');
        var indices = columnas.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);

        while (lector.ReadLine() is string linea)
        {
            string[] campos = linea.Split('\t');
            if (campos.Length != columnas.Length)
                throw new InvalidOperationException($"El paquete está dañado (renglón incompleto en {tabla}).");
            accion(new Fila(indices, campos));
        }

        return columnas;
    }

    private static async Task<Dictionary<string, (long Id, string Nombre, string RutaXml)>> EmpresasDestinoAsync(NpgsqlConnection cn, CancellationToken ct)
    {
        var mapa = new Dictionary<string, (long, string, string)>(StringComparer.OrdinalIgnoreCase);
        await using var cmd = new NpgsqlCommand(
            "SELECT empresa_id, upper(trim(rfc)), COALESCE(NULLIF(nombre_corto, ''), razon_social), COALESCE(ruta_xml, '') FROM empresas;", cn);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
            mapa[dr.GetString(1)] = (dr.GetInt64(0), dr.GetString(2), dr.GetString(3));
        return mapa;
    }

    private static async Task<Dictionary<long, HashSet<string>>> UuidsAsync(NpgsqlConnection cn, IEnumerable<long> empresas, CancellationToken ct)
    {
        long[] ids = empresas.Distinct().ToArray();
        var mapa = ids.ToDictionary(id => id, _ => new HashSet<string>());
        if (ids.Length == 0)
            return mapa;

        await using var cmd = new NpgsqlCommand("SELECT empresa_id, upper(uuid) FROM cfdi WHERE empresa_id = ANY(@ids);", cn);
        cmd.Parameters.AddWithValue("ids", ids);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
            mapa[dr.GetInt64(0)].Add(dr.GetString(1));
        return mapa;
    }

    private static async Task<HashSet<string>> NombresUsuarioAsync(NpgsqlConnection cn, CancellationToken ct)
    {
        var nombres = new HashSet<string>();
        await using var cmd = new NpgsqlCommand("SELECT nombre_usuario_normalizado FROM usuarios;", cn);
        await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
        while (await dr.ReadAsync(ct))
            nombres.Add(dr.GetString(0));
        return nombres;
    }

    private static async Task<bool> ExisteClaveAsync(NpgsqlConnection cn, string clave, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM configuracion_app WHERE clave = @c);", cn);
        cmd.Parameters.AddWithValue("c", clave);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Una importación: los mapas de ids del paquete a ids de esta base y la carga de cada tabla.</summary>
    private sealed class Corrida(ImportacionMigracionService servicio, NpgsqlConnection cn, ZipArchive archivo, RevisionMigracion revision,
        Dictionary<string, string> secretos, Dictionary<long, string> usuariosFinales)
    {
        private readonly ManifiestoMigracion _m = revision.Paquete.Manifiesto;
        private readonly Dictionary<long, long> _empresas = [];
        private readonly HashSet<long> _combinadas = [];
        private readonly Dictionary<long, string> _xmlDestino = [];
        private readonly Dictionary<long, long> _personas = [];
        private readonly Dictionary<long, long> _cfdi = [];
        private readonly Dictionary<long, long> _conceptos = [];
        private readonly Dictionary<long, long> _usuarios = [];
        private readonly HashSet<(long, string)> _uuidsImportados = [];
        private HashSet<string> _tablasDestino = [];
        private int _rutasSinCambio;

        private RutasMigracion? _rutas;

        private RutasMigracion Rutas => _rutas ??=new RutasMigracion(_m.Storage, _m.Empresas.ToDictionary(e => e.Id, e => e.CarpetaXml));

        public async Task<string> EjecutarAsync(List<string> creados, CancellationToken ct)
        {
            _tablasDestino = await ExportacionMigracionService.TablasAsync(cn, ct);
            var existentes = await EmpresasDestinoAsync(cn, ct);

            // Empresas: la del mismo RFC se combina; las demás reciben un id nuevo.
            Queue<long> idsEmpresa = await ReservarAsync("empresas", "empresa_id", _m.Empresas.Count, ct);
            foreach (EmpresaPaquete e in _m.Empresas)
            {
                if (existentes.TryGetValue(e.Rfc, out var ex))
                {
                    _empresas[e.Id] = ex.Id;
                    _combinadas.Add(e.Id);
                    _xmlDestino[ex.Id] = ExportacionMigracionService.CarpetaXml(ex.RutaXml, e.Rfc);
                }
                else
                {
                    long nuevo = idsEmpresa.Dequeue();
                    _empresas[e.Id] = nuevo;
                    _xmlDestino[nuevo] = CarpetaStorage.Ruta("XML", e.Rfc);
                }
            }

            Dictionary<long, HashSet<string>> uuidsDestino = await UuidsAsync(cn, _combinadas.Select(id => _empresas[id]), ct);
            Dictionary<string, long> personasDestino = await PersonasAsync(ct);
            var conteo = new Dictionary<string, int>();

            async Task Tabla(string tabla, Func<Fila, bool> transformar, string[]? omitir = null, bool estricta = false) =>
                conteo[tabla] = await CargarAsync(tabla, transformar, omitir ?? [], estricta, ct);

            // Configuración de las empresas nuevas; la de las combinadas no se toca.
            await Tabla("empresas", f =>
            {
                if (!Nueva(f, out long id))
                    return false;
                f["empresa_id"] = id.ToString();
                f["ruta_xml"] = null; // en este equipo, la carpeta de omisión (Storage\XML\RFC)
                CambiarRutas(f);
                return true;
            }, estricta: true);

            foreach (string tabla in new[] { "empresas_sat", "empresas_sinube" })
            {
                await Tabla(tabla, f =>
                {
                    if (!Nueva(f, out long id))
                        return false;
                    long origen = f.Id("empresa_id")!.Value;
                    f["empresa_id"] = id.ToString();
                    PonerSecretos(tabla, f, origen);
                    CambiarRutas(f);
                    return true;
                });
            }

            // Personas fiscales: la del mismo RFC ya existe en este equipo y se reutiliza.
            Queue<long> idsPersona = await ReservarAsync("personas_fiscales", "persona_id", Filas("personas_fiscales"), ct);
            await Tabla("personas_fiscales", f =>
            {
                long origen = f.Id("persona_id")!.Value;
                string rfc = (f["rfc"] ?? "").Trim().ToUpperInvariant();
                if (personasDestino.TryGetValue(rfc, out long existente))
                {
                    _personas[origen] = existente;
                    return false;
                }
                long nuevo = idsPersona.Dequeue();
                _personas[origen] = personasDestino[rfc] = nuevo;
                f["persona_id"] = nuevo.ToString();
                return true;
            }, estricta: true);

            // CFDI: en una empresa combinada solo los UUID que le faltan.
            Queue<long> idsCfdi = await ReservarAsync("cfdi", "cfdi_id", Filas("cfdi"), ct);
            await Tabla("cfdi", f =>
            {
                if (f.Id("empresa_id") is not long empresa || !_empresas.TryGetValue(empresa, out long destino))
                    return false;
                string uuid = (f["uuid"] ?? "").ToUpperInvariant();
                if (_combinadas.Contains(empresa) && uuidsDestino[destino].Contains(uuid))
                    return false;

                long nuevo = idsCfdi.Dequeue();
                _cfdi[f.Id("cfdi_id")!.Value] = nuevo;
                _uuidsImportados.Add((empresa, uuid));
                f["cfdi_id"] = nuevo.ToString();
                f["empresa_id"] = destino.ToString();
                f["emisor_id"] = Mapear(_personas, f.Id("emisor_id"));
                f["receptor_id"] = Mapear(_personas, f.Id("receptor_id"));
                CambiarRutas(f);
                return true;
            }, estricta: true);

            Queue<long> idsConcepto = await ReservarAsync("cfdi_conceptos", "concepto_id", Filas("cfdi_conceptos"), ct);
            await Tabla("cfdi_conceptos", f =>
            {
                if (!PorCfdi(f))
                    return false;
                long nuevo = idsConcepto.Dequeue();
                _conceptos[f.Id("concepto_id")!.Value] = nuevo;
                f["concepto_id"] = nuevo.ToString();
                return true;
            }, estricta: true);

            await Tabla("cfdi_impuestos", f =>
            {
                if (f.Id("concepto_id") is not long c || !_conceptos.TryGetValue(c, out long nuevo))
                    return false;
                f["concepto_id"] = nuevo.ToString();
                return true;
            }, ["impuesto_id"]);

            await Tabla("cfdi_impuestos_globales", PorCfdi, ["impuesto_global_id"]);
            await Tabla("cfdi_relacionados", PorCfdi, ["relacionado_id"]);
            await Tabla("cfdi_pagos_doctos", PorCfdi);
            await Tabla("nomina_recibos", PorCfdi);
            await Tabla("nomina_percepciones", PorCfdi);
            await Tabla("cfdi_verificados", PorCfdi);
            await Tabla("archivos_cfdi", f => PorCfdi(f) && CambiarRutas(f), ["archivo_id"]);

            // Por empresa, con llave propia: lo que ya existe en este equipo se conserva.
            foreach (string tabla in new[] { "sat_metadatos", "sat_metadatos_periodos", "sat_cierres", "sinube_envios", "diot_proveedores", "iva_saldo_inicial", "storage_archivos" })
                await Tabla(tabla, f => PorEmpresa(f) && CambiarRutas(f));

            await Tabla("retenciones", f => PorEmpresa(f) && CambiarRutas(f), ["retencion_id"]);

            await Tabla("sat_descargas", f =>
            {
                long? origen = f.Id("empresa_id");
                if (origen is long o && _combinadas.Contains(o) && !_uuidsImportados.Contains((o, (f["uuid"] ?? "").ToUpperInvariant())))
                    return false;
                return PorEmpresa(f) && CambiarRutas(f);
            }, ["id"]);

            await Tabla("correos_enviados", PorEmpresa, ["correo_id"]);

            await Tabla("configuracion_app", f =>
            {
                string? clave = ConfiguracionPorEmpresa.CambiarEmpresa(f["clave"] ?? "", id => _empresas.TryGetValue(id, out long n) ? n : null);
                f["clave"] = clave;
                return clave is not null;
            });

            // Usuarios con el nombre elegido en la revisión; los administradores entran como Supervisor.
            Queue<long> idsUsuario = await ReservarAsync("usuarios", "usuario_id", usuariosFinales.Count, ct);
            await Tabla("usuarios", f =>
            {
                long origen = f.Id("usuario_id")!.Value;
                if (!usuariosFinales.TryGetValue(origen, out string? nombre))
                    return false;
                long nuevo = idsUsuario.Dequeue();
                _usuarios[origen] = nuevo;
                f["usuario_id"] = nuevo.ToString();
                f["nombre_usuario"] = nombre;
                f["nombre_usuario_normalizado"] = nombre.ToUpperInvariant();
                f["accesos_fallidos"] = "0";
                f["lockout_fin"] = null;
                return true;
            }, estricta: true);

            await Tabla("usuario_tareas_denegadas", PorUsuario);
            await Tabla("usuario_empresas", f => PorUsuario(f) && PorEmpresa(f));
            conteo["usuario_roles"] = await RolesYAccesosAsync(ct);

            servicio.Avance("Copiando los archivos (XML, e.firma, CIF…)…");
            (int copiados, int yaEstaban) = await Task.Run(() => CopiarArchivos(creados, ct), ct);

            int nuevas = _empresas.Count - _combinadas.Count;
            var partes = new List<string>
            {
                $"{nuevas} empresa(s) nueva(s)" + (_combinadas.Count > 0 ? $" y {_combinadas.Count} combinada(s) con la que ya existía" : ""),
                $"{conteo.GetValueOrDefault("cfdi"):N0} CFDI",
                $"{conteo.GetValueOrDefault("sat_metadatos"):N0} metadatos",
                $"{_usuarios.Count} usuario(s)",
                $"{copiados:N0} archivos" + (yaEstaban > 0 ? $" ({yaEstaban:N0} ya estaban)" : "")
            };
            if (_rutasSinCambio > 0)
                partes.Add($"{_rutasSinCambio:N0} rutas de archivos fuera de Storage quedaron como venían");
            return string.Join(", ", partes) + ".";
        }

        private int Filas(string tabla) => _m.Tablas.GetValueOrDefault(tabla);

        private bool Nueva(Fila f, out long id)
        {
            id = 0;
            return f.Id("empresa_id") is long origen && !_combinadas.Contains(origen) && _empresas.TryGetValue(origen, out id);
        }

        private bool PorEmpresa(Fila f)
        {
            if (f.Id("empresa_id") is not long origen || !_empresas.TryGetValue(origen, out long nuevo))
                return false;
            f["empresa_id"] = nuevo.ToString();
            return true;
        }

        private bool PorCfdi(Fila f)
        {
            if (f.Id("cfdi_id") is not long origen || !_cfdi.TryGetValue(origen, out long nuevo))
                return false;
            f["cfdi_id"] = nuevo.ToString();
            return true;
        }

        private bool PorUsuario(Fila f)
        {
            if (f.Id("usuario_id") is not long origen || !_usuarios.TryGetValue(origen, out long nuevo))
                return false;
            f["usuario_id"] = nuevo.ToString();
            return true;
        }

        private static string? Mapear(Dictionary<long, long> mapa, long? origen) =>
            origen is long o && mapa.TryGetValue(o, out long n) ? n.ToString() : null;

        private void PonerSecretos(string tabla, Fila f, long empresaOrigen)
        {
            foreach ((string t, string columna, string proposito) in SecretosMigracion.Columnas.Where(c => c.Tabla == tabla))
            {
                f[columna] = secretos.TryGetValue(SecretosMigracion.Clave(t, columna, empresaOrigen), out string? valor) && valor != ""
                    ? SecretosMigracion.Prefijo + servicio.Protector(proposito).Protect(valor)
                    : null;
            }
        }

        /// <summary>Rutas de archivos del otro equipo a las de este. Siempre true (para encadenar en los filtros).</summary>
        private bool CambiarRutas(Fila f)
        {
            foreach (string columna in f.Columnas.Where(ExportacionMigracionService.EsRuta))
            {
                string? ruta = f[columna];
                if (string.IsNullOrWhiteSpace(ruta))
                    continue;

                string? fisica = Rutas.Logica(ruta, ResolverOrigen) is string logica ? Fisica(logica) : null;
                if (fisica is null)
                    _rutasSinCambio++;
                else
                    f[columna] = fisica;
            }

            return true;
        }

        /// <summary>Rutas relativas guardadas como "Storage\…" en el otro equipo.</summary>
        private string ResolverOrigen(string ruta)
        {
            if (Path.IsPathRooted(ruta))
                return ruta;
            string[] partes = ruta.Split(['\\', '/'], 2);
            return partes[0].Equals("Storage", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(_m.Storage, partes.Length > 1 ? partes[1] : "")
                : ruta;
        }

        private string? Fisica(string logica) =>
            RutasMigracion.Fisica(logica, CarpetaStorage.Raiz.TrimEnd('\\'),
                origen => _empresas.TryGetValue(origen, out long n) ? n : null,
                nuevo => _xmlDestino[nuevo]);

        private async Task<Queue<long>> ReservarAsync(string tabla, string columna, int cantidad, CancellationToken ct)
        {
            var ids = new Queue<long>(cantidad);
            if (cantidad == 0)
                return ids;

            await using var cmd = new NpgsqlCommand(
                $"SELECT nextval(pg_get_serial_sequence('{tabla}', '{columna}')) FROM generate_series(1, @n);", cn);
            cmd.Parameters.AddWithValue("n", cantidad);
            await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
            while (await dr.ReadAsync(ct))
                ids.Enqueue(dr.GetInt64(0));
            return ids;
        }

        private async Task<Dictionary<string, long>> PersonasAsync(CancellationToken ct)
        {
            var mapa = new Dictionary<string, long>();
            await using var cmd = new NpgsqlCommand("SELECT upper(trim(rfc)), MIN(persona_id) FROM personas_fiscales GROUP BY 1;", cn);
            await using NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct);
            while (await dr.ReadAsync(ct))
                mapa[dr.GetString(0)] = dr.GetInt64(1);
            return mapa;
        }

        /// <summary>
        /// Carga una tabla del paquete: COPY a una tabla temporal con la estructura de la de este equipo (solo las
        /// columnas que existen en los dos) y de ahí INSERT. Las no estrictas ignoran lo que ya existe.
        /// </summary>
        private async Task<int> CargarAsync(string tabla, Func<Fila, bool> transformar, string[] omitir, bool estricta, CancellationToken ct)
        {
            if (!_tablasDestino.Contains(tabla) || archivo.GetEntry(ManifiestoMigracion.CarpetaTablas + tabla + ".tsv") is not ZipArchiveEntry entrada)
                return 0;

            servicio.Avance($"Importando {tabla}…");
            List<string> destino = await ExportacionMigracionService.ColumnasAsync(cn, tabla, ct);
            string temporal = "mig_" + tabla;

            string[] columnas;
            List<string> comunes;
            using (var lector = new StreamReader(entrada.Open(), Encoding.UTF8))
            {
                columnas = (lector.ReadLine() ?? "").Split('\t');
                var indices = columnas.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
                comunes = columnas.Where(c => destino.Contains(c) && !omitir.Contains(c)).ToList();
                int[] posiciones = comunes.Select(c => indices[c]).ToArray();
                string lista = string.Join(", ", comunes.Select(c => $"\"{c}\""));

                // Solo las columnas que se cargan, con sus tipos y sin restricciones: los ids omitidos los genera
                // la tabla real (serial o identity) al insertar.
                await using (var cmd = new NpgsqlCommand(
                    $"CREATE TEMP TABLE \"{temporal}\" ON COMMIT DROP AS SELECT {lista} FROM \"{tabla}\" WITH NO DATA;", cn))
                    await cmd.ExecuteNonQueryAsync(ct);

                await using TextWriter escritor = await cn.BeginTextImportAsync($"COPY \"{temporal}\" ({lista}) FROM STDIN", ct);
                while (await lector.ReadLineAsync(ct) is string linea)
                {
                    string[] campos = linea.Split('\t');
                    if (campos.Length != columnas.Length)
                        throw new InvalidOperationException($"El paquete está dañado (renglón incompleto en {tabla}).");

                    var fila = new Fila(indices, campos) { Columnas = columnas };
                    if (!transformar(fila))
                        continue;

                    await escritor.WriteAsync(string.Join('\t', posiciones.Select(p => campos[p])));
                    await escritor.WriteAsync('\n');
                }
            }

            string seleccion = string.Join(", ", comunes.Select(c => $"\"{c}\""));
            await using (var cmd = new NpgsqlCommand(
                $"INSERT INTO \"{tabla}\" ({seleccion}) SELECT {seleccion} FROM \"{temporal}\"{(estricta ? "" : " ON CONFLICT DO NOTHING")}; DROP TABLE \"{temporal}\";",
                cn) { CommandTimeout = 1800 })
            {
                return await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        /// <summary>Roles por nombre (Administrador → Supervisor) y, a los que eran administradores, todas las empresas del paquete.</summary>
        private async Task<int> RolesYAccesosAsync(CancellationToken ct)
        {
            var roles = new Dictionary<string, long>();
            await using (var cmd = new NpgsqlCommand("SELECT nombre_normalizado, rol_id FROM roles;", cn))
            await using (NpgsqlDataReader dr = await cmd.ExecuteReaderAsync(ct))
            {
                while (await dr.ReadAsync(ct))
                    roles[dr.GetString(0)] = dr.GetInt64(1);
            }

            var pares = new List<(long Usuario, long Rol)>();
            LeerTabla(archivo, "usuario_roles", f =>
            {
                if (f.Id("usuario_id") is long u && _usuarios.TryGetValue(u, out long nuevo) &&
                    roles.TryGetValue(RolDestino(f["rol"] ?? ""), out long rol))
                    pares.Add((nuevo, rol));
            });

            int insertados = 0;
            foreach ((long usuario, long rol) in pares.Distinct())
            {
                await using var cmd = new NpgsqlCommand(
                    "INSERT INTO usuario_roles (usuario_id, rol_id) VALUES (@u, @r) ON CONFLICT DO NOTHING;", cn);
                cmd.Parameters.AddWithValue("u", usuario);
                cmd.Parameters.AddWithValue("r", rol);
                insertados += await cmd.ExecuteNonQueryAsync(ct);
            }

            long[] empresas = _empresas.Values.ToArray();
            foreach (UsuarioPaquete u in _m.Usuarios.Where(u => u.Roles.Contains("ADMINISTRADOR") && _usuarios.ContainsKey(u.Id)))
            {
                await using var cmd = new NpgsqlCommand("""
                    INSERT INTO usuario_empresas (usuario_id, empresa_id) SELECT @u, unnest(@e) ON CONFLICT DO NOTHING;
                    """, cn);
                cmd.Parameters.AddWithValue("u", _usuarios[u.Id]);
                cmd.Parameters.AddWithValue("e", empresas);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            return insertados;
        }

        /// <summary>
        /// Extrae archivos/… del ZIP sin reemplazar ninguno. En una empresa combinada no se copian sus Certificados
        /// (su e.firma es la de este equipo). Devuelve (copiados, ya existían).
        /// </summary>
        private (int Copiados, int YaEstaban) CopiarArchivos(List<string> creados, CancellationToken ct)
        {
            int copiados = 0, yaEstaban = 0;

            foreach (ZipArchiveEntry e in archivo.Entries)
            {
                ct.ThrowIfCancellationRequested();

                if (!e.FullName.StartsWith(ManifiestoMigracion.CarpetaArchivos, StringComparison.Ordinal) || e.FullName.EndsWith('/'))
                    continue;

                string logica = e.FullName[ManifiestoMigracion.CarpetaArchivos.Length..];
                string[] partes = logica.Split('/', 3);
                if (partes.Length == 3 && partes[0].StartsWith('E') && long.TryParse(partes[0][1..], out long origen) &&
                    _combinadas.Contains(origen) && partes[1].Equals("Certificados", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (Fisica(logica) is not string destino)
                    continue;

                if (File.Exists(destino))
                {
                    yaEstaban++;
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destino)!);
                e.ExtractToFile(destino);
                creados.Add(destino);
                copiados++;
            }

            return (copiados, yaEstaban);
        }
    }
}
