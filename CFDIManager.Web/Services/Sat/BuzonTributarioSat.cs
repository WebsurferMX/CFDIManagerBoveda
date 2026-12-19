using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CFDIManager.Web.Services.Sat;

/// <summary>PDF guardado de un comunicado o de una notificación: nombre a mostrar y archivo (carpeta/archivo.pdf).</summary>
public sealed record DocumentoBuzon(string Nombre, string Archivo);

/// <summary>Un mensaje de Mis comunicados del Buzón Tributario.</summary>
public sealed class ComunicadoBuzon
{
    public DateTime? Fecha { get; set; }
    public string Texto { get; set; } = "";
    public string Detalle { get; set; } = "";

    /// <summary>
    /// El detalle con formato (párrafos, negritas, tablas), ya limpio con <see cref="HtmlBuzon"/>; "" en los guardados
    /// antes del 19/12/2026, que solo tienen <see cref="Detalle"/>.
    /// </summary>
    public string DetalleHtml { get; set; } = "";

    /// <summary>PDF del comunicado (comunicados/….pdf), o null si el SAT no trae o no se pudo bajar.</summary>
    public string? Archivo { get; set; }

    /// <summary>Invitaciones: cuándo se vio por primera vez en el buzón (se guardan aunque el SAT la quite).</summary>
    public DateTime? Guardada { get; set; }

    /// <summary>
    /// Invitación del SAT (vigilancia profunda, "Te invitamos a revisar…"): mensaje sin PDF que el SAT quita de Comunicados
    /// al leerse o a los 30 días.
    /// </summary>
    [JsonIgnore]
    public bool EsInvitacion =>
        Archivo is null && (Texto.Contains("invit", StringComparison.OrdinalIgnoreCase) ||
                            Detalle.Contains("te invitamos", StringComparison.OrdinalIgnoreCase));

    [JsonIgnore]
    public string Clave => $"{Fecha:yyyyMMddHHmm}|{Texto.Trim()}";
}

/// <summary>Un acto de Mis notificaciones del Buzón Tributario (notificado o pendiente de notificar).</summary>
public sealed class NotificacionBuzon
{
    /// <summary>Carpeta del árbol del SAT (Notificaciones/Notificados…).</summary>
    public string Carpeta { get; set; } = "";
    public string Folio { get; set; } = "";
    public string Autoridad { get; set; } = "";
    public string Acto { get; set; } = "";

    /// <summary>Como la muestra el SAT (dd/MM/yyyy).</summary>
    public string Fecha { get; set; } = "";
    public List<DocumentoBuzon> Documentos { get; set; } = [];

    public DateTime? FechaValor =>
        DateTime.TryParseExact(Fecha, ["dd/MM/yyyy", "d/M/yyyy", "dd/MM/yyyy HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime f) ? f : null;
}

/// <summary>
/// Lo leído del Buzón Tributario de una empresa. Se guarda en Storage\BuzonTributario\{empresa}\buzon.json, con los PDF
/// en las subcarpetas comunicados y notificaciones, para mostrarlo sin volver a entrar al SAT.
/// </summary>
public sealed class BuzonTributarioSat
{
    public const string CarpetaComunicados = "comunicados";
    public const string CarpetaNotificaciones = "notificaciones";

    public DateTime Leido { get; set; }
    public List<ComunicadoBuzon> Comunicados { get; set; } = [];
    public List<NotificacionBuzon> Notificaciones { get; set; } = [];

    /// <summary>Invitaciones vistas en alguna consulta; se conservan aunque el SAT ya no las muestre.</summary>
    public List<ComunicadoBuzon> Invitaciones { get; set; } = [];

    /// <summary>Suma a las guardadas las invitaciones de los comunicados (de esta consulta y de la anterior).</summary>
    public void ConservarInvitaciones(BuzonTributarioSat? anterior)
    {
        DateTime ahora = Leido == default ? DateTime.Now : Leido;
        var todas = new Dictionary<string, ComunicadoBuzon>();

        // Cada una con la fecha en que se vio por primera vez: la guardada, o la de la consulta en que apareció.
        IEnumerable<(ComunicadoBuzon C, DateTime Visto)> fuentes =
            (anterior?.Invitaciones ?? []).Select(c => (c, c.Guardada ?? anterior!.Leido))
            .Concat(Invitaciones.Select(c => (c, c.Guardada ?? ahora)))
            .Concat((anterior?.Comunicados ?? []).Where(c => c.EsInvitacion).Select(c => (c, anterior!.Leido)))
            .Concat(Comunicados.Where(c => c.EsInvitacion).Select(c => (c, ahora)));

        foreach ((ComunicadoBuzon c, DateTime visto) in fuentes)
        {
            if (todas.TryGetValue(c.Clave, out ComunicadoBuzon? ya))
            {
                ya.Guardada = ya.Guardada is DateTime g && g <= visto ? g : visto;
                // Las guardadas antes del formato lo toman de una consulta nueva en que la invitación siga en el buzón.
                if (ya.DetalleHtml == "")
                    ya.DetalleHtml = c.DetalleHtml;
            }
            else
                todas[c.Clave] = new ComunicadoBuzon { Fecha = c.Fecha, Texto = c.Texto, Detalle = c.Detalle, DetalleHtml = c.DetalleHtml, Guardada = visto };
        }

        Invitaciones = todas.Values.OrderByDescending(c => c.Fecha ?? DateTime.MinValue).ToList();
    }

    /// <summary>Si la invitación sigue en Comunicados de la última consulta.</summary>
    public bool SigueEnBuzon(ComunicadoBuzon invitacion) => Comunicados.Any(c => c.Clave == invitacion.Clave);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static string Carpeta(long empresaId) => CarpetaStorage.Ruta("BuzonTributario", empresaId.ToString(CultureInfo.InvariantCulture));

    public void Guardar(long empresaId)
    {
        Directory.CreateDirectory(Carpeta(empresaId));
        File.WriteAllText(Path.Combine(Carpeta(empresaId), "buzon.json"), JsonSerializer.Serialize(this, Json));
    }

    public static BuzonTributarioSat? Leer(long empresaId)
    {
        string ruta = Path.Combine(Carpeta(empresaId), "buzon.json");

        try
        {
            return File.Exists(ruta) ? JsonSerializer.Deserialize<BuzonTributarioSat>(File.ReadAllText(ruta)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Ruta del PDF de un comunicado o notificación, o null si no es un archivo del buzón de la empresa.</summary>
    public static string? RutaPdf(long empresaId, string carpeta, string archivo)
    {
        if (carpeta is not (CarpetaComunicados or CarpetaNotificaciones) ||
            Path.GetFileName(archivo) != archivo ||
            !archivo.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string ruta = Path.Combine(Carpeta(empresaId), carpeta, archivo);
        return File.Exists(ruta) ? ruta : null;
    }
}
