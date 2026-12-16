using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Core.Puertos;
using Dapper;
using Npgsql;

namespace Catastro.Api.Trabajos;

/// <summary>
/// Sabe ejecutar un tipo de trabajo de la cola. Cada módulo registra los suyos en DI
/// (<c>services.AddSingleton&lt;IManejadorTrabajo, MiManejador&gt;()</c>) sin tocar el worker.
/// </summary>
public interface IManejadorTrabajo
{
    /// <summary>Valor de <c>cola_trabajo.tipo</c> (p. ej. <c>enviar_correo</c>).</summary>
    string Tipo { get; }

    Task Ejecutar(Trabajo trabajo, CancellationToken ct);
}

/// <summary>Manda los correos encolados (<c>enviar_correo</c>).</summary>
public sealed class ManejadorCorreo(ICorreos correos) : IManejadorTrabajo
{
    public string Tipo => "enviar_correo";

    public Task Ejecutar(Trabajo trabajo, CancellationToken ct) =>
        correos.Enviar((EnviarCorreo)trabajo, ct);
}

/// <summary>
/// <c>limpiar_archivo</c>: borra un objeto que se subió pero que ninguna fila usa (la carga falló o
/// la API se cayó antes de confirmar). Si ya está en uso, no hace nada.
/// </summary>
public sealed class ManejadorLimpiarArchivo(NpgsqlDataSource fuente, IArchivos archivos) : IManejadorTrabajo
{
    public string Tipo => "limpiar_archivo";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var llave = ((LimpiarArchivo)trabajo).Llave;
        await using var c = await fuente.OpenConnectionAsync(ct);
        var enUso = await c.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT seguridad.archivo_en_uso(@llave)", new { llave }, cancellationToken: ct));
        if (!enUso)
        {
            await archivos.Borrar(llave, ct);
        }
    }
}

/// <summary>
/// Worker de <c>auditoria.cola_trabajo</c> (outbox). Toma un trabajo en una transacción corta, lo ejecuta
/// SIN transacción abierta y registra el resultado. Fallas: reintento con backoff exponencial hasta
/// <c>max_intentos</c>; al agotarlos queda fallido y se administra en <c>/api/v1/trabajos</c>.
/// Solo toma los tipos que tiene registrados: los demás se quedan en la cola (útil mientras conviven
/// el worker de Rust y el de C#).
/// </summary>
public sealed partial class Worker(NpgsqlDataSource fuente, IEnumerable<IManejadorTrabajo> manejadores, ILogger<Worker> log)
    : BackgroundService
{
    private readonly Dictionary<string, IManejadorTrabajo> _manejadores = manejadores.ToDictionary(m => m.Tipo);

    private sealed record Tomado(long TrabajoId, string Tipo, string Payload, short Intentos, short MaxIntentos);

    /// <summary>Procesa un trabajo listo. <c>false</c> si no había ninguno.</summary>
    public async Task<bool> UnaVez(CancellationToken ct)
    {
        await using var c = await fuente.OpenConnectionAsync(ct);
        // El candado dura 5 min: si el proceso muere a medio trabajo, otro lo retoma. Lo encolado en la misma
        // transacción tiene la misma hora: el id desempata para que salga en el orden en que se encoló.
        var t = await c.QuerySingleOrDefaultAsync<Tomado>(new CommandDefinition(
            """
            UPDATE auditoria.cola_trabajo
               SET intentos = intentos + 1, bloqueado_hasta = now() + interval '5 minutes'
             WHERE trabajo_id = (
                   SELECT trabajo_id FROM auditoria.cola_trabajo
                    WHERE terminado_en IS NULL AND tipo = ANY(@tipos) AND intentos < max_intentos
                      AND ejecutar_en <= now() AND (bloqueado_hasta IS NULL OR bloqueado_hasta < now())
                    ORDER BY ejecutar_en, trabajo_id
                    LIMIT 1 FOR UPDATE SKIP LOCKED)
             RETURNING trabajo_id, tipo, payload::text AS payload, intentos, max_intentos
            """,
            new { tipos = _manejadores.Keys.ToArray() },
            cancellationToken: ct));
        if (t is null)
        {
            return false;
        }

        Exception? error = null;
        try
        {
            var trabajo = JsonSerializer.Deserialize<Trabajo>(t.Payload, Json.Opciones)
                ?? throw new JsonException("payload vacío");
            await _manejadores[t.Tipo].Ejecutar(trabajo, ct);
        }
#pragma warning disable CA1031 // Cualquier falla del trabajo se registra y se reintenta; el worker no se cae.
        // Un tiempo de espera de HttpClient (p. ej. Resend tarda) también es OperationCanceledException: solo se deja
        // pasar la cancelación cuando de verdad se está apagando la API.
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
#pragma warning restore CA1031
        {
            error = e;
        }

        if (error is null)
        {
            await c.ExecuteAsync(new CommandDefinition(
                "UPDATE auditoria.cola_trabajo SET terminado_en = now(), bloqueado_hasta = NULL, ultimo_error = NULL WHERE trabajo_id = @id",
                new { id = t.TrabajoId },
                cancellationToken: ct));
            return true;
        }
        if (t.Intentos >= t.MaxIntentos)
        {
            // Dead letter: alguien tiene que verlo. Solo identificadores, nunca el payload.
            Agotado(log, t.TrabajoId, t.Tipo, t.Intentos);
        }
        else
        {
            Fallo(log, error, t.TrabajoId, t.Tipo, t.Intentos);
        }
        await c.ExecuteAsync(new CommandDefinition(
            """
            UPDATE auditoria.cola_trabajo
               SET ultimo_error = @error, bloqueado_hasta = NULL,
                   ejecutar_en = now() + make_interval(mins => power(2, @intentos::int)::int)
             WHERE trabajo_id = @id
            """,
            new { id = t.TrabajoId, error = error.Message, intentos = (int)t.Intentos },
            cancellationToken: ct));
        return true;
    }

    private static readonly TimeSpan CadaCuanto = TimeSpan.FromMinutes(10);

    /// <summary>#630: si el reparto de casos se quedó sin corrida viva (falló hasta agotarse o se descartó), la agenda.</summary>
    public async Task AsegurarPeriodicos(CancellationToken ct)
    {
        if (!_manejadores.ContainsKey("repartir_casos"))
        {
            return;
        }
        await using var c = await fuente.OpenConnectionAsync(ct);
        await c.ExecuteAsync(new CommandDefinition("SELECT tramites.asegurar_reparto()", cancellationToken: ct));
    }

    /// <summary>Bucle del worker: vacía la cola y duerme 2 s cuando no hay nada.</summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var revision = DateTimeOffset.MinValue;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (DateTimeOffset.UtcNow - revision >= CadaCuanto)
                {
                    revision = DateTimeOffset.UtcNow;
                    await AsegurarPeriodicos(stoppingToken);
                }
                if (await UnaVez(stoppingToken))
                {
                    continue;
                }
            }
            catch (NpgsqlException e)
            {
                ErrorBd(log, e);
            }
#pragma warning disable CA1031 // Una excepción que escape de un BackgroundService apaga toda la API: se registra y se sigue.
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
#pragma warning restore CA1031
            {
                ErrorInesperado(log, e);
            }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "trabajo {TrabajoId} ({Tipo}) agotó sus {Intentos} intentos: queda fallido")]
    private static partial void Agotado(ILogger log, long trabajoId, string tipo, short intentos);

    [LoggerMessage(Level = LogLevel.Warning, Message = "trabajo {TrabajoId} ({Tipo}) falló en el intento {Intentos}")]
    private static partial void Fallo(ILogger log, Exception e, long trabajoId, string tipo, short intentos);

    [LoggerMessage(Level = LogLevel.Error, Message = "worker: error inesperado; sigue con el siguiente trabajo")]
    private static partial void ErrorInesperado(ILogger log, Exception e);

    [LoggerMessage(Level = LogLevel.Error, Message = "worker: error de base de datos")]
    private static partial void ErrorBd(ILogger log, Exception e);
}

/// <summary>Doble de correo: solo registra el asunto (sin RESEND_API_KEY).</summary>
public sealed partial class CorreoFalso(ILogger<CorreoFalso> log) : ICorreos
{
    public Task Enviar(EnviarCorreo mensaje, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mensaje);
        Enviado(log, mensaje.Asunto);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "correo falso: «{Asunto}»")]
    private static partial void Enviado(ILogger log, string asunto);
}
