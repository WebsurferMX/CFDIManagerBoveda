namespace CFDIManager.Web.Services.Sat;

/// <summary>
/// Cuando el SAT corta la conexión (sin respuesta, respuesta cortada a la mitad, TLS interrumpido), la petición se
/// repite hasta 3 veces en total, con una pausa corta entre intentos. Si las tres fallan, el error sale con un
/// mensaje en español en lugar del texto técnico de .NET. No se reintentan las cancelaciones ni el tiempo agotado.
/// </summary>
internal sealed class ReintentoConexionSat : DelegatingHandler
{
    public const string Mensaje = "El portal del SAT no respondió; intenta de nuevo en unos minutos.";

    private static readonly TimeSpan[] Pausas = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5)];

    /// <summary>Para AddHttpMessageHandler (la fábrica asigna el manejador interno).</summary>
    public ReintentoConexionSat()
    {
    }

    public ReintentoConexionSat(HttpMessageHandler interno)
        : base(interno)
    {
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage solicitud, CancellationToken ct)
    {
        // Un HttpRequestMessage no se puede enviar dos veces: el cuerpo se guarda para armar copias.
        byte[]? cuerpo = solicitud.Content is null ? null : await solicitud.Content.ReadAsByteArrayAsync(ct);
        HttpRequestMessage actual = solicitud;

        for (int intento = 0; ; intento++)
        {
            HttpResponseMessage? respuesta = null;

            try
            {
                respuesta = await base.SendAsync(actual, ct);

                // El corte suele llegar a media lectura del cuerpo: se lee aquí para poder reintentarlo.
                await respuesta.Content.LoadIntoBufferAsync(ct);
                return respuesta;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && !ct.IsCancellationRequested)
            {
                respuesta?.Dispose();

                if (intento >= Pausas.Length)
                    throw new HttpRequestException(Mensaje, ex);

                await Task.Delay(Pausas[intento], ct);
                actual = Copiar(solicitud, cuerpo);
            }
        }
    }

    private static HttpRequestMessage Copiar(HttpRequestMessage original, byte[]? cuerpo)
    {
        var copia = new HttpRequestMessage(original.Method, original.RequestUri)
        {
            Version = original.Version,
            VersionPolicy = original.VersionPolicy
        };

        foreach (KeyValuePair<string, IEnumerable<string>> h in original.Headers)
            copia.Headers.TryAddWithoutValidation(h.Key, h.Value);

        foreach (KeyValuePair<string, object?> o in original.Options)
            ((IDictionary<string, object?>)copia.Options).Add(o.Key, o.Value);

        if (cuerpo is not null && original.Content is not null)
        {
            copia.Content = new ByteArrayContent(cuerpo);

            foreach (KeyValuePair<string, IEnumerable<string>> h in original.Content.Headers)
                copia.Content.Headers.TryAddWithoutValidation(h.Key, h.Value);
        }

        return copia;
    }
}
