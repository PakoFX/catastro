using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Dapper;
using Npgsql;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// Aplica <c>db/migrations</c> con el DUEÑO de las tablas (<c>catastro-api migrar</c>). Es compatible con
/// <c>sqlx migrate</c>: usa su misma tabla <c>_sqlx_migrations</c>, su checksum (SHA-384 del archivo) y una
/// transacción por migración. Así una base migrada por Rust la reconoce C# y al revés.
/// </summary>
public static partial class Migrador
{
    private sealed record Aplicada(long Version, byte[] Checksum, bool Success);

    public sealed record Migracion(long Version, string Descripcion, string Sql, byte[] Checksum);

    /// <summary>Lee las migraciones en orden. Normaliza CRLF → LF: el checksum es el del archivo en Linux (CI/VPS).</summary>
    public static IReadOnlyList<Migracion> Leer(string carpeta) =>
    [
        .. Directory.GetFiles(carpeta, "*.sql")
            .Select(ruta => (ruta, m: Nombre().Match(Path.GetFileName(ruta))))
            .Where(x => x.m.Success)
            .Select(x =>
            {
                var sql = File.ReadAllText(x.ruta, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
                return new Migracion(
                    long.Parse(x.m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture),
                    x.m.Groups[2].Value.Replace('_', ' '),
                    sql,
                    SHA384.HashData(Encoding.UTF8.GetBytes(sql)));
            })
            .OrderBy(m => m.Version),
    ];

    /// <summary>
    /// ¿La huella guardada es la de esta migración? También vale la del mismo archivo con CRLF: así la calculaba
    /// sqlx (Rust) en Windows, y el SQL es idéntico.
    /// </summary>
    public static bool Coincide(Migracion m, ReadOnlySpan<byte> guardado)
    {
        ArgumentNullException.ThrowIfNull(m);
        return guardado.SequenceEqual(m.Checksum)
            || guardado.SequenceEqual(SHA384.HashData(Encoding.UTF8.GetBytes(m.Sql.Replace("\n", "\r\n", StringComparison.Ordinal))));
    }

    /// <summary>Aplica las pendientes. Falla si una ya aplicada cambió (una migración aplicada no se edita).</summary>
    public static async Task<int> Aplicar(string cadena, string carpeta, TextWriter salida, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(salida);
        await using var c = new NpgsqlConnection(cadena);
        await c.OpenAsync(ct);
        await c.ExecuteAsync(new CommandDefinition(
            """
            CREATE TABLE IF NOT EXISTS _sqlx_migrations (
                version BIGINT PRIMARY KEY, description TEXT NOT NULL, installed_on TIMESTAMPTZ NOT NULL DEFAULT now(),
                success BOOLEAN NOT NULL, checksum BYTEA NOT NULL, execution_time BIGINT NOT NULL)
            """,
            cancellationToken: ct));
        // Mismo candado que sqlx: dos procesos no migran a la vez.
        await c.ExecuteAsync(new CommandDefinition("SELECT pg_advisory_lock(7362026)", cancellationToken: ct));
        try
        {
            var aplicadas = (await c.QueryAsync<Aplicada>(new CommandDefinition(
                    "SELECT version, checksum, success FROM _sqlx_migrations ORDER BY version", cancellationToken: ct)))
                .ToDictionary(a => a.Version);
            var nuevas = 0;
            foreach (var m in Leer(carpeta))
            {
                if (aplicadas.TryGetValue(m.Version, out var a))
                {
                    if (!a.Success)
                    {
                        throw new InvalidOperationException($"la migración {m.Version} quedó a medias; revísala a mano");
                    }
                    if (!Coincide(m, a.Checksum))
                    {
                        throw new InvalidOperationException($"la migración {m.Version} cambió después de aplicarse");
                    }
                    continue;
                }
                var reloj = Stopwatch.StartNew();
                await using var tx = await c.BeginTransactionAsync(ct);
                await c.ExecuteAsync(new CommandDefinition(m.Sql, transaction: tx, cancellationToken: ct, commandTimeout: 600));
                await c.ExecuteAsync(new CommandDefinition(
                    """
                    INSERT INTO _sqlx_migrations (version, description, success, checksum, execution_time)
                    VALUES (@Version, @Descripcion, true, @Checksum, @nanos)
                    """,
                    new { m.Version, m.Descripcion, m.Checksum, nanos = reloj.Elapsed.Ticks * 100 },
                    tx,
                    cancellationToken: ct));
                await tx.CommitAsync(ct);
                await salida.WriteLineAsync($"  {m.Version:0000} {m.Descripcion}");
                nuevas++;
            }
            return nuevas;
        }
        finally
        {
            await c.ExecuteAsync(new CommandDefinition("SELECT pg_advisory_unlock(7362026)", cancellationToken: CancellationToken.None));
        }
    }

    /// <summary>Busca <c>db/migrations</c> subiendo desde el directorio actual (o <c>MIGRACIONES_DIR</c>).</summary>
    public static string Carpeta()
    {
        if (Environment.GetEnvironmentVariable("MIGRACIONES_DIR") is { Length: > 0 } d)
        {
            return d;
        }
        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            var ruta = Path.Combine(dir.FullName, "db", "migrations");
            if (Directory.Exists(ruta))
            {
                return ruta;
            }
        }
        throw new DirectoryNotFoundException("no encontré db/migrations");
    }

    [GeneratedRegex(@"^(\d+)_(.+)\.sql$")]
    private static partial Regex Nombre();
}
