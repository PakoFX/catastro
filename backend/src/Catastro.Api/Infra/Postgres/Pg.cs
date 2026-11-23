using System.Text.Json;
using Catastro.Core;
using Catastro.Core.Puertos;
using Dapper;
using Npgsql;

namespace Catastro.Api.Infra.Postgres;

/// <summary>
/// Adaptador Postgres: el pool (<see cref="NpgsqlDataSource"/>) es el almacén y cada <see cref="PgTx"/> es la
/// unidad de trabajo de un trámite. Los <c>IRepo…</c> del dominio se implementan sobre <see cref="PgTx"/>
/// (clase parcial, UN archivo por módulo en esta carpeta), así ninguna consulta corre fuera de la transacción.
/// </summary>
public sealed class Pg(NpgsqlDataSource fuente) : IAlmacen<PgTx>
{
    public NpgsqlDataSource Fuente { get; } = fuente;

    public Task<PgTx> Iniciar(Contexto ctx, CancellationToken ct = default) => PgTx.Abrir(Fuente, ctx, sistema: false, ct);
}

/// <summary>
/// Lo que usa el worker: como <see cref="Pg"/>, pero marca la transacción con <c>app.sistema = 'si'</c>.
/// Sin sesión hay dos cosas distintas: el worker (sistema) y una petición anónima (registro, login, webhook).
/// Solo el primero lee lo que RLS reserva al sistema (p. ej. <c>predio_sistema</c>, 0018).
/// </summary>
public sealed class PgSistema(NpgsqlDataSource fuente) : IAlmacen<PgTx>
{
    public Task<PgTx> Iniciar(Contexto ctx, CancellationToken ct = default) => PgTx.Abrir(fuente, ctx, sistema: true, ct);
}

/// <summary>
/// Una transacción abierta. Las consultas de cada módulo usan <see cref="Conexion"/> y <see cref="Tx"/> con Dapper:
/// <code>await Conexion.QueryAsync&lt;Fila&gt;(new CommandDefinition(sql, args, Tx, cancellationToken: ct));</code>
/// Desecharla sin <see cref="Confirmar"/> hace ROLLBACK.
/// </summary>
public sealed partial class PgTx : ITransaccion
{
    public NpgsqlConnection Conexion { get; }
    public NpgsqlTransaction Tx { get; }

    private PgTx(NpgsqlConnection conexion, NpgsqlTransaction tx) => (Conexion, Tx) = (conexion, tx);

    internal static async Task<PgTx> Abrir(NpgsqlDataSource fuente, Contexto ctx, bool sistema, CancellationToken ct)
    {
        var conexion = await fuente.OpenConnectionAsync(ct);
        try
        {
            var tx = await conexion.BeginTransactionAsync(ct);
            var (usuario, rol) = ctx.Actor is { } a ? (a.UsuarioId.ToString(), a.Rol.Clave()) : ("", "");
            // `true` = local a la transacción: al terminar, la conexión vuelve limpia al pool.
            await conexion.ExecuteAsync(new CommandDefinition(
                """
                SELECT set_config('app.usuario_id', @usuario, true), set_config('app.rol', @rol, true),
                       set_config('app.request_id', @request, true), set_config('app.sistema', @sistema, true)
                """,
                new { usuario, rol, request = ctx.RequestId.ToString(), sistema = sistema && ctx.Actor is null ? "si" : "" },
                tx,
                cancellationToken: ct));
            return new PgTx(conexion, tx);
        }
        catch
        {
            await conexion.DisposeAsync();
            throw;
        }
    }

    public Task Confirmar(CancellationToken ct = default) => Tx.CommitAsync(ct);

    public async ValueTask DisposeAsync()
    {
        // Si no se confirmó, Dispose de la transacción hace ROLLBACK.
        await Tx.DisposeAsync();
        await Conexion.DisposeAsync();
    }

    /// <summary>Atajo: <see cref="CommandDefinition"/> dentro de esta transacción.</summary>
    public CommandDefinition Cmd(string sql, object? args = null, CancellationToken ct = default) =>
        new(sql, args, Tx, cancellationToken: ct);
}

/// <summary>Cola de trabajos (outbox) sobre la transacción.</summary>
public sealed partial class PgTx : IColaTrabajo
{
    public async Task Encolar(Trabajo trabajo, DateTimeOffset? ejecutarEn = null, CancellationToken ct = default)
    {
        var payload = JsonSerializer.Serialize(trabajo, Json.Opciones);
        using var doc = JsonDocument.Parse(payload);
        var tipo = doc.RootElement.TryGetProperty("tipo", out var t) ? t.GetString() : "desconocido";
        await Conexion.ExecuteAsync(Cmd(
            "INSERT INTO auditoria.cola_trabajo (tipo, payload, ejecutar_en) VALUES (@tipo, @payload::jsonb, coalesce(@ejecutarEn, now()))",
            new { tipo, payload, ejecutarEn },
            ct));
    }
}

/// <summary>
/// Ajustes globales de Dapper: columnas snake_case → propiedades PascalCase y <see cref="DateOnly"/> para
/// las columnas <c>date</c> (Dapper no lo trae). Se llama una vez al arrancar (Program).
/// </summary>
public static class ConfiguracionDapper
{
    private static int _hecho;

    public static void Registrar()
    {
        if (Interlocked.Exchange(ref _hecho, 1) == 1)
        {
            return;
        }
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        SqlMapper.AddTypeHandler(new ManejadorDateOnly());
    }

    private sealed class ManejadorDateOnly : SqlMapper.TypeHandler<DateOnly>
    {
        public override void SetValue(System.Data.IDbDataParameter parameter, DateOnly value)
        {
            parameter.Value = value;
            if (parameter is NpgsqlParameter p)
            {
                p.NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Date;
            }
        }

        public override DateOnly Parse(object value) => value switch
        {
            DateOnly d => d,
            DateTime t => DateOnly.FromDateTime(t),
            _ => throw new InvalidCastException($"no se puede convertir {value.GetType().Name} a DateOnly"),
        };
    }
}
