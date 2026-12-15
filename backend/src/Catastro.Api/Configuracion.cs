using System.Security.Cryptography;
using System.Text;

namespace Catastro.Api;

/// <summary>Configuración desde variables de entorno (.env en local). Mismas variables que la API de Rust.</summary>
public sealed record Configuracion
{
    public required string Direccion { get; init; }
    public required string DatabaseUrl { get; init; }

    /// <summary>Rol <c>catastro_publico</c> para el verificador del QR.</summary>
    public required string DatabaseUrlPublico { get; init; }

    public required IReadOnlyList<string> OrigenesCors { get; init; }

    /// <summary>Base de los enlaces que van en correos (verificación, recuperación).</summary>
    public required string UrlPublica { get; init; }

    /// <summary>Sin llave, los correos van al doble falso (solo se registra el asunto).</summary>
    public string? ResendApiKey { get; init; }

    public required string CorreoRemitente { get; init; }

    /// <summary>Llave de Didit para consultar la CURP en RENAPO (RF-CTA-05). Sin ella, el doble <c>RenapoFalso</c>.</summary>
    public string? DiditApiKey { get; init; }

    /// <summary>Basic Auth que Openpay manda en cada webhook. Sin ella, el webhook responde 401 a todo.</summary>
    public CredencialesWebhook? WebhookOpenpay { get; init; }

    /// <summary>
    /// <c>SIN_SEGUNDO_FACTOR=1</c>: en local, toda sesión cuenta como si ya hubiera confirmado su TOTP (no se pide el código).
    /// Solo se acepta si <c>URL_PUBLICA</c> apunta a localhost; en cualquier otro lado la API no arranca.
    /// </summary>
    public bool SinSegundoFactor { get; init; }

    public static Configuracion DesdeEntorno(Func<string, string?>? leer = null)
    {
        leer ??= Environment.GetEnvironmentVariable;
        string Exigir(string n) => leer(n) is { Length: > 0 } v
            ? v
            : throw new InvalidOperationException($"falta la variable de entorno {n}");
        var urlPublica = leer("URL_PUBLICA") ?? "http://localhost:5173";
        var sinSegundoFactor = leer("SIN_SEGUNDO_FACTOR") == "1";
        if (sinSegundoFactor && !EsLocal(urlPublica))
        {
            throw new InvalidOperationException("SIN_SEGUNDO_FACTOR=1 solo se permite en local (URL_PUBLICA en localhost)");
        }
        return new Configuracion
        {
            Direccion = leer("API_DIRECCION") ?? "0.0.0.0:8080",
            DatabaseUrl = Exigir("DATABASE_URL"),
            DatabaseUrlPublico = Exigir("DATABASE_URL_PUBLICO"),
            OrigenesCors = (leer("API_ORIGENES_CORS") ?? "")
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            UrlPublica = urlPublica,
            SinSegundoFactor = sinSegundoFactor,
            ResendApiKey = leer("RESEND_API_KEY") is { Length: > 0 } k ? k : null,
            CorreoRemitente = leer("CORREO_REMITENTE") ?? "Catastro Coatzacoalcos <no-responder@catastro.example>",
            DiditApiKey = leer("DIDIT_API_KEY") is { Length: > 0 } d ? d : null,
            WebhookOpenpay = CredencialesWebhook.Nuevas(
                leer("OPENPAY_WEBHOOK_USER") ?? "", leer("OPENPAY_WEBHOOK_PASSWORD") ?? ""),
        };
    }

    private static bool EsLocal(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host == "localhost");
}

/// <summary>Usuario y contraseña del webhook de Openpay (<c>OPENPAY_WEBHOOK_USER</c>/<c>_PASSWORD</c>).</summary>
public sealed class CredencialesWebhook
{
    private readonly string _usuario;
    private readonly string _contrasena;

    private CredencialesWebhook(string usuario, string contrasena) => (_usuario, _contrasena) = (usuario, contrasena);

    /// <summary><c>null</c> si falta alguno de los dos: un webhook sin contraseña no se acepta.</summary>
    public static CredencialesWebhook? Nuevas(string usuario, string contrasena) =>
        usuario.Length > 0 && contrasena.Length > 0 ? new CredencialesWebhook(usuario, contrasena) : null;

    /// <summary>
    /// Compara el encabezado <c>Authorization: Basic …</c> en tiempo constante (sobre SHA-256
    /// de cada parte, así tampoco se filtra la longitud).
    /// </summary>
    public bool Aceptan(string authorization)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        if (!authorization.StartsWith("Basic ", StringComparison.Ordinal))
        {
            return false;
        }
        string texto;
        try
        {
            texto = Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim()));
        }
        catch (FormatException)
        {
            return false;
        }
        var i = texto.IndexOf(':', StringComparison.Ordinal);
        if (i < 0)
        {
            return false;
        }
        static bool Igual(string a, string b) =>
            CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
        return Igual(texto[..i], _usuario) & Igual(texto[(i + 1)..], _contrasena);
    }

    public override string ToString() => "CredencialesWebhook(***)";
}
