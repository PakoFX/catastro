using System.Security.Cryptography;
using System.Text;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Konscious.Security.Cryptography;

namespace Catastro.Api.Infra;

/// <summary>
/// Argon2id (RF-CTA-03) en formato PHC, intercambiable con el crate <c>argon2</c> de Rust:
/// <c>$argon2id$v=19$m=19456,t=2,p=1$&lt;sal&gt;$&lt;hash&gt;</c> (base64 sin relleno, sal de 16 bytes,
/// hash de 32). Verifica con los parámetros que trae cada hash, así un cambio de parámetros
/// no invalida las contraseñas viejas. Es CPU pesado: corre fuera del hilo de la petición.
/// </summary>
public sealed class Argon : IHashContrasenas
{
    // Los de Argon2::default() en Rust (recomendación OWASP).
    private const int MemoriaKib = 19456;
    private const int Iteraciones = 2;
    private const int Paralelismo = 1;

    // #779: uno por procesador a la vez. Cada cálculo ocupa 19 MB y un hilo; una ráfaga sin tope dejaba sin hilos a lo demás.
    private static readonly SemaphoreSlim Turno = new(Math.Max(2, Environment.ProcessorCount));

    private static async Task<T> EnTurno<T>(Func<T> calculo)
    {
        await Turno.WaitAsync();
        try
        {
            return await Task.Run(calculo);
        }
        finally
        {
            Turno.Release();
        }
    }

    public Task<string> Hashear(Contrasena contrasena)
    {
        ArgumentNullException.ThrowIfNull(contrasena);
        var clara = contrasena.Exponer();
        return EnTurno(() =>
        {
            var sal = RandomNumberGenerator.GetBytes(16);
            var hash = Calcular(clara, sal, MemoriaKib, Iteraciones, Paralelismo, 32);
            return $"$argon2id$v=19$m={MemoriaKib},t={Iteraciones},p={Paralelismo}${B64(sal)}${B64(hash)}";
        });
    }

    public Task<bool> Verificar(Contrasena contrasena, string hash)
    {
        ArgumentNullException.ThrowIfNull(contrasena);
        var clara = contrasena.Exponer();
        return EnTurno(() =>
        {
            if (!Phc.TryParse(hash, out var phc))
            {
                return false;
            }
            var calculado = Calcular(clara, phc.Sal, phc.Memoria, phc.Iteraciones, phc.Paralelismo, phc.Hash.Length);
            return CryptographicOperations.FixedTimeEquals(calculado, phc.Hash);
        });
    }

    private static byte[] Calcular(string clara, byte[] sal, int memoria, int iteraciones, int paralelismo, int largo)
    {
        using var a = new Argon2id(Encoding.UTF8.GetBytes(clara))
        {
            Salt = sal,
            MemorySize = memoria,
            Iterations = iteraciones,
            DegreeOfParallelism = paralelismo,
        };
        return a.GetBytes(largo);
    }

    private static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=');

    private sealed record Phc(int Memoria, int Iteraciones, int Paralelismo, byte[] Sal, byte[] Hash)
    {
        /// <summary><c>$argon2id$v=19$m=…,t=…,p=…$sal$hash</c>; cualquier otra cosa no verifica.</summary>
        public static bool TryParse(string texto, out Phc phc)
        {
            phc = null!;
            var partes = texto.Split('$');
            if (partes is not ["", "argon2id", "v=19", var parametros, var sal, var hash])
            {
                return false;
            }
            var p = parametros.Split(',').Select(x => x.Split('=')).Where(x => x.Length == 2)
                .ToDictionary(x => x[0], x => int.TryParse(x[1], out var n) ? n : -1);
            if (!p.TryGetValue("m", out var m) || !p.TryGetValue("t", out var t) || !p.TryGetValue("p", out var par)
                || m <= 0 || t <= 0 || par <= 0)
            {
                return false;
            }
            try
            {
                phc = new Phc(m, t, par, DeB64(sal), DeB64(hash));
                return phc.Hash.Length >= 16;
            }
            catch (FormatException)
            {
                return false;
            }
        }

        private static byte[] DeB64(string s) => Convert.FromBase64String(s.PadRight(s.Length + (4 - s.Length % 4) % 4, '='));
    }
}
