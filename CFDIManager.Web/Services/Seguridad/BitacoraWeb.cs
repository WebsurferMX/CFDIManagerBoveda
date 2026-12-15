using System.Net;
using System.Security.Claims;
using CFDIParser.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Server.Circuits;
using Microsoft.JSInterop;

namespace CFDIManager.Web.Services.Seguridad;

/// <summary>
/// Pone al usuario del circuito en <see cref="Bitacora.Actual"/> durante cada acción de la pantalla (clic, captura…);
/// los servicios y los Task.Run que salen de ella lo heredan.
/// </summary>
public sealed class CircuitoBitacora(AuthenticationStateProvider autenticacion, EmpresaContext empresa, NavigationManager navegacion,
    IHttpContextAccessor http) : CircuitHandler
{
    // Al crear el circuito todavía está la petición HTTP de la conexión; después ya no.
    private readonly string _equipo = BitacoraWeb.Equipo(http.HttpContext);

    public override Func<CircuitInboundActivityContext, Task> CreateInboundActivityHandler(Func<CircuitInboundActivityContext, Task> siguiente) =>
        async actividad =>
        {
            ClaimsPrincipal usuario = (await autenticacion.GetAuthenticationStateAsync()).User;
            Bitacora.Actual = BitacoraWeb.Contexto(usuario, _equipo, () => empresa.EmpresaId,
                () => BitacoraWeb.Pantalla(navegacion.ToBaseRelativePath(navegacion.Uri)));
            await siguiente(actividad);
        };
}

public static class BitacoraWeb
{
    public static ContextoBitacora Contexto(ClaimsPrincipal usuario, string equipo, Func<long?>? empresa = null, Func<string>? pantalla = null) => new()
    {
        UsuarioId = AccesoEmpresasService.ObtenerUsuarioId(usuario),
        Usuario = usuario.Identity?.Name is { Length: > 0 } nombre ? nombre : "Sin sesión",
        Equipo = equipo,
        EmpresaId = empresa,
        Pantalla = pantalla
    };

    /// <summary>IP del equipo del usuario ("Servidor" si entró desde el propio equipo).</summary>
    public static string Equipo(HttpContext? http) => http?.Connection.RemoteIpAddress is not IPAddress ip ? ""
        : IPAddress.IsLoopback(ip) ? "Servidor"
        : (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();

    /// <summary>Nombre del menú al que pertenece la ruta; sin menú, la ruta.</summary>
    public static string Pantalla(string ruta)
    {
        ruta = ruta.Split('?', '#')[0].Trim('/');
        return Tareas.Catalogo
            .Where(t => t.Ruta == "" ? ruta == "" : ruta == t.Ruta || ruta.StartsWith(t.Ruta + "/", StringComparison.OrdinalIgnoreCase))
            .MaxBy(t => t.Ruta.Length)?.Nombre.Replace('\n', ' ') ?? ruta;
    }

    /// <summary>Entrega un archivo al navegador y lo registra en la bitácora. Todas las descargas en base64 pasan por aquí.</summary>
    public static async Task DescargarArchivoAsync(this IJSRuntime js, string nombre, string tipoContenido, string base64)
    {
        await js.InvokeVoidAsync("descargarArchivoBase64", nombre, tipoContenido, base64);
        Bitacora.Registrar(TipoMovimiento.Salida, null, "Descargar archivo", nombre);
    }
}
