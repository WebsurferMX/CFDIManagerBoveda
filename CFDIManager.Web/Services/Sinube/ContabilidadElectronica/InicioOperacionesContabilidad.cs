using System.Globalization;
using System.Text.Json;
using CFDIManager.Web.Services.Cif;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>De dónde salió la fecha de inicio de operaciones.</summary>
public enum OrigenInicio { Manual, Constancia, Rfc, Ninguno }

/// <summary>
/// Inicio de operaciones para la Contabilidad Electrónica: desde ese mes se esperan los envíos. Se usa, en orden, la
/// fecha capturada a mano (Storage\ContabilidadElectronica\{RFC}\inicio.json), la "Fecha inicio de operaciones" de la
/// Constancia de Situación Fiscal cargada en Empresas y la fecha del RFC.
/// </summary>
public sealed class InicioOperacionesContabilidad(ConstanciaFiscalService constancias)
{
    private static readonly CultureInfo Mx = new("es-MX");

    public (DateTime? Fecha, OrigenInicio Origen) Obtener(long empresaId, string rfc)
    {
        if (LeerManual(rfc) is DateTime manual)
            return (manual, OrigenInicio.Manual);

        if (DeConstancia(empresaId) is DateTime csf)
            return (csf, OrigenInicio.Constancia);

        return CalendarioContabilidad.FechaDelRfc(rfc) is DateTime fechaRfc
            ? (fechaRfc, OrigenInicio.Rfc)
            : (null, OrigenInicio.Ninguno);
    }

    /// <summary>Fecha de la CSF ("27 DE NOVIEMBRE DE 2025"), o null si no hay constancia o no se puede leer.</summary>
    public DateTime? DeConstancia(long empresaId)
    {
        string texto = constancias.Obtener(empresaId)?.InicioOperaciones ?? "";

        if (DateTime.TryParseExact(texto.Trim(), "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime directa))
            return directa;

        string[] partes = texto.ToLower(Mx).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(p => p != "de").ToArray();

        if (partes.Length != 3 || !int.TryParse(partes[0], out int dia) || !int.TryParse(partes[2], out int anio))
            return null;

        int mes = Array.FindIndex(Mx.DateTimeFormat.MonthNames, m => m.Equals(partes[1], StringComparison.OrdinalIgnoreCase)) + 1;
        return mes is >= 1 and <= 12 && dia >= 1 && dia <= DateTime.DaysInMonth(anio, mes) ? new DateTime(anio, mes, dia) : null;
    }

    /// <summary>Guarda la fecha capturada a mano; null la quita y se vuelve a usar la de la CSF o la del RFC.</summary>
    public void GuardarManual(string rfc, DateTime? fecha)
    {
        string archivo = Archivo(rfc);

        if (fecha is null)
        {
            if (File.Exists(archivo))
                File.Delete(archivo);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        File.WriteAllText(archivo, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["inicioOperaciones"] = fecha.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
        }));
    }

    private static DateTime? LeerManual(string rfc)
    {
        string archivo = Archivo(rfc);

        if (!File.Exists(archivo))
            return null;

        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(archivo));
            return doc.RootElement.TryGetProperty("inicioOperaciones", out JsonElement v)
                   && DateTime.TryParseExact(v.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime f)
                ? f
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Archivo(string rfc) =>
        Path.Combine(CarpetaStorage.Ruta("ContabilidadElectronica", rfc.Trim().ToUpperInvariant()), "inicio.json");
}
