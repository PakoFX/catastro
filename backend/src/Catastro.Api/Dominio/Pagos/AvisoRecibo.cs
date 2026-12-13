using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Dapper;

namespace Catastro.Api.Dominio.Pagos;

public sealed class ManejadorAvisarDevolucion(PgSistema sistema, ICorreos correos, Configuracion config) : IManejadorTrabajo
{
    public string Tipo => "avisar_devolucion";

    private sealed record Fila(long TramiteId, string Folio, decimal Monto);

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var pagoId = ((AvisarDevolucion)trabajo).PagoId;
        await using var tx = await sistema.Iniciar(Contexto.Sistema(), ct);
        var pago = await tx.Conexion.QuerySingleOrDefaultAsync<Fila>(tx.Cmd(
            """
            SELECT t.tramite_id, t.folio, p.monto
              FROM pagos.pago p JOIN pagos.orden_pago o USING (orden_pago_id)
              JOIN tramites.tramite t USING (tramite_id)
             WHERE p.pago_id = @id AND p.estado = 'refunded'
            """, new { id = pagoId.Valor }, ct));
        var correo = pago is null ? null : await tx.CorreoSolicitante(new TramiteId(pago.TramiteId), ct);
        await tx.Confirmar(ct);
        if (pago is not null && correo is { } para)
        {
            await correos.Enviar(Correos.DevolucionRealizada(para, pagoId, pago.Folio, Dinero.Nuevo(pago.Monto),
                $"{config.UrlPublica.TrimEnd('/')}/mis-tramites/{pago.Folio}"), ct);
        }
    }
}

/// <summary>
/// Avisa por correo al solicitante que se canceló el recibo oficial de su trámite. Igual que
/// <c>avisar_tramite</c>: el correo se busca al enviar y solo si está verificado; si no, no se manda nada.
/// </summary>
public sealed class ManejadorAvisarReciboCancelado(PgSistema sistema, ICorreos correos, Configuracion config) : IManejadorTrabajo
{
    public string Tipo => "avisar_recibo_cancelado";

    private sealed record Fila(string FolioRecibo, string FolioTramite, string TipoTramite, string Correo);

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var a = (AvisarReciboCancelado)trabajo;
        Fila? f;
        await using (var tx = await sistema.Iniciar(Contexto.Sistema(), ct))
        {
            f = await tx.Conexion.QuerySingleOrDefaultAsync<Fila>(new CommandDefinition(
                """
                SELECT r.folio AS folio_recibo, t.folio AS folio_tramite, t.tipo::text AS tipo_tramite, u.correo::text AS correo
                  FROM pagos.recibo_oficial r
                  JOIN pagos.pago p ON p.pago_id = r.pago_id
                  JOIN pagos.orden_pago o ON o.orden_pago_id = p.orden_pago_id
                  JOIN tramites.tramite t ON t.tramite_id = o.tramite_id
                  JOIN seguridad.usuario u ON u.usuario_id = t.solicitante_id
                 WHERE r.recibo_id = @id AND r.cancelado_en IS NOT NULL AND u.correo_verificado_en IS NOT NULL
                   AND u.estado NOT IN ('baja', 'bloqueada')
                """,
                new { id = a.ReciboId },
                tx.Tx,
                cancellationToken: ct));
            await tx.Confirmar(ct);
        }
        if (f is null)
        {
            return;
        }
        await correos.Enviar(Correos.AvisoReciboCancelado(
            Correo.Nuevo(f.Correo), f.FolioRecibo, f.FolioTramite, EnumBd.Parse<TipoTramite>(f.TipoTramite),
            $"{config.UrlPublica}/mis-tramites/{f.FolioTramite}"), ct);
    }
}
