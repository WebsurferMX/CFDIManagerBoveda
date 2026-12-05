namespace CFDIParser.Models;

/// <summary>Impuestos por flujo de un mes (o de un periodo, con Mes = 0).</summary>
public class IvaMesDto
{
    public int Mes { get; set; }

    public ImpuestoDashboardDto IvaTrasladadoEmitidos { get; set; } = new();

    public ImpuestoDashboardDto IvaRetenidoEmitidos { get; set; } = new();

    public ImpuestoDashboardDto IsrRetenidoEmitidos { get; set; } = new();

    public ImpuestoDashboardDto IvaTrasladadoRecibidos { get; set; } = new();

    public ImpuestoDashboardDto IvaRetenidoRecibidos { get; set; } = new();

    public ImpuestoDashboardDto IsrRetenidoRecibidos { get; set; } = new();
}

/// <summary>Facturas PPD con saldo pendiente a una fecha y el IVA que causarán cuando se paguen.</summary>
public class IvaPendienteDto
{
    public int Facturas { get; set; }

    /// <summary>Saldo pendiente de las facturas (total − complementos de pago − notas de crédito relacionadas).</summary>
    public decimal Saldo { get; set; }

    /// <summary>IVA trasladado proporcional al saldo pendiente.</summary>
    public decimal Iva { get; set; }

    /// <summary>IVA retenido proporcional al saldo pendiente.</summary>
    public decimal IvaRetenido { get; set; }

    public DateTime? MasAntigua { get; set; }
}

public class ProyeccionIvaDto
{
    public int Anio { get; set; }

    /// <summary>Saldo a favor de IVA de años anteriores con el que arranca enero (lo captura el usuario).</summary>
    public decimal SaldoInicial { get; set; }

    /// <summary>De enero al mes de la fecha final; el último mes llega hasta la fecha final.</summary>
    public List<IvaMesDto> Meses { get; set; } = [];

    /// <summary>PPD emitidas pendientes de cobro.</summary>
    public IvaPendienteDto PorCobrar { get; set; } = new();

    /// <summary>PPD recibidas pendientes de pago.</summary>
    public IvaPendienteDto PorPagar { get; set; } = new();
}
