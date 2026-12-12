namespace CFDIParser.Models;

/// <summary>Un DoctoRelacionado del complemento de pagos con los datos de su nodo Pago.</summary>
public sealed record DoctoPagoXml(
    string Uuid,
    decimal ImpPagado,
    decimal? ImpSaldoInsoluto,
    DateTime? FechaPago,
    short? NumParcialidad,
    string? FormaPagoP);

/// <summary>Una percepción del recibo de nómina (c_TipoPercepcion).</summary>
public sealed record PercepcionNominaXml(string Tipo, decimal Gravado, decimal Exento);

/// <summary>Lo que el motor de riesgo guarda de un recibo de nómina.</summary>
public sealed record ReciboNominaXml(
    DateTime? FechaPago,
    string? RfcEmpleado,
    string? ClaveEntFed,
    decimal IsrRetenido,
    IReadOnlyList<PercepcionNominaXml> Percepciones);

/// <summary>Resultado de preparar los datos de una empresa para el motor de riesgo.</summary>
public sealed class PreparacionRiesgoDto
{
    /// <summary>Complementos de pago leídos (nuevos o de la versión anterior, sin fecha de pago).</summary>
    public int PagosLeidos { get; set; }

    /// <summary>Recibos de nómina leídos.</summary>
    public int NominasLeidas { get; set; }

    /// <summary>CFDI cuyo XML no se encontró o no se pudo leer; se reintentan la siguiente vez.</summary>
    public int SinXml { get; set; }
}

/// <summary>Supuestos de la lista del Art. 69 CFF, como se guardan en sat_lista69.</summary>
public static class Lista69Supuestos
{
    public const string NoLocalizado = "NO_LOCALIZADO";
    public const string Firme = "FIRME";
    public const string Exigible = "EXIGIBLE";
    public const string Cancelado = "CANCELADO";
    public const string Condonado = "CONDONADO";
    public const string RetornoInversiones = "RETORNO_INV";
    public const string Sentencia = "SENTENCIA";

    /// <summary>Certificado de sello digital sin efectos (Art. 17-H Bis CFF); la fecha guardada es la de cancelación del CSD.</summary>
    public const string CsdSinEfectos = "CSD_SIN_EFECTOS";

    /// <summary>Art. 69-B Bis CFF (transmisión indebida de pérdidas fiscales), definitivo; la fecha es la publicación en el DOF.</summary>
    public const string B69Bis = "69B_BIS";

    /// <summary>Art. 69-B Bis con sentencia favorable: informativo.</summary>
    public const string B69BisFavorable = "69B_BIS_FAVORABLE";

    /// <summary>Art. 49 Bis CFF (CFDI falsos): tabla aparte, capturada del DOF; no está en <see cref="Todos"/> para que la descarga no la borre.</summary>
    public const string Art49Bis = "ART_49_BIS";

    /// <summary>Supuestos de los CSV del SAT (la descarga sustituye exactamente estos).</summary>
    public static readonly string[] Todos =
        [NoLocalizado, CsdSinEfectos, Firme, Exigible, Cancelado, Sentencia, B69Bis, Condonado, RetornoInversiones, B69BisFavorable];

    public static string Nombre(string supuesto) => supuesto switch
    {
        Art49Bis => "Art. 49 Bis (CFDI falsos)",
        CsdSinEfectos => "CSD sin efectos",
        B69Bis => "69-B Bis (pérdidas fiscales)",
        B69BisFavorable => "69-B Bis con sentencia favorable",
        NoLocalizado => "No localizado",
        Firme => "Crédito firme",
        Exigible => "Crédito exigible",
        Cancelado => "Crédito cancelado",
        Condonado => "Crédito condonado",
        RetornoInversiones => "Retorno de inversiones",
        Sentencia => "Sentencia por delito fiscal",
        _ => supuesto
    };

    public static int Orden(string supuesto) =>
        supuesto == Art49Bis ? -1 : Array.IndexOf(Todos, supuesto) is int i and >= 0 ? i : Todos.Length;

    /// <summary>
    /// Condonación y retorno de inversiones: aparecen bancos, IMSS, CFE y grandes empresas por créditos de hace años;
    /// solo informativos.
    /// </summary>
    public static bool EsInformativo(string supuesto) => supuesto is Condonado or RetornoInversiones or B69BisFavorable;
}

/// <summary>Un RFC en un supuesto de la lista del Art. 69 (varios créditos del mismo RFC se juntan).</summary>
public sealed class Lista69RegistroDto
{
    public string Rfc { get; set; } = "";
    public string RazonSocial { get; set; } = "";
    public string Supuesto { get; set; } = "";
    public DateTime? FechaPublicacion { get; set; }
    public decimal? Monto { get; set; }
}

/// <summary>Lo cargado de la lista del Art. 69.</summary>
public sealed class Lista69EstadoDto
{
    public Dictionary<string, int> PorSupuesto { get; set; } = new();
    public int Rfcs { get; set; }
    public DateTime? FechaCarga { get; set; }
    public string Origen { get; set; } = "";
}

/// <summary>Resultado de leer y guardar uno o varios CSV del Art. 69.</summary>
public sealed class ResultadoLista69Dto
{
    public int Renglones { get; set; }
    public int SinRfc { get; set; }
    public int SinSupuesto { get; set; }
    public Dictionary<string, int> PorSupuesto { get; set; } = new();
}

/// <summary>Un proveedor o cliente de la empresa que está en la lista del Art. 69.</summary>
public sealed class Lista69CoincidenciaDto
{
    public string Rfc { get; set; } = "";
    public string Nombre { get; set; } = "";

    /// <summary>RECIBIDO (proveedor) o EMITIDO (cliente).</summary>
    public string Clasificacion { get; set; } = "";
    public List<(string Supuesto, DateTime? Fecha)> Supuestos { get; set; } = new();
    public int Cfdi { get; set; }
    public int Cancelados { get; set; }

    /// <summary>Total en MXN de los vigentes; las notas de crédito restan.</summary>
    public decimal ImporteNeto { get; set; }
}

/// <summary>Contribuyente publicado en el DOF por el Art. 49 Bis CFF (CFDI falsos).</summary>
public sealed class Lista49BisDto
{
    public string Rfc { get; set; } = "";
    public string RazonSocial { get; set; } = "";
    public string Oficio { get; set; } = "";
    public DateTime? FechaOficio { get; set; }
    public DateTime? FechaEfectos { get; set; }
    public string Fuente { get; set; } = "";
}

/// <summary>Una regla del catálogo <c>riesgo_reglas</c>.</summary>
public sealed class ReglaRiesgoDto
{
    public string ReglaId { get; set; } = "";
    public short ModuloId { get; set; }
    public string Nombre { get; set; } = "";

    /// <summary>MES | DOCE_MESES | EJERCICIO | ACTUAL.</summary>
    public string Ventana { get; set; } = "";
    public decimal UmbralMin { get; set; }
    public decimal UmbralMax { get; set; }
    public decimal PuntosMax { get; set; }
    public decimal PenalizacionCritica { get; set; }
    public int Version { get; set; }
}

/// <summary>Catálogo del motor: módulos activos, pesos por esquema y reglas activas.</summary>
public sealed class CatalogoRiesgoDto
{
    public Dictionary<short, string> ModulosActivos { get; set; } = new();

    /// <summary>(esquema, módulo) → peso original W_i.</summary>
    public Dictionary<(string Esquema, short Modulo), decimal> Pesos { get; set; } = new();
    public Dictionary<string, ReglaRiesgoDto> Reglas { get; set; } = new();
}

/// <summary>RFC, régimen y esquema de tributación con que se evalúa una empresa.</summary>
public sealed class PerfilFiscalRiesgoDto
{
    public string Rfc { get; set; } = "";
    public string? Regimen { get; set; }

    /// <summary>F (13 caracteres) o M (12).</summary>
    public char TipoPersona { get; set; }

    /// <summary>FLUJO | RESICO | DEVENGADO.</summary>
    public string Esquema { get; set; } = "";

    /// <summary>De dónde salió el régimen: EMPRESA, EMITIDOS, RECIBIDOS o NINGUNO (esquema por tipo de persona).</summary>
    public string OrigenRegimen { get; set; } = "";
}

/// <summary>Un CFDI que disparó un hallazgo.</summary>
public sealed class HallazgoCfdiDto
{
    public string Uuid { get; set; } = "";
    public long? CfdiId { get; set; }
    public decimal? Monto { get; set; }
    public string? Detalle { get; set; }
}

/// <summary>Una regla que se disparó en una evaluación.</summary>
public sealed class HallazgoRiesgoDto
{
    public long HallazgoId { get; set; }
    public string ReglaId { get; set; } = "";
    public short ModuloId { get; set; }
    public string NombreRegla { get; set; } = "";
    public decimal Valor { get; set; }
    public decimal Puntos { get; set; }
    public bool Critico { get; set; }

    /// <summary>Penalización crítica que aportó al puntaje.</summary>
    public decimal Penalizacion { get; set; }
    public decimal? Monto { get; set; }
    public int NumCfdi { get; set; }
    public string Mensaje { get; set; } = "";
    public string? Clave { get; set; }

    /// <summary>Solo al guardar; al leer se piden aparte con ObtenerCfdiHallazgoRiesgo.</summary>
    public List<HallazgoCfdiDto> Cfdi { get; set; } = new();
}

public sealed class EvaluacionModuloDto
{
    public short ModuloId { get; set; }
    public string Nombre { get; set; } = "";

    /// <summary>S_i (0 a 100).</summary>
    public decimal Puntaje { get; set; }

    /// <summary>W'_i: peso renormalizado sobre los módulos activos.</summary>
    public decimal Peso { get; set; }
}

/// <summary>Resultado de evaluar una empresa en un mes (inmutable: reevaluar crea otra).</summary>
public sealed class EvaluacionRiesgoDto
{
    public long EvaluacionId { get; set; }
    public long EmpresaId { get; set; }
    public int Anio { get; set; }
    public int Mes { get; set; }
    public string Esquema { get; set; } = "";
    public string? Regimen { get; set; }

    /// <summary>R_total (0 a 100).</summary>
    public decimal Puntaje { get; set; }

    /// <summary>P_crítico.</summary>
    public decimal Penalizacion { get; set; }

    /// <summary>VERDE | AMARILLO | ROJO.</summary>
    public string Semaforo { get; set; } = "";

    /// <summary>MANUAL | AUTOMATICO.</summary>
    public string Origen { get; set; } = "";
    public string? Usuario { get; set; }
    public DateTime Fecha { get; set; }
    public int DuracionMs { get; set; }
    public List<EvaluacionModuloDto> Modulos { get; set; } = new();
    public List<HallazgoRiesgoDto> Hallazgos { get; set; } = new();
}

/// <summary>Tasa del ISN de un estado (isn_tasas) con sus tramos, si es TRAMOS.</summary>
public sealed class IsnTasaDto
{
    public string ClaveEstado { get; set; } = "";
    public DateTime VigenteDesde { get; set; }
    public DateTime? VigenteHasta { get; set; }

    /// <summary>FIJA | TRAMOS.</summary>
    public string Tipo { get; set; } = "FIJA";
    public decimal? Tasa { get; set; }
    public decimal AdicionalPct { get; set; }

    /// <summary>MENSUAL | BIMESTRAL.</summary>
    public string Periodicidad { get; set; } = "MENSUAL";
    public int DiaVencimiento { get; set; }
    public string? Notas { get; set; }
    public bool Verificada { get; set; }
    public List<IsnTramoDto> Tramos { get; set; } = new();
}

public sealed record IsnTramoDto(decimal LimiteInferior, decimal? LimiteSuperior, decimal Tasa);

/// <summary>Base del ISN de un mes, agrupada por estado del recibo y tipo de percepción (antes de exclusiones).</summary>
public sealed record IsnBaseDto(string? ClaveEntFed, string? LugarExpedicion, int Anio, int Mes, string TipoPercepcion, decimal Importe, int Recibos);

/// <summary>ISN pagado que captura el usuario por estado y periodo (isn_pagos).</summary>
public sealed class IsnPagoDto
{
    public long EmpresaId { get; set; }
    public string ClaveEstado { get; set; } = "";
    public int Anio { get; set; }

    /// <summary>Mes del periodo; en bimestrales, el mes par que cierra el bimestre.</summary>
    public int Mes { get; set; }
    public decimal Importe { get; set; }
    public DateTime? FechaPago { get; set; }
    public string? Usuario { get; set; }
}

/// <summary>Última evaluación de una empresa en un mes (tablero de Riesgo fiscal).</summary>
public sealed record TableroRiesgoDto(long EmpresaId, int Anio, int Mes, long EvaluacionId, decimal Puntaje, string Semaforo, DateTime Fecha);

/// <summary>UUID que el contador marcó como justificado para una regla (ya no cuenta en las siguientes evaluaciones).</summary>
public sealed record ExcepcionRiesgoDto(long EmpresaId, string ReglaId, string Uuid, string Motivo, string Usuario, DateTime Fecha);
