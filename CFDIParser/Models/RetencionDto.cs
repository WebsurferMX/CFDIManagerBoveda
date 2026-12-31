namespace CFDIParser.Models;

/// <summary>CFDI de Retenciones e Información de Pagos (versiones 1.0 y 2.0).</summary>
public sealed class RetencionDto
{
    public long RetencionId { get; set; }
    public string Uuid { get; set; } = "";

    /// <summary>EMITIDO o RECIBIDO, respecto a la empresa.</summary>
    public string Clasificacion { get; set; } = "";

    public string Version { get; set; } = "";
    public string Folio { get; set; } = "";
    public DateTime FechaExpedicion { get; set; }
    public DateTime? FechaTimbrado { get; set; }

    /// <summary>Clave del catálogo c_CveRetenc (16 = Intereses).</summary>
    public string Clave { get; set; } = "";
    public string Descripcion { get; set; } = "";

    public string RfcEmisor { get; set; } = "";
    public string NombreEmisor { get; set; } = "";

    /// <summary>Vacío si el receptor es extranjero.</summary>
    public string RfcReceptor { get; set; } = "";
    public string NombreReceptor { get; set; } = "";
    public string CurpReceptor { get; set; } = "";
    public bool ReceptorExtranjero { get; set; }

    public int MesInicial { get; set; }
    public int MesFinal { get; set; }
    public int Ejercicio { get; set; }

    public decimal Operacion { get; set; }
    public decimal Gravado { get; set; }
    public decimal Exento { get; set; }
    public decimal Retenido { get; set; }
    public decimal IsrRetenido { get; set; }
    public decimal IvaRetenido { get; set; }
    public decimal IepsRetenido { get; set; }

    /// <summary>Nombre del complemento (Intereses, Dividendos, ServiciosPlataformasTecnologicas…); vacío si no trae.</summary>
    public string Complemento { get; set; } = "";

    /// <summary>Vigente, Cancelado o vacío si no se han descargado sus metadatos del SAT.</summary>
    public string EstadoSat { get; set; } = "";
    public DateTime? FechaCancelacion { get; set; }

    public string RutaXml { get; set; } = "";

    public string ClaveNombre => ClavesRetencion.GetValueOrDefault(Clave, Descripcion);

    /// <summary>Búsqueda de las pantallas: UUID, folio, RFC o nombre; vacío coincide con todo.</summary>
    public bool Contiene(string? texto) =>
        string.IsNullOrWhiteSpace(texto) ||
        new[] { Uuid, Folio, RfcEmisor, NombreEmisor, RfcReceptor, NombreReceptor }
            .Any(v => v.Contains(texto.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Catálogo c_CveRetenc del SAT, con nombres cortos.</summary>
    public static readonly IReadOnlyDictionary<string, string> ClavesRetencion = new Dictionary<string, string>
    {
        ["01"] = "Servicios profesionales",
        ["02"] = "Regalías por derechos de autor",
        ["03"] = "Autotransporte terrestre de carga",
        ["04"] = "Servicios prestados por comisionistas",
        ["05"] = "Arrendamiento",
        ["06"] = "Enajenación de acciones",
        ["07"] = "Enajenación de bienes objeto de la LIEPS",
        ["08"] = "Enajenación de bienes inmuebles en escritura pública",
        ["09"] = "Enajenación de otros bienes",
        ["10"] = "Adquisición de desperdicios industriales",
        ["11"] = "Adquisición de bienes en escritura pública",
        ["12"] = "Adquisición de otros bienes",
        ["13"] = "Otros retiros de AFORE",
        ["14"] = "Dividendos o utilidades distribuidas",
        ["15"] = "Remanente distribuible",
        ["16"] = "Intereses",
        ["17"] = "Arrendamiento en fideicomiso",
        ["18"] = "Pagos a residentes en el extranjero",
        ["19"] = "Enajenación de acciones en bolsa de valores",
        ["20"] = "Obtención de premios",
        ["21"] = "Fideicomisos sin actividades empresariales",
        ["22"] = "Planes personales de retiro",
        ["23"] = "Intereses reales por créditos hipotecarios",
        ["24"] = "Operaciones financieras derivadas de capital",
        ["25"] = "Otro tipo de retenciones",
        ["26"] = "Plataformas tecnológicas",
        ["27"] = "Sector financiero",
        ["28"] = "Pagos y retenciones a contribuyentes del RIF"
    };
}
