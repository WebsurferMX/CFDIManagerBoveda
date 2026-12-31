using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Sinube;

/// <summary>Lo que ya tiene SINUBE del periodo y lo ya enviado desde la app; el resto queda por subir.</summary>
public sealed class RevisionSinube
{
    public int Archivos { get; init; }
    public HashSet<string> YaEnSinube { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int EnSinube { get; init; }
    public int EnviadosAntes { get; init; }

    /// <summary>Recibos de nómina del periodo de clientes: no se suben (en proveedores sí).</summary>
    public int Nomina { get; init; }

    /// <summary>Pagos de clientes cuyo serie-folio ya ocupa otro pago en SINUBE: se suben con la serie alterna.</summary>
    public int PagosSerieAlterna { get; init; }

    /// <summary>Pagos con folio ocupado que no se pueden subir (sin serie alterna, o también ocupada).</summary>
    public int PagosFolioOcupado => PagosBloqueados.Count;

    public List<(string Uuid, string Serie, string Folio)> PagosBloqueados { get; init; } = [];

    /// <summary>Proveedores: pendientes de un tipo de comprobante no marcado (Ingreso, Egreso, Pago).</summary>
    public int TipoNoSeleccionado { get; init; }

    /// <summary>
    /// Pendientes que SINUBE rechazó porque "ya existe" ese serie-folio. SINUBE no guarda el UUID de los pagos
    /// importados, así que solo el usuario puede confirmar que es el mismo comprobante.
    /// </summary>
    public List<string> YaExistenSinConfirmar { get; init; } = [];

    /// <summary>
    /// Marcados por el usuario como "ya en SINUBE" que SINUBE no tiene con su UUID: puede ser otro comprobante con
    /// el mismo serie-folio. Se puede quitar la marca para que vuelvan a quedar por subir.
    /// </summary>
    public List<(string Uuid, string Serie, string Folio)> ConfirmadosSinEncontrar { get; init; } = [];

    /// <summary>Subidos por la app que SINUBE ya no tiene (los borraron allá): están en PorSubir para volver a subirlos.</summary>
    public List<(string Uuid, string Serie, string Folio)> Borrados { get; init; } = [];

    /// <summary>Por tipo de comprobante: CFDI en la bóveda, XML del periodo, ya en SINUBE y por subir.</summary>
    public List<(string Tipo, string Nombre, int Boveda, int Xml, int EnSinube, int PorSubir)> Desglose { get; init; } = [];

    /// <summary>Pagos de clientes en SINUBE (DbRecepcionPagosXML) por "SERIE|FOLIO" → UUID, para el envío.</summary>
    public Dictionary<string, string>? PagosEnSinube { get; init; }

    public List<string> PorSubir { get; init; } = [];
}

/// <summary>
/// Compara los XML de un periodo contra SINUBE para saber qué falta por subir. La usan Importación a SINUBE y la carga
/// automática de Grupo BH. Solo lectura.
/// </summary>
public class RevisionSinubeService(PostgreSqlRepository repo, SinubeService sinube, SinubeDatosService datosSinube)
{
    /// <param name="tiposProveedores">Proveedores: tipos de comprobante que se envían (null: todos).</param>
    /// <param name="reenviar">No descuenta lo que la app ya había enviado.</param>
    public async Task<RevisionSinube> ConsultarAsync(
        EmpresaDto empresa, SinubeConfiguracionDto config, bool clientes, DateTime periodo,
        HashSet<string>? tiposProveedores = null, bool reenviar = false, CancellationToken cancelacion = default)
    {
        List<string> archivos = sinube.ArchivosSinube(empresa, clientes, periodo);
        HashSet<string> enSinube = await datosSinube.UuidsEnSinubeAsync(config, clientes, [periodo], cancelacion);
        HashSet<string> enviados = reenviar ? [] : sinube.UuidsEnviados(empresa, clientes);
        HashSet<string> yaExisten = repo.ObtenerUuidsYaExistenSinube(empresa.EmpresaId, clientes ? "C" : "P");
        Dictionary<string, DatosXml> datos = await Task.Run(() => archivos.ToDictionary(a => a, DatosDeArchivo));

        // Nómina: en clientes no se sube (se cuenta aparte); en proveedores se sube como cualquier otro tipo.
        bool EsNomina(string a) => clientes && datos[a].Tipo == "N";
        List<string> facturas = archivos.Where(a => !EsNomina(a)).ToList();

        // Los pagos de clientes viven en DbRecepcionPagosXML y SINUBE valida su serie-folio, no el UUID.
        List<string> pagos = clientes ? facturas.Where(a => datos[a].Tipo == "P").ToList() : [];
        Dictionary<string, string>? pagosEnSinube = pagos.Count > 0
            ? await PagosEnSinubeAsync(datosSinube, config, pagos.Select(a => datos[a].Serie))
            : null;

        if (pagosEnSinube is not null)
        {
            // Por UUID, del mes anterior al siguiente (en DbDeposito el mes es el de la fecha de pago).
            enSinube.UnionWith(pagosEnSinube.Values);
            enSinube.UnionWith(await datosSinube.UuidsDepositosAsync(config, [periodo.AddMonths(-1), periodo, periodo.AddMonths(1)], cancelacion));
        }

        bool EnSinube(string a) => enSinube.Contains(datos[a].Uuid);
        bool Ocupado(string a) => pagosEnSinube?.ContainsKey(PagoSinube.SerieFolio(datos[a].Serie, datos[a].Folio)) == true && !EnSinube(a);

        bool SeSubeConAlterna(string a) =>
            config.SeriesAlternasPara(datos[a].Serie).Any(s => !pagosEnSinube!.ContainsKey(PagoSinube.SerieFolio(s, datos[a].Folio)));

        // SINUBE manda: los que la app subió (OK) y SINUBE ya no tiene se borraron allá y vuelven a quedar por subir.
        // Solo donde se puede saber por UUID (facturas y notas de crédito de clientes).
        HashSet<string> borrados = sinube.BorradosEnSinube(
            empresa, clientes, facturas.Select(a => (datos[a].Uuid, datos[a].Tipo)), enSinube);
        bool Borrado(string a) => borrados.Contains(datos[a].Uuid);

        List<string> pendientes = facturas.Where(a => !EnSinube(a) && (!enviados.Contains(datos[a].Uuid) || Borrado(a))).ToList();

        // Proveedores: solo los tipos marcados se envían; los demás se cuentan aparte.
        HashSet<string>? tipos = clientes ? null : tiposProveedores;
        List<string> noMarcados = tipos is null ? [] : pendientes.Where(a => !tipos.Contains(datos[a].Tipo)).ToList();
        pendientes = pendientes.Except(noMarcados).ToList();

        List<string> ocupados = pendientes.Where(a => datos[a].Tipo == "P" && Ocupado(a)).ToList();
        List<string> bloqueados = ocupados.Where(a => !SeSubeConAlterna(a)).ToList();
        List<string> porSubir = pendientes.Except(bloqueados).ToList();
        HashSet<string> confirmados = repo.ObtenerUuidsConfirmadosSinube(empresa.EmpresaId, clientes ? "C" : "P");

        // Marcados como ya en SINUBE (EXISTE) que SINUBE no tiene con su UUID: no cuentan como subidos.
        HashSet<string> sinEncontrar = facturas
            .Where(a => confirmados.Contains(datos[a].Uuid) && !EnSinube(a) && !(clientes && datos[a].Tipo == "P"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Arriba(string a) => EnSinube(a) || (enviados.Contains(datos[a].Uuid) && !sinEncontrar.Contains(a) && !Borrado(a));

        (string Tipo, string Nombre)[] porTipo =
            [("I", "Facturas"), ("E", "Notas de crédito"), ("N", "Nómina"), ("P", "Pagos"), ("T", "Traslados")];

        // Lo que tiene la bóveda (base de datos) del mismo mes, para comparar contra la carpeta de XML.
        Dictionary<string, int> boveda = await Task.Run(() =>
            repo.ContarBovedaPorTipo(empresa.EmpresaId, clientes, periodo, periodo.AddMonths(1)));

        return new RevisionSinube
        {
            // Los pagos de clientes no siempre se pueden consultar por UUID en SINUBE: no se avisan.
            ConfirmadosSinEncontrar = sinEncontrar
                .Select(a => (datos[a].Uuid, datos[a].Serie, datos[a].Folio))
                .OrderBy(x => x.Serie).ThenBy(x => x.Folio)
                .ToList(),
            Desglose = porTipo
                .Select(t => (t.Tipo, t.Nombre,
                    boveda.GetValueOrDefault(t.Tipo),
                    archivos.Count(a => datos[a].Tipo == t.Tipo),
                    facturas.Count(a => datos[a].Tipo == t.Tipo && Arriba(a)),
                    porSubir.Count(a => datos[a].Tipo == t.Tipo)))
                .Where(x => x.Item3 > 0 || x.Item4 > 0)
                .ToList(),
            Archivos = archivos.Count,
            YaEnSinube = enSinube,
            Nomina = archivos.Count - facturas.Count,
            // Lo que SINUBE confirma y lo que la app ya subió (o el usuario confirmó): SINUBE no siempre deja
            // consultar los pagos importados por UUID.
            EnSinube = facturas.Count(Arriba),
            EnviadosAntes = 0,
            PagosSerieAlterna = ocupados.Count - bloqueados.Count,
            PagosBloqueados = bloqueados.Select(a => (datos[a].Uuid, datos[a].Serie, datos[a].Folio)).ToList(),
            TipoNoSeleccionado = noMarcados.Count,
            YaExistenSinConfirmar = pendientes.Except(bloqueados)
                .Where(a => yaExisten.Contains(datos[a].Uuid))
                .Select(a => datos[a].Uuid)
                .ToList(),
            PagosEnSinube = pagosEnSinube,
            Borrados = facturas.Where(Borrado)
                .Select(a => (datos[a].Uuid, datos[a].Serie, datos[a].Folio))
                .OrderBy(x => x.Serie).ThenBy(x => x.Folio)
                .ToList(),
            PorSubir = porSubir
        };
    }

    /// <summary>Pagos de clientes que SINUBE ya tiene con esas series o con las series alternas: "SERIE|FOLIO" → UUID.</summary>
    public static async Task<Dictionary<string, string>> PagosEnSinubeAsync(SinubeDatosService sinube, SinubeConfiguracionDto config, IEnumerable<string> series)
    {
        List<string> originales = series.ToList();
        List<PagoSinube> pagos = await sinube.PagosClientesAsync(config, originales.Concat(originales.SelectMany(config.SeriesAlternasPara)));
        var porLlave = new Dictionary<string, string>();

        foreach (PagoSinube p in pagos)
            porLlave.TryAdd(p.Llave, p.Uuid);

        return porLlave;
    }

    public sealed record DatosXml(string Uuid, string Tipo, string Serie, string Folio);

    /// <summary>
    /// UUID, TipoDeComprobante, Serie y Folio del XML, leídos en streaming (los atributos están en la raíz y el timbre
    /// al final). Los XML de la bóveda se llaman {UUID}.xml: entonces basta con la raíz.
    /// </summary>
    public static DatosXml DatosDeArchivo(string archivo)
    {
        string nombre = Path.GetFileNameWithoutExtension(archivo);
        bool nombreEsUuid = Guid.TryParse(nombre, out _);
        string tipo = "", serie = "", folio = "";

        try
        {
            using var lector = System.Xml.XmlReader.Create(archivo);

            while (lector.Read())
            {
                if (lector.NodeType != System.Xml.XmlNodeType.Element)
                    continue;

                if (lector.LocalName == "Comprobante")
                {
                    tipo = (lector.GetAttribute("TipoDeComprobante") ?? "").ToUpperInvariant();
                    serie = lector.GetAttribute("Serie") ?? "";
                    folio = lector.GetAttribute("Folio") ?? "";

                    if (nombreEsUuid)
                        break;
                }
                else if (lector.LocalName == "TimbreFiscalDigital")
                {
                    return new DatosXml((lector.GetAttribute("UUID") ?? nombre).ToUpperInvariant(), tipo, serie, folio);
                }
            }
        }
        catch (Exception)
        {
            // Un XML ilegible se queda con el nombre; el envío lo marcará como inválido.
        }

        return new DatosXml(nombre.ToUpperInvariant(), tipo, serie, folio);
    }
}
