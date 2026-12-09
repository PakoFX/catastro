using Catastro.Core;
using Catastro.Core.Predios;
using Microsoft.Extensions.Caching.Memory;

namespace Catastro.Api.Dominio.Predios;

/// <summary>
/// Teselas ya armadas para el personal que ve todos los predios (Gestor y Director: RLS les da la misma tesela),
/// en memoria de la API (#260, ERS §10.2). La llave lleva la versión del mapa (<c>cartografia.cambio_mapa</c>): al cambiar la cartografía
/// cambia la versión y las entradas viejas ya no se piden; salen por tamaño o por tiempo sin uso.
/// El ciudadano y la persona moral ven solo sus predios: sus teselas no se guardan.
/// </summary>
public sealed class CacheTeselas : IDisposable
{
    /// <summary>Tope de memoria: unas 600 a 1 000 teselas de z15 a z17.</summary>
    public const long LimiteBytes = 128L * 1024 * 1024;

    private const int SobrecargaBytes = 512;

    private readonly MemoryCache cache = new(new MemoryCacheOptions { SizeLimit = LimiteBytes });

    /// <summary>Tesela con su ETag.</summary>
    public sealed record Entrada(byte[] Mvt, string Etag);

    private sealed record Llave(long Version, byte Z, uint X, uint Y, string? Fondo);

    /// <summary>Solo Gestor y Director: la política <c>predio_personal</c> les deja ver todos los predios.</summary>
    public static bool Compartida(Contexto ctx) => ctx?.Actor?.Rol is Rol.Gestor or Rol.Director;

    public bool Buscar(long version, Tesela t, string? fondo, out Entrada? entrada) =>
        cache.TryGetValue(new Llave(version, t.Z, t.X, t.Y, fondo), out entrada);

    public void Guardar(long version, Tesela t, string? fondo, Entrada entrada)
    {
        ArgumentNullException.ThrowIfNull(entrada);
        cache.Set(new Llave(version, t.Z, t.X, t.Y, fondo), entrada, new MemoryCacheEntryOptions
        {
            // Más lo que ocupa la entrada aunque la tesela venga vacía (llave, ETag, objetos de la caché).
            Size = entrada.Mvt.Length + SobrecargaBytes,
            SlidingExpiration = TimeSpan.FromMinutes(30),
        });
    }

    public void Dispose() => cache.Dispose();
}
