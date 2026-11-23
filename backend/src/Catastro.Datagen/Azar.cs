namespace Catastro.Datagen;

/// <summary>
/// Generador pseudoaleatorio determinista (SplitMix64): la misma semilla da exactamente los mismos
/// datos en cualquier máquina y versión. Mismo algoritmo que tenía crates/datagen.
/// </summary>
internal sealed class Azar(ulong semilla)
{
    private ulong _estado = semilla;

    public ulong U64()
    {
        _estado += 0x9E37_79B9_7F4A_7C15;
        var z = _estado;
        z = (z ^ (z >> 30)) * 0xBF58_476D_1CE4_E5B9;
        z = (z ^ (z >> 27)) * 0x94D0_49BB_1331_11EB;
        return z ^ (z >> 31);
    }

    /// <summary>Entero en <c>0..n</c> (sesgo de módulo despreciable para n pequeños).</summary>
    public int Rango(int n) => (int)(U64() % (ulong)Math.Max(n, 1));

    /// <summary>Flotante uniforme en <c>[a, b)</c>.</summary>
    public double Entre(double a, double b) => a + ((b - a) * ((U64() >> 11) / (double)(1UL << 53)));

    public bool Prob(double p) => Entre(0.0, 1.0) < p;

    public T Elegir<T>(IReadOnlyList<T> xs) => xs[Rango(xs.Count)];
}
