namespace CFDIManager.Web.Services.Sat;

/// <summary>Para los portales del SAT con captcha: el HttpClient se crea con AllowAutoRedirect = false y este manejador
/// sigue los redireccionamientos como el navegador, anotando cada salto (método, URL, estado, Location) para el diagnóstico.
/// Cada salto pasa por ReintentoConexionSat: si el SAT corta la conexión se repite ese salto, no toda la cadena.</summary>
internal sealed class Redirecciones(HttpClientHandler interno, List<string> bitacora) : DelegatingHandler(new ReintentoConexionSat(interno))
{
    private static readonly HashSet<string> NoSeCopian = new(StringComparer.OrdinalIgnoreCase) { "Origin", "Referer", "Cookie", "Host" };

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
    {
        string enviadas = CookiesPara(solicitud.RequestUri!);
        HttpResponseMessage r = await base.SendAsync(solicitud, ct);

        for (int i = 0; i < 12; i++)
        {
            Uri url = solicitud.RequestUri!;
            Uri? destino = r.Headers.Location is { } l ? (l.IsAbsoluteUri ? l : new Uri(url, l)) : null;

            lock (bitacora)
            {
                bitacora.Add($"{DateTime.Now:HH:mm:ss} {solicitud.Method} {url} -> {(int)r.StatusCode}{(destino is null ? "" : $" Location: {destino}")}");

                // Solo nombres, atributos y una huella corta (para ver si una cookie reemplazó a otra), nunca valores: qué cookies se mandaron y cuáles pide guardar el SAT.
                if (enviadas != "")
                    bitacora.Add("    envía: " + enviadas);

                if (r.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? recibidas))
                {
                    foreach (string c in recibidas)
                    {
                        string[] partes = c.Split(';');
                        string atributos = string.Join(";", partes.Skip(1).Select(p => p.Trim()).Where(p => !p.StartsWith("expires", StringComparison.OrdinalIgnoreCase)));
                        string[] par = partes[0].Split('=', 2);
                        bitacora.Add($"    guarda: {par[0].Trim()} #{Huella(par.Length > 1 ? par[1] : "")}; {atributos}");
                    }
                }
            }

            if ((int)r.StatusCode is not (301 or 302 or 303 or 307 or 308) || destino is null)
                break;

            // Location relativa sin fragmento: el navegador conserva el fragmento; aquí no importa.
            bool conservaMetodo = (int)r.StatusCode is 307 or 308;
            var siguiente = new HttpRequestMessage(conservaMetodo ? solicitud.Method : HttpMethod.Get, destino);

            // Sin Cookie: el manejador la agrega a la solicitud al enviarla; copiarla mandaría al siguiente salto las
            // cookies del anterior (de otro sitio o ya reemplazadas por el Set-Cookie de esta respuesta).
            foreach (KeyValuePair<string, IEnumerable<string>> h in solicitud.Headers)
            {
                if (!NoSeCopian.Contains(h.Key))
                    siguiente.Headers.TryAddWithoutValidation(h.Key, h.Value);
            }

            siguiente.Headers.Referrer = solicitud.Headers.Referrer;

            if (conservaMetodo && solicitud.Content is not null)
                siguiente.Content = new ByteArrayContent(await solicitud.Content.ReadAsByteArrayAsync(ct)) { Headers = { ContentType = solicitud.Content.Headers.ContentType } };

            r.Dispose();
            solicitud = siguiente;
            enviadas = CookiesPara(destino);
            r = await base.SendAsync(solicitud, ct);
        }

        r.RequestMessage = solicitud;
        return r;
    }

    // Lo que el contenedor mandará a la URL (el manejador agrega la cookie por dentro, no en solicitud.Headers).
    private string CookiesPara(Uri url) =>
        interno.UseCookies
            ? string.Join(", ", interno.CookieContainer.GetCookies(url).Select(c => $"{c.Name} #{Huella(c.Value)} ({c.Domain}{c.Path})"))
            : "";

    private static string Huella(string valor) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(valor.Trim())))[..6];
}
