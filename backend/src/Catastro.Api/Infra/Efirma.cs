using System.Security.Cryptography;
using Catastro.Core.Cuentas;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace Catastro.Api.Infra;

/// <summary>
/// e.firma simulada (RF-46): valida prueba de posesion de un certificado de prueba.
/// Nunca recibe ni guarda la llave privada; solo el certificado publico (.cer) y la firma del reto.
/// </summary>
public static class Efirma
{
    public static CertificadoEfirma LeerCertificado(byte[] der)
    {
        ArgumentNullException.ThrowIfNull(der);
        X509Certificate? cert;
        try
        {
            cert = new X509CertificateParser().ReadCertificate(der);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new Catastro.Core.Validacion("certificado_der", "El certificado (.cer) no es valido.");
        }
        if (cert is null)
        {
            throw new Catastro.Core.Validacion("certificado_der", "El certificado (.cer) no es valido.");
        }

        var sujeto = cert.SubjectDN?.ToString();
        var rfc = LeerAtributo(cert.SubjectDN, X509Name.SerialNumber) ?? LeerAtributo(cert.SubjectDN, new DerObjectIdentifier("2.5.4.45"));
        var curp = LeerAtributo(cert.SubjectDN, new DerObjectIdentifier("2.5.4.5"));
        // El numero de serie de sujeto a veces trae CURP/RFC juntos; no lo forzamos.
        var serial = cert.SerialNumber?.ToString(16)?.ToUpperInvariant();
        var huella = SHA256.HashData(cert.GetEncoded());

        // Normaliza RFC/CURP si vienen en el sujeto.
        rfc = NormalizarId(rfc);
        curp = NormalizarId(curp);
        if (rfc is not null && rfc.Length == 18 && curp is null)
        {
            curp = rfc;
            rfc = null;
        }

        return new CertificadoEfirma(
            cert.GetEncoded(),
            huella,
            serial,
            rfc,
            curp,
            sujeto,
            new DateTimeOffset(DateTime.SpecifyKind(cert.NotBefore, DateTimeKind.Utc)),
            new DateTimeOffset(DateTime.SpecifyKind(cert.NotAfter, DateTimeKind.Utc)));
    }

    public static bool VerificarFirma(byte[] certificadoDer, byte[] reto, byte[] firma)
    {
        ArgumentNullException.ThrowIfNull(certificadoDer);
        ArgumentNullException.ThrowIfNull(reto);
        ArgumentNullException.ThrowIfNull(firma);
        X509Certificate cert;
        try
        {
            cert = new X509CertificateParser().ReadCertificate(certificadoDer);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
        if (cert is null)
        {
            return false;
        }

        var pub = cert.GetPublicKey();
        var nombre = pub switch
        {
            Org.BouncyCastle.Crypto.Parameters.RsaKeyParameters => "SHA-256withRSA",
            Org.BouncyCastle.Crypto.Parameters.ECPublicKeyParameters ec => ec.Parameters.Curve.FieldSize switch
            {
                >= 512 => "SHA-512withECDSA",
                >= 384 => "SHA-384withECDSA",
                _ => "SHA-256withECDSA",
            },
            Org.BouncyCastle.Crypto.Parameters.DsaPublicKeyParameters => "SHA-256withDSA",
            _ => null,
        };
        if (nombre is null)
        {
            return false;
        }

        try
        {
            var verificador = SignerUtilities.GetSigner(nombre);
            verificador.Init(false, pub);
            verificador.BlockUpdate(reto, 0, reto.Length);
            return verificador.VerifySignature(firma);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static string? LeerAtributo(X509Name? nombre, DerObjectIdentifier oid)
    {
        if (nombre is null)
        {
            return null;
        }
        var valores = nombre.GetValueList(oid);
        if (valores is null || valores.Count == 0)
        {
            return null;
        }
        var v = valores[^1]?.ToString();
        return string.IsNullOrWhiteSpace(v) ? null : v.Trim();
    }

    private static string? NormalizarId(string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            return null;
        }
        var v = valor.Trim().ToUpperInvariant();
        return v.Length == 0 ? null : v;
    }
}
