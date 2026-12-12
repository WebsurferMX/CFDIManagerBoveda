using System.Diagnostics;
using CFDIParser.Models;
using CFDIParser.Services;

namespace CFDIManager.Web.Services.Riesgo;

/// <summary>
/// Motor de riesgo fiscal (Plan_Riesgo_Fiscal_Fase1.md, sección 2):
/// R_total = min(100, Σ S_i · W'_i + P_crítico), con W'_i renormalizado sobre los módulos activos.
/// Cada evaluación se guarda completa; volver a evaluar crea otra.
/// </summary>
public sealed class MotorRiesgoService
{
    public const decimal LimiteVerde = 30m;
    public const decimal LimiteAmarillo = 65m;

    private readonly PostgreSqlRepository _repository;
    private readonly IEnumerable<IReglaRiesgo> _reglas;
    private readonly ILogger<MotorRiesgoService> _logger;

    public MotorRiesgoService(PostgreSqlRepository repository, IEnumerable<IReglaRiesgo> reglas, ILogger<MotorRiesgoService> logger)
    {
        _repository = repository;
        _reglas = reglas;
        _logger = logger;
    }

    /// <summary>Evalúa la empresa en el mes: prepara los datos de los XML, corre las reglas, calcula y guarda.</summary>
    public async Task<EvaluacionRiesgoDto> EvaluarAsync(long empresaId, int anio, int mes, string origen = "MANUAL",
        string? usuario = null, CancellationToken ct = default)
    {
        var reloj = Stopwatch.StartNew();
        CatalogoRiesgoDto catalogo = _repository.ObtenerCatalogoRiesgo();
        PerfilFiscalRiesgoDto perfil = _repository.ObtenerPerfilFiscalRiesgo(empresaId);

        // Los lectores de XML (REP con fecha de pago, recibos de nómina) solo leen lo pendiente.
        var inicio = new DateTime(anio, mes, 1);
        await Task.Run(() => _repository.PrepararDatosRiesgo(empresaId, inicio.AddMonths(-11), inicio.AddMonths(1), ct), ct);

        var hallazgos = new List<HallazgoRiesgoDto>();
        await using (var conexion = _repository.AbrirConexionRiesgo())
        {
            var contexto = new ContextoRiesgo(empresaId, perfil, anio, mes, conexion, catalogo);

            foreach (IReglaRiesgo regla in _reglas.OrderBy(r => r.Id))
            {
                ct.ThrowIfCancellationRequested();
                if (!catalogo.Reglas.TryGetValue(regla.Id, out ReglaRiesgoDto? def) || !catalogo.ModulosActivos.ContainsKey(def.ModuloId))
                {
                    continue;
                }

                ResultadoRegla? resultado;
                try
                {
                    resultado = await regla.EvaluarAsync(contexto, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Una regla rota no detiene la evaluación: queda como hallazgo sin puntos para que se vea.
                    _logger.LogWarning(ex, "Regla de riesgo {Regla} falló en la empresa {Empresa} {Anio}-{Mes}", regla.Id, empresaId, anio, mes);
                    resultado = new ResultadoRegla { Valor = 0, Mensaje = $"No se pudo evaluar: {ex.Message}" };
                    hallazgos.Add(Hallazgo(def, resultado, 0, 0, critico: false));
                    continue;
                }

                if (resultado is { Aviso: true, Valor: <= 0 })
                {
                    hallazgos.Add(Hallazgo(def, resultado, 0, 0, critico: false));
                    continue;
                }

                if (resultado is null || (resultado.Valor <= 0 && resultado.Cfdi.Count == 0))
                {
                    continue;
                }

                decimal puntos = Puntos(resultado.Valor, def.UmbralMin, def.UmbralMax, def.PuntosMax);
                bool disparada = resultado.Valor > def.UmbralMin;
                decimal penalizacion = disparada ? resultado.Penalizacion ?? def.PenalizacionCritica : 0m;
                hallazgos.Add(Hallazgo(def, resultado, puntos, penalizacion, critico: penalizacion > 0));
            }
        }

        EvaluacionRiesgoDto evaluacion = Calcular(catalogo, perfil.Esquema, hallazgos);
        evaluacion.EmpresaId = empresaId;
        evaluacion.Anio = anio;
        evaluacion.Mes = mes;
        evaluacion.Regimen = perfil.Regimen;
        evaluacion.Origen = origen;
        evaluacion.Usuario = usuario;
        evaluacion.DuracionMs = (int)reloj.ElapsedMilliseconds;

        _repository.GuardarEvaluacionRiesgo(evaluacion);
        return evaluacion;
    }

    private static HallazgoRiesgoDto Hallazgo(ReglaRiesgoDto def, ResultadoRegla r, decimal puntos, decimal penalizacion, bool critico) => new()
    {
        ReglaId = def.ReglaId,
        ModuloId = def.ModuloId,
        NombreRegla = def.Nombre,
        Valor = r.Valor,
        Puntos = puntos,
        Penalizacion = penalizacion,
        Critico = critico,
        Monto = r.Monto is decimal m ? Math.Round(m, 2) : null,
        NumCfdi = r.Cfdi.Count,
        Mensaje = r.Mensaje,
        Clave = r.Clave is { Length: > 40 } c ? c[..40] : r.Clave,
        Cfdi = r.Cfdi
    };

    /// <summary>S_i por módulo activo, W'_i, P_crítico, R_total y semáforo a partir de los hallazgos.</summary>
    public static EvaluacionRiesgoDto Calcular(CatalogoRiesgoDto catalogo, string esquema, List<HallazgoRiesgoDto> hallazgos)
    {
        var pesos = catalogo.ModulosActivos.Keys
            .ToDictionary(m => m, m => catalogo.Pesos.GetValueOrDefault((esquema, m)));
        decimal sumaPesos = pesos.Values.Sum();

        var evaluacion = new EvaluacionRiesgoDto { Esquema = esquema, Hallazgos = hallazgos };
        decimal ponderado = 0m;

        foreach ((short modulo, string nombre) in catalogo.ModulosActivos.OrderBy(m => m.Key))
        {
            decimal s = Math.Min(100m, hallazgos.Where(h => h.ModuloId == modulo).Sum(h => h.Puntos));
            decimal w = sumaPesos > 0 ? pesos[modulo] / sumaPesos : 0m;
            ponderado += s * w;
            evaluacion.Modulos.Add(new EvaluacionModuloDto { ModuloId = modulo, Nombre = nombre, Puntaje = Math.Round(s, 2), Peso = Math.Round(w, 4) });
        }

        evaluacion.Penalizacion = hallazgos.Sum(h => h.Penalizacion);
        evaluacion.Puntaje = Math.Round(Math.Min(100m, ponderado + evaluacion.Penalizacion), 2);
        evaluacion.Semaforo = Semaforo(evaluacion.Puntaje);
        return evaluacion;
    }

    /// <summary>
    /// Puntos de una regla: 0 hasta umbral_min, puntos_max desde umbral_max, lineal en medio.
    /// Si los umbrales son iguales es escalón: cualquier x mayor que umbral_min da puntos_max.
    /// </summary>
    public static decimal Puntos(decimal x, decimal umbralMin, decimal umbralMax, decimal puntosMax)
    {
        if (x <= umbralMin) return 0m;
        if (umbralMax <= umbralMin || x >= umbralMax) return puntosMax;
        return Math.Round(puntosMax * (x - umbralMin) / (umbralMax - umbralMin), 2);
    }

    public static string Semaforo(decimal puntaje) =>
        puntaje <= LimiteVerde ? "VERDE" : puntaje <= LimiteAmarillo ? "AMARILLO" : "ROJO";
}
