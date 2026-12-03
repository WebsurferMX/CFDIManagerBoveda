namespace CFDIParser.Models;

/// <summary>
/// CFDI recibido que entra al cálculo de la DIOT desde la bóveda: factura PUE o nota de crédito del mes (con su base
/// e IVA al 16 %), o complemento de pago (el IVA sale de su XML, por fecha de pago).
/// </summary>
public sealed class DiotComprobanteDto
{
    public long CfdiId { get; set; }

    public string Uuid { get; set; } = "";

    /// <summary>I, E o P.</summary>
    public string Tipo { get; set; } = "";

    public string Serie { get; set; } = "";

    public string Folio { get; set; } = "";

    public DateTime FechaEmision { get; set; }

    public string RfcEmisor { get; set; } = "";

    public string NombreEmisor { get; set; } = "";

    public string MetodoPago { get; set; } = "";

    public string Moneda { get; set; } = "";

    public decimal? TipoCambio { get; set; }

    /// <summary>Base y IVA trasladado al 16 % (impuestos globales del comprobante, en su moneda).</summary>
    public decimal Base16 { get; set; }

    public decimal Iva16 { get; set; }

    public string RutaXml { get; set; } = "";
}

/// <summary>
/// Proveedor del catálogo de SINUBE (DbProveedor) con su tipo de tercero y de operación para la DIOT. Los códigos son
/// los del SAT ya normalizados (vacío si SINUBE no trae uno válido); los valores originales quedan para revisarlos.
/// </summary>
public sealed class DiotProveedorCatalogoDto
{
    public string Rfc { get; set; } = "";

    public string RazonSocial { get; set; } = "";

    public string TipoTercero { get; set; } = "";

    public string TipoOperacion { get; set; } = "";

    public string TipoTerceroSinube { get; set; } = "";

    public string TipoOperacionSinube { get; set; } = "";

    /// <summary>Proveedor extranjero: número de identificación fiscal, nombre y país de residencia (campos 4 a 6 del TXT).</summary>
    public string IdFiscal { get; set; } = "";

    public string NombreExtranjero { get; set; } = "";

    public string PaisResidencia { get; set; } = "";

    public DateTime Actualizado { get; set; }
}

/// <summary>CFDI recibido buscado por UUID (para explicar los comprobantes de las pólizas de SINUBE en la conciliación DIOT).</summary>
public sealed class DiotCfdiUuidDto
{
    public string Uuid { get; set; } = "";

    /// <summary>I, E o P.</summary>
    public string Tipo { get; set; } = "";

    public string MetodoPago { get; set; } = "";

    public DateTime FechaEmision { get; set; }

    public decimal Total { get; set; }

    public bool Cancelado { get; set; }
}

/// <summary>Metadato del SAT de un CFDI recibido (sat_metadatos), para los UUID sin XML en la bóveda.</summary>
public sealed class DiotMetadatoUuidDto
{
    public string Uuid { get; set; } = "";

    public string NombreEmisor { get; set; } = "";

    public DateTime FechaEmision { get; set; }

    public decimal Monto { get; set; }

    public bool Cancelado { get; set; }

    public DateTime? FechaCancelacion { get; set; }
}
