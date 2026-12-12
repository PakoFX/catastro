using System.Diagnostics;
using System.Net;
using System.Threading.Channels;
using Catastro.Api.Sesiones;
using Dapper;
using Microsoft.AspNetCore.Http.Timeouts;
using Npgsql;

namespace Catastro.Api.Auditoria;

// Registro de solicitudes con patrón observer (portado de crates/api/src/auditoria).
//
// Sujeto: Auditor. El middleware arma un EventoSolicitud por cada request y se lo notifica;
// cada IObservador suscrito decide qué hacer (BD, log, métricas…). Agregar un destino nuevo
// = implementar IObservador y registrarlo en Program, sin tocar el middleware.
//
// Solo identificadores, nunca contenido: sin cuerpo ni query string (puede traer CURP o
// correo) y la ruta como patrón (/predios/{uuid}).

public sealed record EventoSolicitud(
    Guid RegistroId,
    Guid RequestId,
    long? UsuarioId,
    string? Rol,
    string Metodo,
    string Ruta,
    int Estado,
    int DuracionMs,
    IPAddress? Ip,
    string? AgenteUsuario,
    DateTimeOffset OcurridoEn)
{
    public bool RechazoLimiteVerificador { get; init; }
}

/// <summary>Un destino del registro. Corre en el camino de la respuesta: rápido y sin bloquear.</summary>
public interface IObservador
{
    void Notificar(EventoSolicitud evento);
}

/// <summary>El sujeto: reparte cada evento a todos sus observadores.</summary>
public sealed class Auditor(IEnumerable<IObservador> observadores)
{
    private readonly IObservador[] _observadores = [.. observadores];

    public void Notificar(EventoSolicitud evento)
    {
        foreach (var o in _observadores)
        {
            o.Notificar(evento);
        }
    }
}

public static class MiddlewareAuditoria
{
    internal static readonly object RechazoLimiteVerificador = new();

    /// <summary>Rutas que no se registran: los health checks llegan cada pocos segundos.</summary>
    private static readonly HashSet<string> SinRegistro = ["/api/v1/salud", "/api/v1/salud/lista"];

    /// <summary>Se monta después de <c>UseRouting</c> para conocer la ruta como patrón.</summary>
    public static IApplicationBuilder UsarAuditoria(this IApplicationBuilder app) =>
        app.Use(async (http, siguiente) =>
        {
            var patron = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            if (patron is null)
            {
                await siguiente(http);
                return;
            }
            var ruta = "/" + patron.TrimStart('/');
            if (SinRegistro.Contains(ruta))
            {
                await siguiente(http);
                return;
            }
            var reloj = Stopwatch.StartNew();
            var ocurrido = DateTimeOffset.UtcNow;
            // El manejador de errores va AFUERA de este middleware: si la solicitud termina en excepción, aquí la
            // respuesta todavía dice 200. El código real es el que le dará el manejador (como en Rust).
            int? estado = null;
            try
            {
                await siguiente(http);
            }
            catch (Exception e)
            {
                estado = EstadoDe(http, e);
                throw;
            }
            finally
            {
                var actor = http.Items[ActorAuditado.Llave] as ActorAuditado;
                string? agente = http.Request.Headers.UserAgent.ToString() is { Length: > 0 } a ? a[..Math.Min(a.Length, 256)] : null;
                http.RequestServices.GetRequiredService<Auditor>().Notificar(new EventoSolicitud(
                    Guid.CreateVersion7(),
                    SolicitudId.De(http),
                    actor?.UsuarioId,
                    actor?.Rol,
                    http.Request.Method,
                    ruta,
                    estado ?? http.Response.StatusCode,
                    (int)Math.Min(reloj.ElapsedMilliseconds, int.MaxValue),
                    http.Connection.RemoteIpAddress,
                    agente,
                    ocurrido)
                {
                    RechazoLimiteVerificador = http.Items.ContainsKey(RechazoLimiteVerificador),
                });
            }
        });

    /// <summary>
    /// El código que de verdad tendrá la respuesta. Si el navegador canceló (mover el mapa, cambiar de página) ASP.NET
    /// da 499 y si se agotó el tiempo, 408: ninguno es un error de la API, así que no se anotan como 500.
    /// </summary>
    private static int EstadoDe(HttpContext http, Exception e)
    {
        if (e is OperationCanceledException or IOException && http.RequestAborted.IsCancellationRequested)
        {
            // Dentro de UseRequestTimeouts, RequestAborted también se cancela al agotarse el tiempo.
            var agotado = http.Features.Get<IHttpRequestTimeoutFeature>()?.RequestTimeoutToken.IsCancellationRequested == true;
            if (!agotado)
            {
                return StatusCodes.Status499ClientClosedRequest;
            }
            // UseRequestTimeouts solo atrapa la cancelación; una IOException con el tiempo agotado sí sale como error.
            if (e is OperationCanceledException)
            {
                return StatusCodes.Status408RequestTimeout;
            }
        }
        return Problemas.De(Problemas.Desenvolver(e)).Status;
    }
}

/// <summary>Escribe cada evento en el log (consola en local).</summary>
public sealed partial class ObservadorLog(ILogger<ObservadorLog> log) : IObservador
{
    public void Notificar(EventoSolicitud evento)
    {
        ArgumentNullException.ThrowIfNull(evento);
        Solicitud(log, evento.RequestId, evento.UsuarioId, evento.Metodo, evento.Ruta, evento.Estado, evento.DuracionMs);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "solicitud {RequestId} usuario={UsuarioId} {Metodo} {Ruta} -> {Estado} ({DuracionMs} ms)")]
    private static partial void Solicitud(ILogger log, Guid requestId, long? usuarioId, string metodo, string ruta, int estado, int duracionMs);
}

/// <summary>
/// Persiste en <c>auditoria.registro_solicitud</c> sin frenar la respuesta: el middleware deja el evento
/// en un canal acotado y un servicio en segundo plano los inserta en lotes. Si la BD se atora y el canal
/// se llena, se descartan eventos con advertencia en vez de tumbar la API.
/// </summary>
public sealed partial class ObservadorBd(NpgsqlDataSource fuente, ILogger<ObservadorBd> log) : BackgroundService, IObservador
{
    private const int Lote = 500;

    private readonly Channel<EventoSolicitud> _canal =
        Channel.CreateBounded<EventoSolicitud>(new BoundedChannelOptions(10_000) { FullMode = BoundedChannelFullMode.DropWrite });

    public void Notificar(EventoSolicitud evento)
    {
        if (evento.RechazoLimiteVerificador && evento.Estado == StatusCodes.Status429TooManyRequests)
        {
            return;
        }
        if (!_canal.Writer.TryWrite(evento))
        {
            Saturado(log, evento.RequestId);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lote = new List<EventoSolicitud>(Lote);
        try
        {
            while (await _canal.Reader.WaitToReadAsync(stoppingToken))
            {
                while (lote.Count < Lote && _canal.Reader.TryRead(out var e))
                {
                    lote.Add(e);
                }
                await Guardar(lote, CancellationToken.None);
            }
        }
        catch (OperationCanceledException)
        {
            // Al apagar: vacía lo que quede.
            while (_canal.Reader.TryRead(out var e))
            {
                lote.Add(e);
            }
            await Guardar(lote, CancellationToken.None);
        }
    }

    private async Task Guardar(List<EventoSolicitud> lote, CancellationToken ct)
    {
        if (lote.Count == 0)
        {
            return;
        }
        try
        {
            await using var c = await fuente.OpenConnectionAsync(ct);
            await c.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO auditoria.registro_solicitud
                  (registro_id, request_id, usuario_id, rol, metodo, ruta, estado, duracion_ms, ip, agente_usuario, ocurrido_en)
                SELECT * FROM UNNEST(@registro::uuid[], @request::uuid[], @usuario::int8[], @rol::text[], @metodo::text[],
                                     @ruta::text[], @estado::int2[], @duracion::int4[], @ip::inet[], @agente::text[],
                                     @ocurrido::timestamptz[])
                """,
                new
                {
                    registro = lote.Select(e => e.RegistroId).ToArray(),
                    request = lote.Select(e => e.RequestId).ToArray(),
                    usuario = lote.Select(e => e.UsuarioId).ToArray(),
                    rol = lote.Select(e => e.Rol).ToArray(),
                    metodo = lote.Select(e => e.Metodo).ToArray(),
                    ruta = lote.Select(e => e.Ruta).ToArray(),
                    estado = lote.Select(e => (short)e.Estado).ToArray(),
                    duracion = lote.Select(e => e.DuracionMs).ToArray(),
                    ip = lote.Select(e => e.Ip).ToArray(),
                    agente = lote.Select(e => e.AgenteUsuario).ToArray(),
                    ocurrido = lote.Select(e => e.OcurridoEn.UtcDateTime).ToArray(),
                },
                cancellationToken: ct));
        }
        catch (NpgsqlException e)
        {
            NoGuardado(log, e, lote.Count);
        }
        lote.Clear();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "registro de solicitudes saturado; evento {RequestId} descartado")]
    private static partial void Saturado(ILogger log, Guid requestId);

    [LoggerMessage(Level = LogLevel.Error, Message = "no se pudo guardar el registro de solicitudes ({Perdidos} eventos)")]
    private static partial void NoGuardado(ILogger log, Exception e, int perdidos);
}
