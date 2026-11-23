using Npgsql;

namespace Catastro.Datagen;

/// <summary>
/// Conexión y transacción de la carga, con parámetros posicionales (<c>$1</c>, <c>$2</c>…) para pasar
/// arreglos completos a <c>unnest</c>: una sentencia por tabla. Sin límite de tiempo (la carga tarda).
/// </summary>
internal sealed class Db(NpgsqlConnection conexion, NpgsqlTransaction tx)
{
    public NpgsqlConnection Conexion { get; } = conexion;

    public NpgsqlTransaction Tx { get; } = tx;

    private NpgsqlCommand Comando(string sql, object?[] parametros)
    {
        var cmd = new NpgsqlCommand(sql, Conexion, Tx) { CommandTimeout = 0 };
        foreach (var p in parametros)
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = p ?? DBNull.Value });
        }
        return cmd;
    }

    public async Task<int> Ejecutar(string sql, params object?[] parametros)
    {
        await using var cmd = Comando(sql, parametros);
        return await cmd.ExecuteNonQueryAsync();
    }

    public async Task<T> Escalar<T>(string sql, params object?[] parametros)
    {
        await using var cmd = Comando(sql, parametros);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    public async Task<NpgsqlDataReader> Leer(string sql, params object?[] parametros)
    {
        var cmd = Comando(sql, parametros);
        return await cmd.ExecuteReaderAsync(System.Data.CommandBehavior.Default);
    }

    public async Task<List<long>> Ids(string sql, params object?[] parametros)
    {
        var ids = new List<long>();
        await using (var lector = await Leer(sql, parametros))
        {
            while (await lector.ReadAsync())
            {
                ids.Add(lector.GetInt64(0));
            }
        }
        return ids;
    }

    /// <summary><c>postgres://usuario:clave@host:puerto/base</c> → cadena de Npgsql.</summary>
    public static string Cadena(string url)
    {
        if (!url.StartsWith("postgres", StringComparison.Ordinal))
        {
            return url;
        }
        var u = new Uri(url);
        var credenciales = u.UserInfo.Split(':', 2).Select(Uri.UnescapeDataString).ToArray();
        return new NpgsqlConnectionStringBuilder
        {
            Host = u.Host,
            Port = u.Port > 0 ? u.Port : 5432,
            Database = u.AbsolutePath.TrimStart('/'),
            Username = credenciales[0],
            Password = credenciales.Length > 1 ? credenciales[1] : null,
        }.ConnectionString;
    }
}
