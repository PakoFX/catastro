namespace Catastro.Core.Predios;

// #915: el Administrador elige a un usuario y ve sus predios y todo lo que ha pedido de cada uno.

/// <summary>Un predio de la cuenta: suyo (o de la empresa que representa) o vinculado.</summary>
/// <param name="Relacion"><c>titular</c> (la mayor porción), <c>copropietario</c> o <c>vinculado</c> (lo ve sin ser dueño).</param>
/// <param name="Medio">Cómo se vinculó (<c>curp</c>, <c>gestor</c>…); <c>null</c> si es dueño sin vínculo.</param>
public sealed record PredioDeUsuario(Guid Uuid, string? Clave, string? Colonia, string? Calle, string? Numero, string Relacion,
    decimal? Porcentaje, string? Medio, DateTimeOffset? VinculadoEn);

/// <summary>Un trámite que la cuenta pidió sobre el predio, como lo ve el Administrador.</summary>
/// <param name="DiasHabiles">Días hábiles que le quedan si sigue abierto; <c>null</c> si ya terminó o no tiene plazo.</param>
public sealed record TramiteDeUsuario(long Id, string Folio, string Tipo, string Estado, DateTimeOffset FechaSolicitud, DateOnly? FechaLimite,
    int? DiasHabiles, string? Gestor);

/// <summary>Un cambio de estado del trámite (<c>tramite_evento</c>).</summary>
public sealed record EventoDeTramite(long TramiteId, DateTimeOffset Cuando, string? De, string A, string? Motivo);

/// <summary>Una orden de pago: cuándo se le pidió pagar, cuánto y por qué.</summary>
public sealed record OrdenDeTramite(long TramiteId, DateTimeOffset Cuando, decimal Monto, string Estado, string? Conceptos);

/// <summary>Un pago completado o devuelto, con su recibo.</summary>
/// <param name="Medio"><c>card</c>, <c>bank_account</c> o <c>store</c> (los nombres de Openpay).</param>
public sealed record PagoDeTramite(long TramiteId, DateTimeOffset Cuando, decimal Monto, string Medio, string Estado, string? ReciboFolio, Guid? ReciboCodigo);

/// <summary>Un documento emitido (cédula o constancia), con su folio y su código del verificador.</summary>
public sealed record EmitidoDeTramite(long TramiteId, DateTimeOffset Cuando, string Tipo, string Folio, Guid Codigo, string Estado);

/// <summary>Un documento que entregó en el trámite, con su estado y, si se rechazó, su motivo.</summary>
public sealed record EntregadoEnTramite(long TramiteId, string Nombre, string Estado, string? Motivo, DateTimeOffset SubidoEn);

/// <summary>Todo lo que la cuenta pidió sobre un predio, en crudo; el servicio arma la línea de tiempo.</summary>
public sealed record ActividadEnPredio(
    IReadOnlyList<TramiteDeUsuario> Tramites,
    IReadOnlyList<EventoDeTramite> Eventos,
    IReadOnlyList<OrdenDeTramite> Ordenes,
    IReadOnlyList<PagoDeTramite> Pagos,
    IReadOnlyList<EmitidoDeTramite> Emitidos,
    IReadOnlyList<EntregadoEnTramite> Documentos);

/// <summary>Persistencia de los predios de una cuenta para el Administrador (#915). La implementa la transacción.</summary>
public interface IRepoPrediosDeUsuario
{
    /// <summary>Si la cuenta existe y es de un ciudadano o persona moral.</summary>
    Task<bool> EsCuentaExterna(UsuarioId usuario, CancellationToken ct = default);

    /// <summary>Sus predios: de su persona o de la empresa que representa, y los que tiene vinculados.</summary>
    Task<IReadOnlyList<PredioDeUsuario>> PrediosDeUsuario(UsuarioId usuario, CancellationToken ct = default);

    /// <summary>Caja que los encuadra en el mapa (lng/lat mínimos y máximos); <c>null</c> sin geometrías.</summary>
    Task<double[]?> CajaPrediosDeUsuario(UsuarioId usuario, CancellationToken ct = default);

    /// <summary>Lo que la cuenta pidió sobre el predio; <c>null</c> si el predio no existe.</summary>
    Task<ActividadEnPredio?> ActividadEnPredio(UsuarioId usuario, Guid predio, CancellationToken ct = default);
}

/// <summary>Reglas de la vista del Administrador (#915).</summary>
public static class ReglasActividad
{
    private static readonly string[] Terminados = ["emitido", "rechazado", "vencido", "cancelado"];

    public static bool Abierto(string estado) => !Terminados.Contains(estado);

    /// <summary>Lo que cuenta como pagado: el pago completado que no se devolvió.</summary>
    public static bool Cuenta(PagoDeTramite p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return p.Estado == "completed";
    }

    public static string Medio(string metodo) => metodo switch
    {
        "card" => "tarjeta",
        "bank_account" => "SPEI",
        "store" => "tienda",
        _ => metodo,
    };
}
