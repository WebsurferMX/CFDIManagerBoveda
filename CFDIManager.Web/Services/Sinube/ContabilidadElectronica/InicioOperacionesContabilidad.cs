using System.Globalization;
using System.Text.Json;
using CFDIManager.Web.Services.Cif;

namespace CFDIManager.Web.Services.Sinube.ContabilidadElectronica;

/// <summary>De dónde salió la fecha de inicio de operaciones.</summary>
public enum OrigenInicio { Constancia, Rfc, Ninguno }

/// <summary>
/// Inicio de operaciones para la Contabilidad Electrónica (informativo): antes de ese mes no se espera ningún envío. Se
/// usa la "Fecha inicio de operaciones" de la Constancia de Situación Fiscal cargada en Empresas o, sin ella, la fecha
/// del RFC.
/// </summary>
public sealed class InicioOperacionesContabilidad(ConstanciaFiscalService constancias)
{
    private static readonly CultureInfo Mx = new("es-MX");

    public (DateTime? Fecha, OrigenInicio Origen) Obtener(long empresaId, string rfc)
    {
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

    // Regímenes de persona física que llevan contabilidad (CFF art. 28): actividades empresariales y profesionales,
    // arrendamiento y plataformas tecnológicas. Los demás (RESICO 626, sueldos 605, dividendos 611, intereses 614,
    // demás ingresos 608, premios 615, sin obligaciones 616, RIF 621…) no envían contabilidad electrónica.
    private static readonly Dictionary<string, string> RegimenesConContabilidad = new()
    {
        ["612"] = "Actividades Empresariales y Profesionales",
        ["606"] = "Arrendamiento",
        ["625"] = "Plataformas Tecnológicas"
    };

    /// <summary>
    /// Si la empresa debe enviar contabilidad electrónica según los regímenes vigentes de su CSF. Las personas morales
    /// siempre; las físicas solo con un régimen que lleve contabilidad. Sin CSF se supone que sí.
    /// </summary>
    public ObligacionContabilidad Obligacion(long empresaId, string rfc)
    {
        if (CalendarioContabilidad.EsPersonaMoral(rfc))
            return new ObligacionContabilidad(true, "Persona moral");

        ConstanciaFiscalDto? csf = constancias.Obtener(empresaId);

        if (csf is null || csf.Regimenes.Count == 0)
            return new ObligacionContabilidad(true, "Sin Constancia de Situación Fiscal: se supone obligada");

        List<RegimenCif> vigentes = csf.Regimenes.Where(r => string.IsNullOrWhiteSpace(r.FechaFin)).ToList();
        List<RegimenCif> conContabilidad = vigentes.Where(r => RegimenesConContabilidad.ContainsKey(r.Clave)).ToList();

        return conContabilidad.Count > 0
            ? new ObligacionContabilidad(true, "Obligada por " + string.Join(", ", conContabilidad.Select(r => $"{r.Clave} {RegimenesConContabilidad[r.Clave]}"))
                + ". Exenta si usa Mis cuentas (ingresos hasta 4 millones)")
            : new ObligacionContabilidad(false, "No obligada: sus regímenes (" + string.Join(", ", vigentes.Select(r => r.Clave)) + ") no llevan contabilidad electrónica");
    }

    /// <summary>Folios buscados que el SAT encontró: se vuelven a consultar con cada Consultar SAT (cierres, mes 13).</summary>
    public List<string> Folios(string rfc)
    {
        string archivo = ArchivoFolios(rfc);

        try
        {
            return File.Exists(archivo) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(archivo)) ?? [] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public void GuardarFolio(string rfc, string folio)
    {
        List<string> folios = Folios(rfc);

        if (folios.Contains(folio))
            return;

        folios.Add(folio);
        string archivo = ArchivoFolios(rfc);
        Directory.CreateDirectory(Path.GetDirectoryName(archivo)!);
        File.WriteAllText(archivo, JsonSerializer.Serialize(folios));
    }

    private static string ArchivoFolios(string rfc) =>
        Path.Combine(CarpetaStorage.Ruta("ContabilidadElectronica", rfc.Trim().ToUpperInvariant()), "folios.json");
}

/// <summary>Si debe enviar contabilidad electrónica y por qué (regímenes de la CSF).</summary>
public sealed record ObligacionContabilidad(bool Obligada, string Motivo);
