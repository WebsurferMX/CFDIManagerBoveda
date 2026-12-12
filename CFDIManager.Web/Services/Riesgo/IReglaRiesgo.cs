using CFDIParser.Models;
using Npgsql;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>
/// Una regla del motor de riesgo. Mide su valor x (y los CFDI que lo explican); los umbrales, puntos y penalización se
/// leen de <c>riesgo_reglas</c>, así que se calibran sin recompilar.
/// </summary>
public interface IReglaRiesgo
{
    /// <summary>Clave en riesgo_reglas (T01, F03, C06…).</summary>
    string Id { get; }

    /// <summary>Devuelve null si la regla no aplica a la empresa (p. ej. opinión IMSS sin nómina): no cuenta ni se muestra.</summary>
    Task<ResultadoRegla?> EvaluarAsync(ContextoRiesgo contexto, CancellationToken ct);
}

/// <summary>Lo que mide una regla.</summary>
public sealed class ResultadoRegla
{
    /// <summary>x: proporción, conteo o 1/0 según la regla.</summary>
    public decimal Valor { get; init; }

    /// <summary>Texto para el contador (qué se encontró y de dónde sale).</summary>
    public string Mensaje { get; init; } = "";

    public decimal? Monto { get; init; }

    /// <summary>Estado, RFC u otra clave del peor caso.</summary>
    public string? Clave { get; init; }

    /// <summary>
    /// Penalización crítica que sustituye la del catálogo (T05: +50 si DEFINITIVO, +30 si PRESUNTO). Null = la del catálogo.
    /// </summary>
    public decimal? Penalizacion { get; init; }

    public List<HallazgoCfdiDto> Cfdi { get; init; } = new();

    /// <summary>Falta un dato que captura el usuario (opinión, ISN pagado, ISR enterado): se muestra sin puntos.</summary>
    public bool Aviso { get; init; }

    public static ResultadoRegla Cero(string mensaje = "") => new() { Valor = 0, Mensaje = mensaje };

    public static ResultadoRegla ConAviso(string mensaje, string? clave = null) => new() { Valor = 0, Aviso = true, Mensaje = mensaje, Clave = clave };
}

/// <summary>Datos de una evaluación que comparten las reglas: empresa, mes, ventanas y una conexión abierta.</summary>
public sealed class ContextoRiesgo
{
    public ContextoRiesgo(long empresaId, PerfilFiscalRiesgoDto perfil, int anio, int mes, NpgsqlConnection conexion, CatalogoRiesgoDto? catalogo = null)
    {
        EmpresaId = empresaId;
        Perfil = perfil;
        Anio = anio;
        Mes = mes;
        Conexion = conexion;
        Catalogo = catalogo ?? new CatalogoRiesgoDto();
    }

    public long EmpresaId { get; }
    public PerfilFiscalRiesgoDto Perfil { get; }
    public string Rfc => Perfil.Rfc;
    public int Anio { get; }
    public int Mes { get; }
    public NpgsqlConnection Conexion { get; }
    public CatalogoRiesgoDto Catalogo { get; }

    /// <summary>Ventana de la regla según el catálogo (DOCE_MESES si no está).</summary>
    public (DateTime Desde, DateTime Hasta) RangoDe(string reglaId) =>
        Rango(Catalogo.Reglas.TryGetValue(reglaId, out ReglaRiesgoDto? r) ? r.Ventana : "DOCE_MESES");

    public ReglaRiesgoDto? Regla(string reglaId) => Catalogo.Reglas.GetValueOrDefault(reglaId);

    /// <summary>Primer día del mes evaluado.</summary>
    public DateTime InicioMes => new(Anio, Mes, 1);

    /// <summary>Primer día del mes siguiente (fin exclusivo de todas las ventanas).</summary>
    public DateTime FinMes => InicioMes.AddMonths(1);

    /// <summary>
    /// Fin exclusivo con que se juzgan plazos y antigüedad: el fin del mes evaluado, o mañana si el mes no ha terminado.
    /// </summary>
    public DateTime FechaCorte => DateTime.Today < FinMes ? DateTime.Today.AddDays(1) : FinMes;

    /// <summary>[Desde, Hasta) de la ventana: MES, DOCE_MESES (12 meses que terminan en el evaluado), CINCO_ANIOS (60 meses: plazo de revisión del SAT, Art. 67 CFF), EJERCICIO o ACTUAL.</summary>
    public (DateTime Desde, DateTime Hasta) Rango(string ventana) => ventana switch
    {
        "DOCE_MESES" => (InicioMes.AddMonths(-11), FinMes),
        "CINCO_ANIOS" => (InicioMes.AddMonths(-59), FinMes),
        "EJERCICIO" => (new DateTime(Anio, 1, 1), FinMes),
        _ => (InicioMes, FinMes)
    };

    /// <summary>Comando sobre la conexión de la evaluación, con @empresa_id y 2 minutos de tiempo límite (5 años de CFDI).</summary>
    public NpgsqlCommand Comando(string sql)
    {
        var cmd = new NpgsqlCommand(sql, Conexion) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@empresa_id", EmpresaId);
        return cmd;
    }

    /// <summary>Valores calculados una vez y usados por varias reglas (p. ej. el gasto con CFDI G).</summary>
    public Dictionary<string, object> Cache { get; } = new();

    /// <summary>
    /// Condición SQL que quita los UUID que el contador marcó como justificados para la regla.
    /// Usa el parámetro @empresa_id; reglaId es una clave fija del código, no un dato del usuario.
    /// </summary>
    public static string SinExcepciones(string reglaId, string columnaUuid) =>
        $"NOT EXISTS (SELECT 1 FROM riesgo_excepciones x WHERE x.empresa_id = @empresa_id AND x.regla_id = '{reglaId}' AND x.uuid = {columnaUuid})";
}
