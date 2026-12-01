using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Recibos;

namespace Catastro.Api.Dominio.Recibos;

/// <summary>Casos de uso de los recibos del predial (RF-40).</summary>
public static class ServicioRecibos
{
    public static async Task<(IReadOnlyList<Recibo> Recibos, long Total)> Consultar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid uuid, Pagina pagina, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoRecibosPredial
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var predio = await tx.PredioDeRecibos(uuid, ct) ?? throw new NoEncontrado("predio");
        var recibos = await tx.RecibosPredial(predio, pagina, ct);
        await tx.Confirmar(ct);
        return recibos;
    }
}
