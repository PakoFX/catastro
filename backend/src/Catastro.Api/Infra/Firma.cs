using System.Security.Cryptography;
using Catastro.Core.Puertos;
using Dapper;
using Npgsql;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace Catastro.Api.Infra;

/// <summary>Ed25519 (RFC 8032): determinista, así que da la misma firma que ed25519-dalek en Rust.</summary>
public static class Ed25519
{
    public static byte[] Firmar(byte[] llavePrivada, byte[] carga)
    {
        var s = new Ed25519Signer();
        s.Init(true, new Ed25519PrivateKeyParameters(llavePrivada));
        s.BlockUpdate(carga, 0, carga.Length);
        return s.GenerateSignature();
    }

    /// <summary>Clave pública (32 bytes) de una llave privada.</summary>
    public static byte[] ClavePublica(byte[] llavePrivada) =>
        new Ed25519PrivateKeyParameters(llavePrivada).GeneratePublicKey().GetEncoded();

    /// <summary><c>true</c> solo si la firma es de esa clave pública sobre esos bytes exactos.</summary>
    public static bool Verificar(byte[] clavePublica, byte[] carga, byte[] firma)
    {
        ArgumentNullException.ThrowIfNull(clavePublica);
        ArgumentNullException.ThrowIfNull(carga);
        ArgumentNullException.ThrowIfNull(firma);
        if (clavePublica.Length != 32 || firma.Length != 64)
        {
            return false;
        }
        try
        {
            var v = new Ed25519Signer();
            v.Init(false, new Ed25519PublicKeyParameters(clavePublica));
            v.BlockUpdate(carga, 0, carga.Length);
            return v.VerifySignature(firma);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}

/// <summary>
/// <see cref="IFirmador"/> con una llave Ed25519 en archivo (RF-43): hex de 32 bytes, fuera del repo
/// (<c>FIRMA_LLAVE_PRIVADA_PATH</c> + <c>FIRMA_KID</c>). Mismo formato que la API de Rust.
/// </summary>
public sealed class LlaveLocal : IFirmador
{
    private readonly byte[] _privada;

    public string Kid { get; }

    private LlaveLocal(string kid, byte[] privada) => (Kid, _privada) = (kid, privada);

    public static LlaveLocal DesdeArchivo(string ruta, string kid)
    {
        var hex = File.ReadAllText(ruta).Trim();
        if (hex.Length != 64)
        {
            throw new InvalidOperationException("la llave debe ser hex de 32 bytes");
        }
        return new LlaveLocal(kid, Convert.FromHexString(hex));
    }

    /// <summary><c>null</c> si falta <c>FIRMA_LLAVE_PRIVADA_PATH</c>, <c>FIRMA_KID</c> o el archivo.</summary>
    public static LlaveLocal? DesdeEntorno()
    {
        var ruta = Environment.GetEnvironmentVariable("FIRMA_LLAVE_PRIVADA_PATH");
        var kid = Environment.GetEnvironmentVariable("FIRMA_KID");
        if (string.IsNullOrEmpty(ruta) || string.IsNullOrEmpty(kid))
        {
            return null;
        }
        ruta = Resolver(ruta);
        return File.Exists(ruta) ? DesdeArchivo(ruta, kid) : null;
    }

    /// <summary>
    /// #699: dónde está la llave de <c>FIRMA_LLAVE_PRIVADA_PATH</c>. <c>dotnet run --project</c> arranca en la carpeta
    /// del proyecto, así que <c>./secrets/firma_dev.key</c> del <c>.env</c> no se encontraba en la raíz del repo.
    /// Una ruta absoluta se usa tal cual; una relativa, desde el directorio de trabajo si ahí existe (como antes) y si
    /// no, desde la raíz del repo (la carpeta con <c>db/migrations</c>, como <see cref="Postgres.Migrador.Carpeta"/>).
    /// Sin repo (la imagen de Docker), se queda como viene.
    /// </summary>
    public static string Resolver(string ruta, string? desde = null)
    {
        ArgumentNullException.ThrowIfNull(ruta);
        desde ??= Directory.GetCurrentDirectory();
        if (Path.IsPathRooted(ruta) || File.Exists(Path.Combine(desde, ruta)))
        {
            return ruta;
        }
        for (var dir = new DirectoryInfo(desde); dir is not null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "db", "migrations")))
            {
                return Path.GetFullPath(Path.Combine(dir.FullName, ruta));
            }
        }
        return ruta;
    }

    public byte[] ClavePublica => Ed25519.ClavePublica(_privada);

    public Task<byte[]> Firmar(byte[] cargaCanonica, CancellationToken ct = default) =>
        Task.FromResult(Ed25519.Firmar(_privada, cargaCanonica));

    /// <summary>Escribe una llave nueva en ese archivo, que no debe existir; solo lo lee el dueño del proceso.</summary>
    public static async Task Crear(string ruta, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(ruta))!);
        var opciones = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            opciones.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }
        await using var archivo = new StreamWriter(ruta, opciones);
        await archivo.WriteAsync(Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)).AsMemory(), ct);
    }

    /// <summary>
    /// <c>catastro-api llave</c>: crea la llave si no existe y registra su clave pública en
    /// <c>seguridad.llave_firma</c> a nombre de <paramref name="titular"/> (con el DUEÑO de las tablas).
    /// Repetirlo no hace nada; un <c>kid</c> con otra clave pública es error.
    /// </summary>
    public static async Task Registrar(string cadenaDueno, string ruta, string kid, string titular, TextWriter salida)
    {
        ArgumentNullException.ThrowIfNull(salida);
        if (!File.Exists(ruta))
        {
            await Crear(ruta);
            await salida.WriteLineAsync($"llave nueva en {ruta}");
        }
        var publica = DesdeArchivo(ruta, kid).ClavePublica;
        await using var c = new NpgsqlConnection(cadenaDueno);
        var existente = await c.QuerySingleOrDefaultAsync<byte[]>(
            "SELECT clave_publica FROM seguridad.llave_firma WHERE kid = @kid", new { kid });
        if (existente is not null)
        {
            if (!existente.AsSpan().SequenceEqual(publica))
            {
                throw new InvalidOperationException($"el kid {kid} ya está registrado con otra clave pública: usa otro FIRMA_KID");
            }
            await salida.WriteLineAsync($"llave {kid} ya registrada");
            return;
        }
        var n = await c.ExecuteAsync(
            """
            INSERT INTO seguridad.llave_firma (kid, clave_publica, huella_sha256, titular_id, vigencia)
            SELECT @kid, @publica, @huella, u.usuario_id, tstzrange(now() - interval '1 minute', now() + interval '2 years')
              FROM seguridad.usuario u WHERE lower(u.correo) = lower(@titular)
            """,
            new { kid, publica, huella = SHA256.HashData(publica), titular });
        if (n == 0)
        {
            throw new InvalidOperationException($"no existe el usuario {titular} (corre `demo` o usa FIRMA_TITULAR)");
        }
        await salida.WriteLineAsync($"llave {kid} registrada a nombre de {titular}");
    }
}
