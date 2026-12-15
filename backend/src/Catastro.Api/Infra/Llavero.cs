using System.Text.RegularExpressions;
using Catastro.Core;
using Catastro.Core.Tramites;

namespace Catastro.Api.Infra;

/// <summary>
/// RF-TRA-10 (#235): las llaves privadas de firma que tiene el servidor, una por <c>kid</c>. La principal
/// (<c>FIRMA_LLAVE_PRIVADA_PATH</c> + <c>FIRMA_KID</c>) y, en la carpeta de llaves, un archivo
/// <c>&lt;kid&gt;.key</c> por cada Director (<c>FIRMA_LLAVES_DIR</c>; por omisión, la carpeta de la principal).
/// Lee el archivo cada vez: una llave que se agrega sirve sin reiniciar la API (el reintento de la emisión la encuentra).
/// </summary>
public sealed partial class Llavero(LlaveLocal? principal, string? carpeta)
{
    /// <summary>La llave del sistema, con la que salen solos el recibo, el acuse y la constancia de no adeudo (#1068).</summary>
    public LlaveLocal? Principal => principal;

    /// <summary>Dónde van las llaves de los demás Directores (<c>null</c> si el servidor solo tiene la principal).</summary>
    public string? Carpeta => carpeta;

    /// <summary>La llave privada de ese <c>kid</c>, si el servidor la tiene.</summary>
    public LlaveLocal? Firmador(string kid)
    {
        ArgumentNullException.ThrowIfNull(kid);
        if (principal is not null && principal.Kid == kid)
        {
            return principal;
        }
        if (carpeta is null || !KidValido().IsMatch(kid))
        {
            return null;
        }
        var ruta = Ruta(carpeta, kid);
        return File.Exists(ruta) ? LlaveLocal.DesdeArchivo(ruta, kid) : null;
    }

    /// <summary>
    /// La llave con la que firma <paramref name="usuario"/>: vigente en <c>seguridad.llave_firma</c> y con su
    /// privada en el servidor; si tiene varias, la más reciente. La misma regla al autorizar (el Director firma)
    /// y al emitir (el worker), para que nada pase a «emitido» con una llave que el worker no puede usar.
    /// </summary>
    public async Task<(short Id, LlaveLocal Firmador)?> De(IRepoEmision tx, UsuarioId usuario, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        foreach (var (id, kid) in await tx.LlavesVigentes(usuario, ct))
        {
            if (Firmador(kid) is { } f)
            {
                return (id, f);
            }
        }
        return null;
    }

    /// <summary>#703: una llave nueva en la carpeta de llaves.</summary>
    public async Task<LlaveLocal> Nueva(CancellationToken ct = default)
    {
        const string NoSePuede = "El servidor no puede guardar llaves de firma; pide que configuren su carpeta de llaves";
        var kid = $"dir-{Guid.CreateVersion7():N}";
        var ruta = Ruta(carpeta ?? throw new Conflicto(NoSePuede), kid);
        try
        {
            await LlaveLocal.Crear(ruta, ct);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // En producción la carpeta de secretos se monta de solo lectura.
            throw new Conflicto(NoSePuede);
        }
        return LlaveLocal.DesdeArchivo(ruta, kid);
    }

    /// <summary>Quita una llave recién creada que no se pudo registrar.</summary>
    public void Borrar(string kid)
    {
        if (carpeta is not null)
        {
            File.Delete(Ruta(carpeta, kid));
        }
    }

    /// <summary>Archivo de la llave de ese <c>kid</c> dentro de la carpeta de llaves.</summary>
    public static string Ruta(string carpeta, string kid)
    {
        if (!KidValido().IsMatch(kid))
        {
            throw new ArgumentException("el kid solo lleva letras, números, punto, guion y guion bajo", nameof(kid));
        }
        return Path.Combine(carpeta, $"{kid}.key");
    }

    /// <summary>Con la principal (si existe) y la carpeta de <c>FIRMA_LLAVES_DIR</c> o la de la principal.</summary>
    public static Llavero DesdeEntorno()
    {
        var ruta = Environment.GetEnvironmentVariable("FIRMA_LLAVE_PRIVADA_PATH");
        var carpeta = Environment.GetEnvironmentVariable("FIRMA_LLAVES_DIR") is { Length: > 0 } d
            ? d
            : string.IsNullOrEmpty(ruta) ? null : Path.GetDirectoryName(Path.GetFullPath(LlaveLocal.Resolver(ruta)));
        return new Llavero(LlaveLocal.DesdeEntorno(), carpeta);
    }

    [GeneratedRegex("^[A-Za-z0-9_-][A-Za-z0-9._-]{0,63}$")]
    private static partial Regex KidValido();
}
