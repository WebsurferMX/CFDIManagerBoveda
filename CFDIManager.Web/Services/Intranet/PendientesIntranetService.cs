using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CFDIManager.Web.Services.Indicadores;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Intranet;

/// <summary>Un pendiente de una empresa para el web part "Mis pendientes" de la intranet de SharePoint.</summary>
public sealed record PendienteIntranet(string Empresa, string Rfc, string Categoria, string Nivel, string Titulo, string Detalle);

/// <summary>
/// "Mis pendientes" en la intranet de SharePoint (CGA Intranet): por cada usuario activo de CFDI Manager con correo de la
/// organización, arma sus pendientes (opiniones negativas o viejas, Buzón Tributario, e.firma y CSD por vencer,
/// declaraciones que faltan) con las mismas reglas que Mis empresas de la intranet local, y los sube como
/// "correo.json" a la biblioteca "Pendientes" del sitio. Cada archivo se comparte solo con su usuario (permiso de
/// lectura, sin correo de aviso); la biblioteca no hereda permisos, así nadie más ve los pendientes de otros.
/// Usa la misma app de Entra ID que los indicadores (requiere Sites.Selected con control total en el sitio).
/// La biblioteca la crea un administrador; si no existe, no se hace nada.
/// </summary>
public sealed class PendientesIntranetService(
    IntranetSharePointService intranet, IServiceScopeFactory scopes, IConfiguration configuracion, ILogger<PendientesIntranetService> registro)
{
    public const string NombreBiblioteca = "Pendientes";
    private const string Graph = "https://graph.microsoft.com/v1.0";
    private static readonly CultureInfo Mx = CultureInfo.GetCultureInfo("es-MX");
    private static readonly string[] Meses = ["Ene", "Feb", "Mar", "Abr", "May", "Jun", "Jul", "Ago", "Sep", "Oct", "Nov", "Dic"];

    /// <summary>
    /// Dominios de correo de la organización (Intranet:DominiosPendientes, separados por coma; por omisión cga.bar). Un
    /// correo de otro dominio no se comparte: SharePoint lo invitaría como usuario externo.
    /// </summary>
    private HashSet<string> Dominios() => (configuracion["Intranet:DominiosPendientes"] ?? "cga.bar")
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Pendientes de un resumen, del más grave al más leve.</summary>
    public static List<PendienteIntranet> Calcular(ResumenIntranet r, DateTime hoy)
    {
        List<PendienteIntranet> lista = [];
        DateTime limite = hoy.AddDays(-17);
        int anio = limite.Year;
        int vencidos = limite.Month - 1; // meses del ejercicio que ya debían presentarse (vencen el 17 del mes siguiente)

        foreach (EmpresaResumenIntranet e in r.Empresas)
        {
            void Agregar(string categoria, string nivel, string titulo, string detalle) =>
                lista.Add(new PendienteIntranet(e.Nombre, e.Rfc, categoria, nivel, titulo, detalle));

            foreach ((string nombre, OpinionResumenIntranet? o) in new[] { ("SAT", e.OpinionSat), ("IMSS", e.OpinionImss) })
            {
                if (o is null)
                    continue;

                string emitida = o.Emitida is DateTime f ? $"Emitida el {f:dd/MM/yyyy}" : "";
                int dias = o.Emitida is DateTime fe ? (hoy - fe.Date).Days : 0;

                if (o.Sentido == "NEGATIVO")
                    Agregar("opinion", "rojo", $"Opinión {nombre} negativa", emitida);
                else if (o.Sentido is "POSITIVO" or "SIN OBLIGACIONES")
                {
                    if (dias > 30)
                        Agregar("opinion", "amarillo", $"Opinión {nombre} de hace {dias} días", emitida + " · conviene renovarla");
                }
                else if (!string.IsNullOrWhiteSpace(o.Sentido))
                    Agregar("opinion", "amarillo", $"Opinión {nombre}: {Mx.TextInfo.ToTitleCase(o.Sentido.ToLowerInvariant())}", emitida);
            }

            if (e.Buzon is { } b)
            {
                string consultado = $"Consultado el {b.Consultado:dd/MM/yyyy}";
                int sinConsultar = (hoy - b.Consultado.Date).Days;

                if (b.VigilanciaProfunda > 0)
                    Agregar("buzon", "rojo", "Buzón: vigilancia profunda", consultado);
                else if (b.InvitacionesVigentes > 0)
                    Agregar("buzon", "rojo", b.InvitacionesVigentes == 1 ? "Buzón: 1 invitación del SAT" : $"Buzón: {b.InvitacionesVigentes} invitaciones del SAT", consultado);
                else if (sinConsultar > 7)
                    Agregar("buzon", "amarillo", $"Buzón sin consultar en {sinConsultar} días", consultado);
                else if (b.NotificacionesUltimos30Dias > 0)
                    Agregar("buzon", "amarillo", b.NotificacionesUltimos30Dias == 1 ? "Buzón: 1 notificación reciente" : $"Buzón: {b.NotificacionesUltimos30Dias} notificaciones recientes", consultado);
            }

            foreach ((string nombre, DateTime? vence) in new[] { ("e.firma", e.EfirmaVence), ("CSD", e.CsdVence) })
            {
                if (vence is not DateTime v)
                    continue;

                int dias = (v.Date - hoy).Days;
                if (dias < 0)
                    Agregar("certificado", "rojo", $"{nombre} vencido", $"Venció el {v:dd/MM/yyyy}");
                else if (dias <= ResumenIntranetService.DiasAvisoCertificado)
                    Agregar("certificado", "amarillo", dias == 1 ? $"{nombre} vence mañana" : $"{nombre} vence en {dias} días", $"Vence el {v:dd/MM/yyyy}");
            }

            // Declaraciones: solo en empresas con acuses cargados; la DIOT, solo si ya tiene alguna.
            if (e.Declaraciones.Count > 0 && vencidos > 0)
            {
                foreach ((string tipo, string nombre) in new[] { ("MENSUAL", "mensuales"), ("DIOT", "DIOT") })
                {
                    if (tipo == "DIOT" && !e.Declaraciones.Any(d => d.Tipo == "DIOT"))
                        continue;

                    HashSet<int> hechos = e.Declaraciones.Where(d => d.Tipo == tipo && d.Ejercicio == anio).Select(d => d.Periodo).ToHashSet();
                    List<int> faltan = Enumerable.Range(1, vencidos).Where(m => !hechos.Contains(m)).ToList();

                    if (faltan.Count > 0)
                        Agregar("declaraciones", "amarillo",
                            faltan.Count == 1 ? $"Falta 1 declaración {(tipo == "DIOT" ? "DIOT" : "mensual")}" : $"Faltan {faltan.Count} declaraciones {nombre}",
                            $"{anio}: {string.Join(", ", faltan.Select(m => Meses[m - 1]))}");
                }
            }
        }

        return lista
            .OrderBy(p => p.Nivel == "rojo" ? 0 : 1)
            .ThenBy(p => p.Categoria switch { "opinion" => 0, "buzon" => 1, "certificado" => 2, _ => 3 })
            .ThenBy(p => p.Empresa, StringComparer.Create(Mx, true))
            .ToList();
    }

    /// <summary>Sube los pendientes de todos los usuarios. Devuelve cuántos archivos se escribieron, o null sin conexión o sin biblioteca.</summary>
    public async Task<int?> PublicarAsync(CancellationToken ct = default)
    {
        if (await intranet.GraphAsync(ct) is not var (cliente, sitioId))
            return null;

        using (cliente)
        {
            JsonNode drives = await IntranetSharePointService.GraphEnviarAsync(cliente, HttpMethod.Get, $"{Graph}/sites/{sitioId}/drives?$select=id,name", null, ct);
            string? driveId = drives["value"]!.AsArray()
                .FirstOrDefault(d => string.Equals(d?["name"]?.GetValue<string>(), NombreBiblioteca, StringComparison.OrdinalIgnoreCase))?["id"]?.GetValue<string>();

            if (driveId is null)
            {
                registro.LogInformation("Mis pendientes: no existe la biblioteca {Biblioteca} en el sitio de la intranet", NombreBiblioteca);
                return null;
            }

            HashSet<string> dominios = Dominios();
            List<(string Correo, ResumenIntranet Resumen)> resumenes = [];

            using (IServiceScope scope = scopes.CreateScope())
            {
                PostgreSqlRepository repo = scope.ServiceProvider.GetRequiredService<PostgreSqlRepository>();
                ResumenIntranetService resumen = scope.ServiceProvider.GetRequiredService<ResumenIntranetService>();

                foreach (string correo in repo.ObtenerUsuarios()
                             .Where(u => u.Activo && u.Email.Contains('@') && dominios.Contains(u.Email.Split('@')[1].Trim()))
                             .Select(u => u.Email.Trim().ToLowerInvariant())
                             .Distinct())
                {
                    if (resumen.Obtener(correo) is { } r)
                        resumenes.Add((correo, r));
                }
            }

            DateTime hoy = DateTime.Today;
            HashSet<string> escritos = new(StringComparer.OrdinalIgnoreCase);

            foreach ((string correo, ResumenIntranet r) in resumenes)
            {
                List<PendienteIntranet> pendientes = Calcular(r, hoy);
                JsonNode contenido = JsonSerializer.SerializeToNode(new
                {
                    usuario = r.Usuario,
                    generado = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                    empresas = r.Empresas.Count,
                    rojos = pendientes.Count(p => p.Nivel == "rojo"),
                    pendientes = pendientes.Select(p => new { empresa = p.Empresa, rfc = p.Rfc, categoria = p.Categoria, nivel = p.Nivel, titulo = p.Titulo, detalle = p.Detalle }),
                    // Resumen completo (el mismo de /interno/intranet/resumen): lo usa la pestaña CFDI Manager de la
                    // CGA Intranet, que pinta Mis empresas con misempresas.js. En camelCase, igual que el endpoint.
                    resumen = r,
                }, JsonSerializerOptions.Web)!;

                string nombre = correo + ".json";
                JsonNode item = await IntranetSharePointService.GraphEnviarAsync(cliente, HttpMethod.Put,
                    $"{Graph}/drives/{driveId}/root:/{Uri.EscapeDataString(nombre)}:/content", contenido, ct);
                await CompartirAsync(cliente, driveId, item["id"]!.GetValue<string>(), correo, ct);
                escritos.Add(nombre);
            }

            // Archivos de usuarios que ya no están activos (o cambiaron de correo).
            JsonNode hijos = await IntranetSharePointService.GraphEnviarAsync(cliente, HttpMethod.Get, $"{Graph}/drives/{driveId}/root/children?$select=id,name&$top=999", null, ct);
            foreach (JsonNode? h in hijos["value"]!.AsArray())
            {
                string nombre = h?["name"]?.GetValue<string>() ?? "";
                if (nombre.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !escritos.Contains(nombre))
                    await IntranetSharePointService.GraphEnviarAsync(cliente, HttpMethod.Delete, $"{Graph}/drives/{driveId}/items/{h!["id"]!.GetValue<string>()}", null, ct);
            }

            return escritos.Count;
        }
    }

    /// <summary>Da permiso de lectura del archivo a su usuario, si aún no lo tiene (sin mandarle correo).</summary>
    private static async Task CompartirAsync(HttpClient cliente, string driveId, string itemId, string correo, CancellationToken ct)
    {
        JsonNode permisos = await IntranetSharePointService.GraphEnviarAsync(cliente, HttpMethod.Get, $"{Graph}/drives/{driveId}/items/{itemId}/permissions", null, ct);
        bool yaTiene = permisos["value"]!.AsArray().Any(p =>
            new[] { p?["grantedToV2"]?["user"]?["email"], p?["grantedToV2"]?["siteUser"]?["loginName"], p?["grantedTo"]?["user"]?["email"] }
                .Any(v => v?.GetValue<string>() is string s && s.Contains(correo, StringComparison.OrdinalIgnoreCase)));

        if (yaTiene)
            return;

        await IntranetSharePointService.GraphEnviarAsync(cliente, HttpMethod.Post, $"{Graph}/drives/{driveId}/items/{itemId}/invite", new JsonObject
        {
            ["recipients"] = new JsonArray(new JsonObject { ["email"] = correo }),
            ["roles"] = new JsonArray("read"),
            ["requireSignIn"] = true,
            ["sendInvitation"] = false,
        }, ct);
    }
}

/// <summary>Sube "Mis pendientes" a la intranet de SharePoint cada 30 minutos (de 6 a 23 h).</summary>
public sealed class PendientesIntranetHostedService(PendientesIntranetService pendientes, ILogger<PendientesIntranetHostedService> registro) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        string ultimoError = "";

        try
        {
            await Task.Delay(TimeSpan.FromMinutes(3), ct);

            while (!ct.IsCancellationRequested)
            {
                if (DateTime.Now.Hour is >= 6 and < 23)
                {
                    try
                    {
                        await pendientes.PublicarAsync(ct);
                        ultimoError = "";
                    }
                    catch (Exception ex) when (!ct.IsCancellationRequested)
                    {
                        if (ex.Message != ultimoError)
                            registro.LogWarning(ex, "Mis pendientes en la intranet");

                        ultimoError = ex.Message;
                    }
                }

                await Task.Delay(TimeSpan.FromMinutes(30), ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
