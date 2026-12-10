using Catastro.Api.Infra.Postgres;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Ordenes;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>
/// Trabajo <c>vencer_documento</c> (DIO-5, RF-DOC-02): un adjunto aprobado cuya vigencia ya pasó queda vencido y
/// hay que reemplazarlo. Si el trámite estaba en revisión, pasa a observaciones (con su aviso por correo y su plazo
/// de 15 días hábiles). Si todavía no toca, o el documento sigue en revisión, se vuelve a programar.
/// </summary>
public sealed class ManejadorVencerDocumento(PgSistema pg, IReloj reloj) : IManejadorTrabajo
{
    public string Tipo => "vencer_documento";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var id = ((VencerDocumento)trabajo).DocumentoId;
        var hoy = reloj.Hoy();
        await using var tx = await pg.Iniciar(Contexto.Sistema(), ct);
        if (await tx.DocumentoParaVencer(id, ct) is not { Documento.FechaVigencia: { } vigencia } d
            || await tx.TramiteParaActualizar(d.Folio, ct) is not { } t
            || !PlazosExpediente.RevisaVigencias(t.Estado)
            || !d.Documento.Estado.Entregado())
        {
            // Sin vigencia, trámite ya dictaminado o terminado, o documento ya rechazado o vencido: nada que hacer.
            await tx.Confirmar(ct);
            return;
        }
        if (!PlazosExpediente.Vencio(vigencia, hoy) || !d.Documento.Estado.Aprobado())
        {
            // Aún vigente, o vencido pero todavía en revisión: se revisa el día siguiente a la vigencia (o mañana).
            var siguiente = (vigencia > hoy ? vigencia : hoy).AddDays(1);
            await tx.Encolar(new VencerDocumento(id), PlazosExpediente.InicioDelDia(siguiente), ct);
            await tx.Confirmar(ct);
            return;
        }

        await tx.GuardarEstadoDocumento(id, Documentos.Aplicar(d.Documento.Estado, new EventoDocumento.Vencer(), null), ct);
        if (t.Estado == EstadoTramite.EnRevision)
        {
            var cambio = t.Transicionar(EventoTramite.VencerDocumento, null, $"Venció «{d.Nombre}»; súbelo de nuevo");
            if (!await tx.GuardarEstadoTramite(t, cambio, ct))
            {
                throw new Conflicto("El trámite cambió mientras vencía el documento; se reintenta");
            }
        }
        else if (t.Estado == EstadoTramite.Observaciones)
        {
            // Ya tiene que corregir algo: se le avisa que ahora también falta este documento.
            await tx.Encolar(new AvisarTramite(t.Id, EstadoTramite.Observaciones), null, ct);
        }
        await tx.Confirmar(ct);
    }
}

/// <summary>
/// Trabajo <c>vencer_observaciones</c> (DIO-5, RF-TRA-04, ERS §8.1): si el trámite sigue en observaciones después de
/// 15 días hábiles desde que entró, vence. El cambio a «vencido» encola el aviso por correo al solicitante. Si todavía
/// no toca, se vuelve a programar para el día siguiente al límite.
/// </summary>
public sealed class ManejadorVencerObservaciones(PgSistema pg, IReloj reloj) : IManejadorTrabajo
{
    public string Tipo => "vencer_observaciones";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var id = ((VencerObservaciones)trabajo).TramiteId;
        await using var tx = await pg.Iniciar(Contexto.Sistema(), ct);
        if (await tx.UltimasObservaciones(id, ct) is not { } u
            || await tx.TramiteParaActualizar(u.Folio, ct) is not { Estado: EstadoTramite.Observaciones } t)
        {
            // Ya corrigió, o el trámite terminó por otro camino.
            await tx.Confirmar(ct);
            return;
        }
        var limite = await tx.Vencimiento(PlazosExpediente.DiaLocal(u.Desde), PlazosExpediente.PlazoObservaciones, ct);
        if (!PlazosExpediente.Vencio(limite, reloj.Hoy()))
        {
            await tx.Encolar(new VencerObservaciones(id), PlazosExpediente.InicioDelDia(limite.AddDays(1)), ct);
            await tx.Confirmar(ct);
            return;
        }
        var cambio = t.Transicionar(
            EventoTramite.VencerPlazo, null, $"Venció el plazo de {PlazosExpediente.PlazoObservaciones} días hábiles para corregir las observaciones");
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw new Conflicto("El trámite cambió mientras vencía el plazo; se reintenta");
        }
        // RF-CAS-04 (#236): la orden que el Director devolvió al Gestor no se queda abierta.
        if (await tx.OrdenDevuelta(t.Id, ct) is { } otId && await tx.OrdenTrabajoParaActualizar(otId, ct) is { } ot)
        {
            ot.CancelarPorVencimiento(cambio.Motivo!);
            await tx.GuardarOrdenTrabajo(ot, ct);
        }
        await tx.Confirmar(ct);
    }
}

/// <summary>
/// Trabajo <c>vencer_diferencia</c> (#490, RF-MOV-08): se programa al autorizar la diferencia de un alta, para el fin de
/// sus 15 días hábiles. Si para entonces no se pagó, el trámite vence sin devolución: se cancelan la orden de pago, la de
/// trabajo y el borrador del predio. Si ya se pagó, o hay otra diferencia en camino, no hace nada.
/// </summary>
public sealed class ManejadorVencerDiferencia(PgSistema pg, IReloj reloj) : IManejadorTrabajo
{
    public string Tipo => "vencer_diferencia";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        var id = ((VencerDiferencia)trabajo).TramiteId;
        await using var tx = await pg.Iniciar(Contexto.Sistema(), ct);
        if (await tx.FolioDeTramite(id, ct) is not { } folio
            || await tx.TramiteParaActualizar(folio, ct) is not { Tipo: TipoTramite.Alta, Estado: EstadoTramite.PorAutorizar } t
            || await tx.OrdenDelTramite(t.Id, ct) is not { Estado: EstadoOrdenPago.Pendiente or EstadoOrdenPago.Expirada } orden
            || await tx.DiferenciaDelAlta(t.Id, ct) is null)
        {
            // Ya pagó, el trámite terminó por otro camino o el Director tiene otra diferencia por decidir.
            await tx.Confirmar(ct);
            return;
        }
        if (orden.Estado == EstadoOrdenPago.Pendiente && orden.FechaLimite > reloj.Ahora())
        {
            await tx.Encolar(new VencerDiferencia(id), orden.FechaLimite, ct);
            await tx.Confirmar(ct);
            return;
        }
        var motivo = $"Venció el plazo de {PlazosExpediente.PlazoDiferencia} días hábiles para pagar la diferencia; lo pagado no se devuelve";
        var cambio = t.Transicionar(EventoTramite.VencerDiferencia, null, motivo);
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw new Conflicto("El trámite cambió mientras vencía la diferencia; se reintenta");
        }
        await tx.ExpirarOrdenes(t.Id, ct);
        if (await tx.TrazoDelCobro(t.Id, ct) is { } trazo && await tx.OrdenTrabajoParaActualizar(trazo.OtId, ct) is { Estado: EstadoOt.PorAutorizar } ot)
        {
            ot.CancelarPorFaltaDePago(motivo);
            await tx.GuardarOrdenTrabajo(ot, ct);
        }
        await tx.CerrarBorradores(t.Id, ct);
        await tx.Confirmar(ct);
    }
}
