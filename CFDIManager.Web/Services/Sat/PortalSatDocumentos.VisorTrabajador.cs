namespace CFDIManager.Web.Services.Sat;

// Visor de nómina del patrón: "Consultar información de un trabajador". En Home/Inicio la opción es TipoConsulta = 1 del
// formulario ajax /Home/ConsultaInformacion; responde con el formulario /Home/ConsultaParametros (RfcConsulta y
// EjercicioConsulta), que regresa el "Acumulado Anual por Patrón" (Home/Consulta) con el botón "Detalle mensual"
// (formulario /Home/DetalleMensualCFDIParametros con campos cifrados, como el del detalle global).
public sealed partial class PortalSatDocumentos
{
    /// <summary>Acumulado y detalle mensual de cada RFC, en la misma sesión; un RFC que falla no detiene a los demás.</summary>
    private async Task<List<TrabajadorVisorNominaSat>> LeerTrabajadoresAsync(Respuesta inicio, int ejercicio, IReadOnlyList<string> rfcs, IProgress<string>? progreso, CancellationToken ct)
    {
        var trabajadores = new List<TrabajadorVisorNominaSat>();
        if (rfcs.Count == 0)
            return trabajadores;

        Respuesta opcion = await PostVisorAjaxAsync(new Uri(inicio.Url, "/Home/ConsultaInformacion"),
            new() { ["TipoConsulta"] = "1", ["Ejercicio"] = ejercicio.ToString() }, inicio.Url, ct);
        Diagnostico($"visor-t1-opcion-{ejercicio}.html", opcion);

        var consulta = new Uri(opcion.Url, "/Home/ConsultaParametros");
        int seguidos = 0;

        foreach ((string rfc, int i) in rfcs.Select((r, i) => (r, i + 1)))
        {
            ct.ThrowIfCancellationRequested();
            progreso?.Report($"Trabajador {i} de {rfcs.Count} · {rfc}…");

            try
            {
                Respuesta acumulado = await PostVisorAjaxAsync(consulta,
                    new() { ["RfcConsulta"] = rfc, ["EjercicioConsulta"] = ejercicio.ToString() }, opcion.Url, ct);
                if (trabajadores.Count == 0)
                    Diagnostico($"visor-t2-trabajador-{ejercicio}.html", acumulado);

                Respuesta? mensual = await FormularioVisorAsync(acumulado, "DetalleMensualCFDIParametros",
                    trabajadores.Count == 0 ? $"visor-t3-mensual-{ejercicio}.html" : $"visor-t3-ultimo-mensual-{ejercicio}.html", ct);

                trabajadores.Add(TrabajadorVisorNominaSat.Leer(rfc, acumulado.Html, mensual?.Html ?? ""));
                seguidos = 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // Tres fallas seguidas: el SAT cortó la sesión; se queda con los que ya se leyeron.
                if (++seguidos >= 3)
                    break;
            }
        }

        return trabajadores;
    }

    private async Task<Respuesta> PostVisorAjaxAsync(Uri url, Dictionary<string, string> campos, Uri referer, CancellationToken ct)
    {
        using var solicitud = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(campos) };
        solicitud.Headers.Referrer = referer;
        solicitud.Headers.Add("X-Requested-With", "XMLHttpRequest");

        using HttpResponseMessage r = await _http.SendAsync(solicitud, ct);
        return await LeerAsync(r, url, ct);
    }
}
