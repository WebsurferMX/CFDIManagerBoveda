using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.Options;

namespace CFDIManager.Web.Services.Respaldo;

/// <summary>
/// Las llaves de Data Protection (con las que se cifran la CIEC, SINUBE, el correo y las contraseñas de la e.firma)
/// dentro del respaldo. En esta PC están protegidas con DPAPI (o con la clave maestra del servidor) y en otra no se
/// podrían leer: se exportan descifradas y se vuelven a cifrar con la contraseña del respaldo (AES-GCM, PBKDF2); al
/// restaurar se descifran con esa contraseña y se protegen con lo de la PC destino.
/// </summary>
public static class LlavesRespaldo
{
    public const string Archivo = "llaves.cifradas";

    private static readonly byte[] Firma = "CFDILLAVES1"u8.ToArray();
    private const int Iteraciones = 600_000;
    private const int TamanoSal = 16, TamanoNonce = 12, TamanoTag = 16;

    private static readonly XName RequiereCifrado = XName.Get("requiresEncryption", "http://schemas.asp.net/2015/03/dataProtection");

    /// <summary>Todas las llaves de esta app, descifradas y cifradas con la contraseña.</summary>
    public static byte[] Exportar(IServiceProvider servicios, string contrasena)
    {
        KeyManagementOptions opciones = servicios.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        IXmlRepository repositorio = opciones.XmlRepository
            ?? throw new InvalidOperationException("No se encontró dónde están las llaves de cifrado.");

        var raiz = new XElement("llaves");

        foreach (XElement original in repositorio.GetAllElements())
        {
            var llave = new XElement(original);

            foreach (XElement secreto in llave.Descendants("encryptedSecret").ToList())
            {
                string tipo = secreto.Attribute("decryptorType")?.Value
                    ?? throw new InvalidOperationException("Llave cifrada sin tipo de descifrado.");
                Type descifrador = Type.GetType(tipo, throwOnError: true)!;
                var instancia = (IXmlDecryptor)ActivatorUtilities.CreateInstance(servicios, descifrador);
                secreto.ReplaceWith(instancia.Decrypt(secreto.Elements().Single()));
            }

            raiz.Add(llave);
        }

        return Cifrar(Encoding.UTF8.GetBytes(raiz.ToString(SaveOptions.DisableFormatting)), contrasena);
    }

    /// <summary>Descifra las llaves del respaldo; lanza si la contraseña no es la correcta.</summary>
    public static List<XElement> Leer(byte[] datos, string contrasena) =>
        XElement.Parse(Encoding.UTF8.GetString(Descifrar(datos, contrasena))).Elements("key").ToList();

    /// <summary>Guarda las llaves en el repositorio de esta app, cifradas como ella cifra las suyas.</summary>
    public static int Importar(IServiceProvider servicios, IEnumerable<XElement> llaves)
    {
        KeyManagementOptions opciones = servicios.GetRequiredService<IOptions<KeyManagementOptions>>().Value;
        IXmlRepository repositorio = opciones.XmlRepository
            ?? throw new InvalidOperationException("No se encontró dónde guardar las llaves de cifrado.");
        IXmlEncryptor? cifrador = opciones.XmlEncryptor;
        int guardadas = 0;

        foreach (XElement original in llaves)
        {
            var llave = new XElement(original);

            if (cifrador is not null)
            {
                foreach (XElement secreto in llave.Descendants().Where(e => (string?)e.Attribute(RequiereCifrado) == "true").ToList())
                {
                    EncryptedXmlInfo info = cifrador.Encrypt(secreto);
                    secreto.ReplaceWith(new XElement("encryptedSecret",
                        new XAttribute("decryptorType", info.DecryptorType.AssemblyQualifiedName!),
                        info.EncryptedElement));
                }
            }

            string id = llave.Attribute("id")?.Value ?? Guid.NewGuid().ToString();
            repositorio.StoreElement(llave, $"key-{id}");
            guardadas++;
        }

        return guardadas;
    }

    /// <summary>AES-GCM con llave derivada de la contraseña (PBKDF2). También lo usa el paquete de migración.</summary>
    internal static byte[] Cifrar(byte[] texto, string contrasena)
    {
        byte[] sal = RandomNumberGenerator.GetBytes(TamanoSal);
        byte[] nonce = RandomNumberGenerator.GetBytes(TamanoNonce);
        byte[] tag = new byte[TamanoTag];
        byte[] cifrado = new byte[texto.Length];

        using (var aes = new AesGcm(Derivar(contrasena, sal), TamanoTag))
            aes.Encrypt(nonce, texto, cifrado, tag);

        return [.. Firma, .. sal, .. nonce, .. tag, .. cifrado];
    }

    internal static byte[] Descifrar(byte[] datos, string contrasena)
    {
        int inicio = Firma.Length;
        if (datos.Length < inicio + TamanoSal + TamanoNonce + TamanoTag || !datos.AsSpan(0, inicio).SequenceEqual(Firma))
            throw new InvalidOperationException("El archivo de llaves del respaldo no es válido.");

        byte[] sal = datos[inicio..(inicio += TamanoSal)];
        byte[] nonce = datos[inicio..(inicio += TamanoNonce)];
        byte[] tag = datos[inicio..(inicio += TamanoTag)];
        byte[] cifrado = datos[inicio..];
        byte[] texto = new byte[cifrado.Length];

        try
        {
            using var aes = new AesGcm(Derivar(contrasena, sal), TamanoTag);
            aes.Decrypt(nonce, cifrado, tag, texto);
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new InvalidOperationException("La contraseña del respaldo no es correcta.");
        }

        return texto;
    }

    private static byte[] Derivar(string contrasena, byte[] sal) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(contrasena), sal, Iteraciones, HashAlgorithmName.SHA256, 32);
}
