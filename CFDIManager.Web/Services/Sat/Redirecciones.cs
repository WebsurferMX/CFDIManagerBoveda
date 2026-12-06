namespace CFDIManager.Web.Services.Sat;

/// <summary>Para los portales del SAT con captcha: el HttpClient se crea con AllowAutoRedirect = false y este manejador
/// sigue los redireccionamientos como el navegador, anotando cada salto (método, URL, estado, Location) para el diagnóstico.</summary>
internal sealed class Redirecciones(HttpMessageHandler interno, List<string> bitacora) : DelegatingHandler(interno)
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
    {
        HttpResponseMessage r = await base.SendAsync(solicitud, ct);

        for (int i = 0; i < 12; i++)
        {
            Uri url = solicitud.RequestUri!;
            Uri? destino = r.Headers.Location is { } l ? (l.IsAbsoluteUri ? l : new Uri(url, l)) : null;

            lock (bitacora)
                bitacora.Add($"{DateTime.Now:HH:mm:ss} {solicitud.Method} {url} -> {(int)r.StatusCode}{(destino is null ? "" : $" Location: {destino}")}");

            if ((int)r.StatusCode is not (301 or 302 or 303 or 307 or 308) || destino is null)
                break;

            // Location relativa sin fragmento: el navegador conserva el fragmento; aquí no importa.
            bool conservaMetodo = (int)r.StatusCode is 307 or 308;
            var siguiente = new HttpRequestMessage(conservaMetodo ? solicitud.Method : HttpMethod.Get, destino);

            foreach (KeyValuePair<string, IEnumerable<string>> h in solicitud.Headers)
            {
                if (!h.Key.Equals("Origin", StringComparison.OrdinalIgnoreCase) && !h.Key.Equals("Referer", StringComparison.OrdinalIgnoreCase))
                    siguiente.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }

            siguiente.Headers.Referrer = solicitud.Headers.Referrer;

            if (conservaMetodo && solicitud.Content is not null)
                siguiente.Content = new ByteArrayContent(await solicitud.Content.ReadAsByteArrayAsync(ct)) { Headers = { ContentType = solicitud.Content.Headers.ContentType } };

            r.Dispose();
            solicitud = siguiente;
            r = await base.SendAsync(solicitud, ct);
        }

        r.RequestMessage = solicitud;
        return r;
    }
}
