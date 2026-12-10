using System.Diagnostics;
using System.Text.Json;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Cuentas;

/// <summary>
/// Trabajo <c>consultar_curp</c> (RF-CTA-05, #212): confirma con RENAPO la CURP que se declaró al registrarse.
/// La llamada al proveedor va sin transacción abierta (ERS §9.2). Lo que RENAPO responda se guarda; si el
/// proveedor no responde, queda <c>sin_respuesta</c> y la excepción hace que la cola reintente con backoff.
/// Al agotarse, la CURP se queda sin confirmar y el Gestor decide con los documentos, como antes.
/// </summary>
public sealed class ManejadorConsultarCurp(PgSistema pg, IValidadorCurp renapo) : IManejadorTrabajo
{
    public string Tipo => "consultar_curp";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var usuario = new UsuarioId(((ConsultarCurp)trabajo).UsuarioId);
        CurpPorConsultar? c;
        await using (var tx = await pg.Iniciar(Contexto.Sistema(), ct))
        {
            c = await tx.CurpPorConsultar(usuario, ct);
            await tx.Confirmar(ct);
        }
        if (c is null)
        {
            return;
        }

        var reloj = Stopwatch.StartNew();
        ConsultaRenapo r;
        try
        {
            r = await renapo.Consultar(Curp.Nueva(c.Curp), c.Nombre, ct);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            var llamada = e is TaskCanceledException ? "timeout" : "error";
            await Guardar(c, "sin_respuesta", llamada, null, JsonSerializer.Serialize(new { error = e.Message }), reloj, ct);
            throw;
        }
        await Guardar(c, r.Respuesta.Clave, r.Respuesta.Clave, r.RequestId, r.Crudo, reloj, ct);
    }

    private async Task Guardar(CurpPorConsultar c, string resultado, string llamada, string? requestId, string respuesta, Stopwatch reloj, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(Contexto.Sistema(), ct);
        await tx.GuardarConsultaCurp(c, renapo.Proveedor, resultado, llamada, requestId, respuesta, (int)reloj.ElapsedMilliseconds, ct);
        await tx.Confirmar(ct);
    }
}
