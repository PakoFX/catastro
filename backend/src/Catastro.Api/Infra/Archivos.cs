using System.Collections.Concurrent;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace Catastro.Api.Infra;

/// <summary>Dónde viven los archivos subidos y los PDF emitidos (portado de infra/archivos.rs).</summary>
public interface IArchivos
{
    Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default);

    Task<bool> Existe(string llave, CancellationToken ct = default);

    /// <exception cref="FileNotFoundException">No existe.</exception>
    Task<byte[]> Leer(string llave, CancellationToken ct = default);

    /// <summary>
    /// Borra el objeto; si no existe, no hace nada. En el negocio nada se borra: solo se limpian
    /// cargas que no llegaron a la base (<c>limpiar_archivo</c>).
    /// </summary>
    Task Borrar(string llave, CancellationToken ct = default);
}

/// <summary>En memoria: pruebas y desarrollo sin R2 (se pierden al reiniciar).</summary>
public sealed class ArchivosEnMemoria : IArchivos
{
    private readonly ConcurrentDictionary<string, byte[]> _datos = new(StringComparer.Ordinal);

    public Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default)
    {
        _datos[llave] = datos;
        return Task.CompletedTask;
    }

    public Task<byte[]> Leer(string llave, CancellationToken ct = default) =>
        _datos.TryGetValue(llave, out var d) ? Task.FromResult(d) : throw new FileNotFoundException("no existe", llave);

    public Task<bool> Existe(string llave, CancellationToken ct = default) => Task.FromResult(_datos.ContainsKey(llave));

    public Task Borrar(string llave, CancellationToken ct = default)
    {
        _datos.TryRemove(llave, out _);
        return Task.CompletedTask;
    }
}

/// <summary>
/// En una carpeta local (<c>ARCHIVOS=disco</c>, solo local): como la memoria, pero sobrevive a reiniciar la API, para
/// que una demo sin R2 conserve los documentos subidos y los PDF emitidos.
/// </summary>
public sealed class ArchivosEnDisco(string carpeta) : IArchivos
{
    /// <summary>Nombre de la carpeta, junto al <c>.env</c> (la raíz del repo); en .gitignore.</summary>
    public const string CarpetaLocal = ".archivos-local";

    private string Ruta(string llave)
    {
        var raiz = Path.GetFullPath(carpeta);
        var ruta = Path.GetFullPath(Path.Combine(raiz, llave));
        return ruta.StartsWith(raiz + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? ruta
            : throw new ArgumentException("llave fuera de la carpeta de archivos", nameof(llave));
    }

    public async Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default)
    {
        var ruta = Ruta(llave);
        Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
        await File.WriteAllBytesAsync(ruta, datos, ct);
    }

    public async Task<byte[]> Leer(string llave, CancellationToken ct = default)
    {
        var ruta = Ruta(llave);
        return File.Exists(ruta) ? await File.ReadAllBytesAsync(ruta, ct) : throw new FileNotFoundException("no existe", llave);
    }

    public Task<bool> Existe(string llave, CancellationToken ct = default) => Task.FromResult(File.Exists(Ruta(llave)));

    public Task Borrar(string llave, CancellationToken ct = default)
    {
        File.Delete(Ruta(llave)); // si no existe, no falla
        return Task.CompletedTask;
    }
}

/// <summary>
/// Cloudflare R2 por la API S3 (ADR-0001). El bucket es privado; los documentos se sirven a través
/// de la API (con RLS), nunca con URL pública.
/// </summary>
public sealed class R2(IAmazonS3 s3, string bucket) : IArchivos, IDisposable
{
    /// <summary><c>R2_ACCOUNT_ID</c>, <c>R2_ACCESS_KEY_ID</c>, <c>R2_SECRET_ACCESS_KEY</c>, <c>R2_BUCKET</c>; <c>null</c> si falta alguna.</summary>
    public static R2? DesdeEntorno()
    {
        string? V(string n) => Environment.GetEnvironmentVariable(n) is { Length: > 0 } v ? v : null;
        if (V("R2_ACCOUNT_ID") is not { } cuenta || V("R2_ACCESS_KEY_ID") is not { } llave
            || V("R2_SECRET_ACCESS_KEY") is not { } secreto || V("R2_BUCKET") is not { } bucket)
        {
            return null;
        }
        var config = new AmazonS3Config
        {
            ServiceURL = $"https://{cuenta}.r2.cloudflarestorage.com",
            ForcePathStyle = true,
            AuthenticationRegion = "auto",
            Timeout = TimeSpan.FromSeconds(30),
            // R2 no implementa las sumas de verificación por trailer que el SDK manda por omisión.
            RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
            ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        };
        return new R2(new AmazonS3Client(new BasicAWSCredentials(llave, secreto), config), bucket);
    }

    public async Task Guardar(string llave, string mime, byte[] datos, CancellationToken ct = default)
    {
        using var flujo = new MemoryStream(datos, writable: false);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = bucket,
            Key = llave,
            ContentType = mime,
            InputStream = flujo,
            DisablePayloadSigning = true,
        }, ct);
    }

    public async Task<byte[]> Leer(string llave, CancellationToken ct = default)
    {
        try
        {
            using var r = await s3.GetObjectAsync(bucket, llave, ct);
            using var m = new MemoryStream();
            await r.ResponseStream.CopyToAsync(m, ct);
            return m.ToArray();
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new FileNotFoundException("no existe", llave, e);
        }
    }

    public async Task<bool> Existe(string llave, CancellationToken ct = default)
    {
        try
        {
            await s3.GetObjectMetadataAsync(bucket, llave, ct);
            return true;
        }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    /// <summary>S3 responde bien aunque el objeto no exista.</summary>
    public Task Borrar(string llave, CancellationToken ct = default) => s3.DeleteObjectAsync(bucket, llave, ct);

    public void Dispose() => s3.Dispose();
}
