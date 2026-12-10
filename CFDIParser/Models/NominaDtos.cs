namespace CFDIParser.Models;

/// <summary>Recibo de nómina emitido registrado en la bóveda (el detalle se lee de su XML).</summary>
public sealed class NominaCfdiDto
{
    public long CfdiId { get; set; }

    public string Uuid { get; set; } = "";

    public DateTime FechaEmision { get; set; }

    public string EstadoSat { get; set; } = "";

    public string RutaXml { get; set; } = "";
}

/// <summary>Un patrón (empresa de la bóveda) que le timbró nómina a un trabajador en el ejercicio.</summary>
public sealed record PatronNominaDto(string RfcTrabajador, string RfcPatron, string NombrePatron, long EmpresaId);

/// <summary>
/// Trabajador del catálogo importado del sistema de nómina (reporte "Datos Generales del Empleado" de NominaX): trae el
/// Salario Diario, que el CFDI de nómina no incluye. Se identifica por el RFC del patrón y el RFC del trabajador.
/// </summary>
public sealed class EmpleadoNominaDto
{
    public string RfcPatron { get; set; } = "";
    public string Rfc { get; set; } = "";
    public string Curp { get; set; } = "";
    public string NumEmpleado { get; set; } = "";
    public string Nombre { get; set; } = "";
    public string Nss { get; set; } = "";
    public string RegistroPatronal { get; set; } = "";
    public string Departamento { get; set; } = "";
    public string Puesto { get; set; } = "";
    public DateTime? FechaIngreso { get; set; }
    public bool Activo { get; set; } = true;
    public decimal? SalarioDiario { get; set; }
    public decimal? SalarioMensual { get; set; }
    public decimal? SalarioIntegrado { get; set; }
    public DateTime Actualizado { get; set; }

    /// <summary>Todas las columnas del reporte, por nombre de columna en mayúsculas y sin acentos (vacío si se importó antes).</summary>
    public Dictionary<string, string> Datos { get; set; } = [];
}

/// <summary>Cuenta de NominaX con la que se descarga el catálogo de trabajadores. La contraseña va cifrada ("dp:").</summary>
public sealed class NominaXCuentaDto
{
    public string Usuario { get; set; } = "";
    public string Password { get; set; } = "";
}
