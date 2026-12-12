using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using QRCoder;

namespace Catastro.Api.Infra;

/// <summary>
/// Segundo factor TOTP (RFC 6238: SHA-1, 6 dígitos, 30 s, ±1 paso), compatible con cualquier app
/// autenticadora y con la API de Rust. El secreto se guarda cifrado con AES-256-GCM en
/// <c>totp_secreto_cifrado</c> = nonce (12) ‖ cifrado ‖ tag (16), como el crate <c>aes-gcm</c>;
/// la llave vive en <c>TOTP_LLAVE</c> (64 caracteres hexadecimales).
/// </summary>
public sealed class Totp
{
    private readonly byte[] _llave;
    private readonly byte[] _llaveCodigos;

    public static string GenerarQr(string uri)
    {
        using var datos = QRCodeGenerator.GenerateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        using var qr = new PngByteQRCode(datos);
        return Convert.ToBase64String(qr.GetGraphic(6));
    }

    private Totp(byte[] llave)
    {
        _llave = llave;
        // Otra llave para otro uso: la de los códigos de recuperación se deriva y no se reutiliza la de AES-GCM.
        _llaveCodigos = HKDF.DeriveKey(HashAlgorithmName.SHA256, llave, 32, info: "catastro:codigo-recuperacion"u8.ToArray());
    }

    /// <summary>
    /// RF-CTA-15 (#889): huella de un código de recuperación ya normalizado (HMAC-SHA-256, 32 bytes). Sin la llave del
    /// servidor, la huella guardada en la base no sirve para adivinar el código.
    /// </summary>
    public byte[] HuellaCodigo(string normalizado)
    {
        ArgumentNullException.ThrowIfNull(normalizado);
        return HMACSHA256.HashData(_llaveCodigos, Encoding.UTF8.GetBytes(normalizado));
    }

    public static Totp DesdeHex(string llave)
    {
        try
        {
            var bytes = Convert.FromHexString(llave ?? "");
            return bytes.Length == 32
                ? new Totp(bytes)
                : throw new InvalidOperationException("TOTP_LLAVE debe tener 64 caracteres hexadecimales (openssl rand -hex 32)");
        }
        catch (FormatException e)
        {
            throw new InvalidOperationException("TOTP_LLAVE debe tener 64 caracteres hexadecimales (openssl rand -hex 32)", e);
        }
    }

    /// <summary>Secreto nuevo (20 bytes) en base32 y su URI <c>otpauth://</c> para el QR.</summary>
    public static (string Secreto, string Uri) NuevoSecreto(string cuenta)
    {
        var b32 = Base32.Codificar(RandomNumberGenerator.GetBytes(20));
        var uri = $"otpauth://totp/Catastro%20Coatzacoalcos:{Uri.EscapeDataString(cuenta)}?secret={b32}&issuer=Catastro%20Coatzacoalcos&algorithm=SHA1&digits=6&period=30";
        return (b32, uri);
    }

    /// <summary>¿El código corresponde al secreto en <paramref name="unix"/> (segundos)? Acepta ±30 s de desfase.</summary>
    /// <exception cref="FormatException">El secreto no es base32 válido.</exception>
    public static bool Verificar(string secretoB32, string codigo, long unix) => Paso(secretoB32, codigo, unix) is not null;

    /// <summary>
    /// Paso de 30 s (unix / 30) al que corresponde el código, o null si no corresponde a ninguno de la
    /// ventana de ±1. Con él se impide usar dos veces el mismo código (RF-CTA-08).
    /// </summary>
    /// <exception cref="FormatException">El secreto no es base32 válido.</exception>
    public static long? Paso(string secretoB32, string codigo, long unix)
    {
        ArgumentNullException.ThrowIfNull(codigo);
        var secreto = Base32.Decodificar(secretoB32);
        if (codigo.Length != 6)
        {
            return null;
        }
        var actual = unix / 30;
        long? encontrado = null;
        for (var d = -1; d <= 1; d++)
        {
            // Sin cortocircuito: mismo tiempo acierte o no.
            if (CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(Codigo(secreto, actual + d)), Encoding.ASCII.GetBytes(codigo)))
            {
                encontrado = actual + d;
            }
        }
        return encontrado;
    }

    /// <summary>Código de 6 dígitos para un paso de 30 s (HOTP, RFC 4226).</summary>
    public static string Codigo(byte[] secreto, long paso)
    {
        Span<byte> contador = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(contador, paso);
#pragma warning disable CA5350 // RFC 6238 usa HMAC-SHA1; es lo que hablan las apps autenticadoras.
        var h = HMACSHA1.HashData(secreto, contador);
#pragma warning restore CA5350
        var o = h[^1] & 0x0f;
        var n = (BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(o, 4)) & 0x7fffffff) % 1_000_000;
        return n.ToString("000000", CultureInfo.InvariantCulture);
    }

    public byte[] Cifrar(string secretoB32)
    {
        ArgumentNullException.ThrowIfNull(secretoB32);
        var claro = Encoding.UTF8.GetBytes(secretoB32);
        var salida = new byte[12 + claro.Length + 16];
        var nonce = salida.AsSpan(0, 12);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_llave, 16);
        aes.Encrypt(nonce, claro, salida.AsSpan(12, claro.Length), salida.AsSpan(12 + claro.Length));
        return salida;
    }

    /// <exception cref="CryptographicException">El dato no se cifró con esta llave o fue alterado.</exception>
    public string Descifrar(byte[] guardado)
    {
        ArgumentNullException.ThrowIfNull(guardado);
        if (guardado.Length < 12 + 16)
        {
            throw new CryptographicException("no se pudo cifrar o descifrar el secreto");
        }
        var largo = guardado.Length - 12 - 16;
        var claro = new byte[largo];
        using var aes = new AesGcm(_llave, 16);
        aes.Decrypt(guardado.AsSpan(0, 12), guardado.AsSpan(12, largo), guardado.AsSpan(12 + largo), claro);
        return Encoding.UTF8.GetString(claro);
    }
}

/// <summary>Base32 RFC 4648 sin relleno (lo que usan las apps autenticadoras y <c>totp-rs</c>).</summary>
public static class Base32
{
    private const string Alfabeto = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Codificar(ReadOnlySpan<byte> datos)
    {
        var sb = new StringBuilder((datos.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in datos)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alfabeto[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0)
        {
            sb.Append(Alfabeto[(buffer << (5 - bits)) & 31]);
        }
        return sb.ToString();
    }

    /// <exception cref="FormatException">Trae caracteres fuera del alfabeto.</exception>
    public static byte[] Decodificar(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        var limpio = texto.Trim().TrimEnd('=').ToUpperInvariant();
        var salida = new List<byte>(limpio.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in limpio)
        {
            var v = Alfabeto.IndexOf(c, StringComparison.Ordinal);
            if (v < 0)
            {
                throw new FormatException("secreto TOTP inválido");
            }
            buffer = (buffer << 5) | v;
            bits += 5;
            if (bits >= 8)
            {
                salida.Add((byte)(buffer >> (bits - 8)));
                bits -= 8;
            }
        }
        return [.. salida];
    }
}
