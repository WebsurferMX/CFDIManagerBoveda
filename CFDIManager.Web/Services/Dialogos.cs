namespace CFDIManager.Web.Services;

/// <summary>Color e icono del cuadro de diálogo.</summary>
public enum TipoDialogo
{
    /// <summary>Azul, signo de interrogación: confirmar una acción normal.</summary>
    Pregunta,

    /// <summary>Cian, "i": solo informa.</summary>
    Info,

    /// <summary>Ámbar, triángulo: la acción tiene consecuencias que conviene leer.</summary>
    Advertencia,

    /// <summary>Rojo, bote de basura: borra o cancela algo.</summary>
    Peligro,

    /// <summary>Verde, palomita.</summary>
    Exito,
}

/// <summary>Un cuadro de diálogo abierto, que espera la respuesta de la persona.</summary>
public sealed class Dialogo
{
    public required string Titulo { get; init; }
    public required string Mensaje { get; init; }
    public string? Detalle { get; init; }
    public TipoDialogo Tipo { get; init; }
    public string TextoAceptar { get; init; } = "Aceptar";

    /// <summary>null: solo hay botón de aceptar (aviso).</summary>
    public string? TextoCancelar { get; init; } = "Cancelar";

    internal TaskCompletionSource<bool> Respuesta { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
}

/// <summary>
/// Cuadros de diálogo propios (en lugar de confirm/alert del navegador), con color e icono según el tipo.
/// Uno por circuito; los pinta <c>DialogoHost</c> en el layout. Si se piden varios, se muestran uno tras otro.
/// </summary>
public sealed class Dialogos
{
    private readonly Queue<Dialogo> _cola = new();

    /// <summary>Cambió el diálogo a la vista.</summary>
    public event Action? Cambio;

    public Dialogo? Actual => _cola.TryPeek(out Dialogo? d) ? d : null;

    /// <summary>true si la persona acepta; false si cancela o cierra.</summary>
    public Task<bool> ConfirmarAsync(string titulo, string mensaje, TipoDialogo tipo = TipoDialogo.Pregunta,
        string aceptar = "Aceptar", string cancelar = "Cancelar", string? detalle = null) =>
        Mostrar(new Dialogo { Titulo = titulo, Mensaje = mensaje, Detalle = detalle, Tipo = tipo, TextoAceptar = aceptar, TextoCancelar = cancelar });

    /// <summary>Aviso con un solo botón.</summary>
    public Task AvisarAsync(string titulo, string mensaje, TipoDialogo tipo = TipoDialogo.Info, string? detalle = null) =>
        Mostrar(new Dialogo { Titulo = titulo, Mensaje = mensaje, Detalle = detalle, Tipo = tipo, TextoAceptar = "Entendido", TextoCancelar = null });

    private Task<bool> Mostrar(Dialogo dialogo)
    {
        _cola.Enqueue(dialogo);
        Cambio?.Invoke();
        return dialogo.Respuesta.Task;
    }

    internal void Responder(bool aceptar)
    {
        if (!_cola.TryDequeue(out Dialogo? d))
            return;

        Cambio?.Invoke();
        d.Respuesta.TrySetResult(aceptar);
    }

    /// <summary>Al cerrarse el circuito: los que esperan reciben "cancelar".</summary>
    internal void CancelarTodos()
    {
        while (_cola.TryDequeue(out Dialogo? d))
            d.Respuesta.TrySetResult(false);
    }
}
