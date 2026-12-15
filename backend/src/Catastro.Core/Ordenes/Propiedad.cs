using System.Globalization;
using Catastro.Core.Predios;

namespace Catastro.Core.Ordenes;

/// <summary>Por qué cambia el propietario (<c>tramite.motivo_cambio</c>, RF-MOV-11). Compra incluye donación.</summary>
public enum MotivoCambio
{
    Compra,
    Herencia,
    Sentencia,
}

// Cambio de propietario (RF-MOV-02): el comprador lo pide, el propietario vigente puede oponerse dentro del
// plazo y el Director resuelve la controversia antes de autorizar. Aquí van las reglas; el estado del predio
// usa ReglasPredio.Aplicar. Portado de crates/core/src/propiedad.rs. El plazo de oposición se abre al aprobar
// el expediente: IRepoAperturaMovimientos.AbrirOposicion y DiasHabiles.PlazoOposicion (Core/Tramites).

/// <summary>A favor de quién resolvió el Director.</summary>
public enum AFavor
{
    Comprador,
    Propietario,
}

public sealed record Espera(string Tipo, string Motivo, DateOnly? Hasta);

/// <summary>La oposición de una persona: quién, por qué, cuándo y cómo la resolvió el Director.</summary>
/// <param name="Espera">RF-MOV-09: la controversia espera <c>pruebas</c> o a un <c>juez</c>.</param>
public sealed record OposicionPresentada(
    long Id, string Por, string Motivo, DateTimeOffset En, AFavor? AFavor = null, string? MotivoResolucion = null, Espera? Espera = null)
{
    /// <summary>Solo se resuelve una oposición sin resolver, con motivo. Devuelve la oposición resuelta.</summary>
    public OposicionPresentada Resolver(AFavor aFavor, string motivo)
    {
        ArgumentNullException.ThrowIfNull(motivo);
        var m = motivo.Trim();
        if (m.Length == 0)
        {
            throw new Validacion("motivo", "Explica la resolución");
        }
        return AFavor is null
            ? this with { AFavor = aFavor, MotivoResolucion = m }
            : throw new Conflicto("No hay una controversia por resolver");
    }
}

/// <summary>Plazo de oposición de un cambio de propietario y las oposiciones que llegaron, una por persona.</summary>
/// <param name="PlazoVencido"><c>plazo &lt; hoy</c> con la fecha de México (<c>catalogo.hoy()</c>, la misma que usa <c>tramites.oponerse</c>).</param>
/// <param name="DiasHabilesRestantes">#1065: días hábiles después de hoy y hasta el último del plazo; 0 el último día o ya vencido.</param>
public sealed record Oposicion(DateOnly Plazo, bool PlazoVencido, int DiasHabilesRestantes, IReadOnlyList<OposicionPresentada> Presentadas)
{
    /// <summary>Hay al menos una oposición sin resolver.</summary>
    public bool EnControversia => Presentadas.Any(o => o.AFavor is null);

    /// <summary>
    /// El Director autoriza cuando el plazo venció y todas las oposiciones, si hubo, se resolvieron a favor del
    /// comprador. Resolver una antes no corta el plazo de los demás (#639).
    /// </summary>
    public void PermiteAutorizar()
    {
        if (Presentadas.Any(o => o.AFavor == AFavor.Propietario))
        {
            throw new Conflicto("La controversia se resolvió a favor del propietario");
        }
        if (EnControversia)
        {
            throw new Conflicto("Hay una oposición sin resolver: resuelve la controversia antes de autorizar");
        }
        if (!PlazoVencido)
        {
            throw new Conflicto(string.Create(
                CultureInfo.InvariantCulture, $"El propietario y los vecinos pueden oponerse hasta el {Plazo:dd/MM/yyyy}; autoriza después"));
        }
    }

    /// <summary>La oposición que el Director atiende. Sin <paramref name="id"/>, la única que queda sin resolver.</summary>
    public OposicionPresentada PorResolver(long? id) =>
        Presentadas.Where(o => o.AFavor is null && (id is null || o.Id == id)).ToList() switch
        {
            [var una] => una,
            [] => throw new Conflicto("No hay una controversia por resolver"),
            _ => throw new Conflicto("Hay varias oposiciones sin resolver: elige cuál"),
        };
}

/// <summary>Lo que ve quien se puede oponer: un cambio pedido sobre su predio o uno colindante. Al vecino no le llega quién compra.</summary>
public sealed record OposicionPendiente(string Folio, string Clave, string? Comprador, DateOnly Plazo, bool Opuesta, bool Vecino);

/// <summary>Qué se sabe del predio pedido. Nunca se le dice al solicitante si existe.</summary>
public abstract record PredioCompra
{
    /// <summary>Algo del propio solicitante lo impide (ya es dueño o ya lo pidió).</summary>
    public sealed record NoSePuede(string Motivo) : PredioCompra;

    /// <param name="Predio"><c>null</c> si la clave no está en el padrón: lo ve el Gestor, no el solicitante.</param>
    /// <param name="Transmite">El dueño vigente cuyos datos dio el solicitante, si coinciden.</param>
    public sealed record Recibida(PredioId? Predio, PersonaId? Transmite) : PredioCompra;
}

public interface IRepoPropiedad
{
    /// <summary>El solicitante no ve el predio (RLS): búsqueda por clave con permisos del dueño.</summary>
    Task<PredioCompra> PredioParaCambio(string clave, string? curpTransmite, CancellationToken ct = default);

    /// <summary>La CURP o el RFC son de quien hace la solicitud.</summary>
    Task<bool> EsDeQuienPide(string curpORfc, CancellationToken ct = default);

    Task GuardarDatosCambio(string folio, string clave, MotivoCambio motivo, decimal porcentaje, PersonaId? transmite, CancellationToken ct = default);

    Task<Oposicion?> OposicionDeTramite(TramiteId tramite, CancellationToken ct = default);

    /// <summary>Igual, pero bloquea el plazo: nadie se opone mientras el Director resuelve.</summary>
    Task<Oposicion?> OposicionParaResolver(TramiteId tramite, CancellationToken ct = default);

    /// <summary>
    /// El propietario vigente o un vecino se opone, una vez por persona. <c>null</c> si se registró; si no, el motivo
    /// (<c>"no_encontrado"</c> cuando el trámite no es sobre un predio suyo).
    /// </summary>
    Task<string?> Oponerse(string folio, string motivo, CancellationToken ct = default);

    Task<IReadOnlyList<OposicionPendiente>> OposicionesPendientes(CancellationToken ct = default);

    Task GuardarResolucion(OposicionPresentada oposicion, UsuarioId usuario, CancellationToken ct = default);

    /// <summary>#1064: otro trámite abierto sobre el predio (otro heredero) tiene una oposición sin resolver.</summary>
    Task<bool> OtraControversia(TramiteId tramite, PredioId predio, CancellationToken ct = default);

    Task CambiarEstadoPredio(PredioId predio, EstadoPredio estado, CancellationToken ct = default);

    /// <summary>
    /// Cierra hoy la parte que se transmite (todo si es 100 %), registra al nuevo propietario, quita los accesos de
    /// quien ya no es dueño y deja la ficha del movimiento.
    /// Devuelve el motivo si el predio ya no está activo; <c>null</c> si se aplicó.
    /// </summary>
    Task<string?> CambiarPropietario(TramiteId tramite, PredioId predio, PersonaId nuevo, string causa, CancellationToken ct = default);
}
