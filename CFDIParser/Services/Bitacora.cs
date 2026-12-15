namespace CFDIParser.Services;

/// <summary>Clase de movimiento de la bitácora (columna tipo).</summary>
public static class TipoMovimiento
{
    /// <summary>Información que sale de la app: SINUBE, SAT, correo y archivos descargados.</summary>
    public const string Salida = "SALIDA";

    /// <summary>Información que entra: descargas del SAT e importaciones.</summary>
    public const string Entrada = "ENTRADA";

    /// <summary>Altas, cambios y bajas dentro de la app.</summary>
    public const string Cambio = "CAMBIO";

    /// <summary>XML o PDF abierto en pantalla (el navegador permite guardarlo).</summary>
    public const string Consulta = "CONSULTA";

    /// <summary>Entradas, salidas e intentos fallidos de sesión.</summary>
    public const string Sesion = "SESION";

    public static readonly (string Clave, string Nombre)[] Todos =
        [(Salida, "Salidas"), (Entrada, "Entradas"), (Cambio, "Cambios"), (Consulta, "Consultas"), (Sesion, "Sesiones")];
}

/// <summary>Quién hace el movimiento y desde dónde. La pantalla y la empresa se leen al registrar.</summary>
public sealed class ContextoBitacora
{
    public long? UsuarioId { get; init; }
    public string Usuario { get; init; } = "";
    public string Equipo { get; init; } = "";
    public Func<long?>? EmpresaId { get; init; }
    public Func<string>? Pantalla { get; init; }
}

/// <summary>
/// Bitácora de movimientos: una fila por movimiento en bitacora_movimientos, que la app solo agrega y consulta.
/// El usuario sale de <see cref="Actual"/> (lo ponen CircuitoBitacora y el middleware de Program.cs y lo heredan los
/// Task.Run); sin contexto es un proceso en segundo plano y queda como <see cref="Sistema"/>.
/// Nunca se registran contraseñas, y un fallo al registrar no detiene la operación.
/// </summary>
public static class Bitacora
{
    public const string Sistema = "Sistema (automático)";

    private static readonly AsyncLocal<ContextoBitacora?> Contexto = new();
    private static string? _cadena;
    private static Action<Exception>? _alFallar;

    public static ContextoBitacora? Actual
    {
        get => Contexto.Value;
        set => Contexto.Value = value;
    }

    public static void Configurar(string cadena, Action<Exception> alFallar)
    {
        _cadena = cadena;
        _alFallar = alFallar;
    }

    /// <param name="modulo">null = la pantalla donde está el usuario.</param>
    /// <param name="empresaId">null = la empresa activa del usuario; 0 = el movimiento no es de una empresa.</param>
    /// <param name="error">Motivo si no se completó; null = correcto.</param>
    /// <param name="usuario">Solo para la sesión, cuando todavía no hay (o ya no hay) contexto.</param>
    public static void Registrar(string tipo, string? modulo, string accion, string detalle = "", long? empresaId = null,
        string? error = null, (long? Id, string Nombre)? usuario = null)
    {
        if (_cadena is null)
            return;

        try
        {
            ContextoBitacora? c = Actual;
            string pantalla = Leer(c?.Pantalla) ?? "";

            new PostgreSqlRepository(_cadena).AgregarMovimiento(new MovimientoDto
            {
                UsuarioId = usuario is null ? c?.UsuarioId : usuario.Value.Id,
                Usuario = usuario?.Nombre ?? (c is null ? Sistema : c.Usuario),
                Equipo = c?.Equipo ?? "",
                EmpresaId = (empresaId ?? Leer(c?.EmpresaId)) is long e and > 0 ? e : null,
                Tipo = tipo,
                Modulo = modulo ?? (pantalla == "" ? "General" : pantalla),
                Accion = accion,
                Detalle = Recortar(detalle),
                Correcto = error is null,
                Error = Recortar(error ?? "")
            });
        }
        catch (Exception ex)
        {
            _alFallar?.Invoke(ex);
        }
    }

    /// <summary>Ejecuta la operación y registra cómo terminó, también si falla o se cancela.</summary>
    public static async Task<T> RegistrarAsync<T>(string tipo, string? modulo, string accion, long? empresaId,
        Func<Task<T>> operacion, Func<T, string>? detalle = null, string datos = "", Func<T, string?>? error = null)
    {
        T resultado;

        try
        {
            resultado = await operacion();
        }
        catch (Exception ex)
        {
            Registrar(tipo, modulo, accion, datos, empresaId, ex is OperationCanceledException ? "Cancelado" : ex.Message);
            throw;
        }

        Registrar(tipo, modulo, accion, string.Join(" · ", new[] { datos, detalle?.Invoke(resultado) ?? "" }.Where(x => x != "")),
            empresaId, error?.Invoke(resultado));
        return resultado;
    }

    // La pantalla puede haberse cerrado mientras terminaba el proceso.
    private static T? Leer<T>(Func<T>? dato)
    {
        try { return dato is null ? default : dato(); }
        catch (Exception) { return default; }
    }

    private static string Recortar(string texto) => texto.Length <= 4000 ? texto : texto[..3999] + "…";
}
