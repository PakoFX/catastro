using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Pagos;

// Orden de pago y cargo de Openpay (ERS §8.3, RF-PAG). Portado de crates/core/src/pagos.rs.

public enum EstadoOrdenPago
{
    PorAutorizar,
    Pendiente,
    Pagada,
    Expirada,
    Cancelada,
}

/// <summary>Mismos nombres que Openpay: la conciliación compara sin traducir.</summary>
public enum EstadoCargo
{
    InProgress,
    ChargePending,
    Completed,
    Failed,
    Cancelled,
    Refunded,
}

public enum MetodoPago
{
    [Etiqueta("card")] Tarjeta,
    [Etiqueta("bank_account")] Spei,
    [Etiqueta("store")] Tienda,
}

public static class PagosExtensiones
{
    /// <summary>
    /// Openpay manda eventos repetidos y fuera de orden: solo se avanza. También se acepta
    /// <c>cancelled → completed</c> (#642) porque cancelar localmente una referencia SPEI/tienda no impide que
    /// Openpay confirme un pago tardío antes de su <c>due_date</c> y debe registrarse como discrepancia.
    /// </summary>
    public static bool PuedePasarA(this EstadoCargo actual, EstadoCargo nuevo) => (actual, nuevo) switch
    {
        (EstadoCargo.ChargePending or EstadoCargo.InProgress,
            EstadoCargo.Completed or EstadoCargo.Failed or EstadoCargo.Cancelled or EstadoCargo.Refunded) => true,
        (EstadoCargo.Cancelled, EstadoCargo.Completed) => true,
        (EstadoCargo.Completed, EstadoCargo.Refunded) => true,
        _ => false,
    };

    public static string Texto(this EstadoCargo e) => EnumBd.Texto(e);

    public static string Texto(this EstadoOrdenPago e) => EnumBd.Texto(e);

    public static string Texto(this MetodoPago m) => EnumBd.Texto(m);

    /// <summary>Forma de pago del catálogo del SAT (c_FormaPago).</summary>
    public static string FormaPagoSat(this MetodoPago m) => m switch
    {
        MetodoPago.Tarjeta => "04/28 · Tarjeta bancaria",
        MetodoPago.Spei => "03 · Transferencia electrónica de fondos (SPEI)",
        _ => "01 · Efectivo en tienda (Paynet)",
    };
}

public abstract record EventoOrden
{
    public sealed record CargoCompletado : EventoOrden;

    public sealed record Expirar : EventoOrden;

    /// <summary>RF-COB-01: el Director autoriza los cobros que propuso el Gestor.</summary>
    public sealed record Autorizar : EventoOrden;

    public sealed record Cancelar(string Justificacion) : EventoOrden;
}

/// <param name="OrderId">Se manda a Openpay como <c>order_id</c> (idempotencia).</param>
public sealed record OrdenPago(OrdenPagoId Id, TramiteId TramiteId, string OrderId, Dinero Monto, DateTimeOffset FechaLimite, EstadoOrdenPago Estado)
{
    public EstadoOrdenPago Estado { get; private set; } = Estado;

    /// <summary><c>actor = null</c> es el sistema (webhook re-consultado, vencimientos).</summary>
    public void Aplicar(EventoOrden evento, Actor? actor)
    {
        ArgumentNullException.ThrowIfNull(evento);
        var director = actor?.Rol == Rol.Director;
        Estado = (Estado, evento, actor) switch
        {
            (EstadoOrdenPago.Pendiente, EventoOrden.CargoCompletado, null) => EstadoOrdenPago.Pagada,
            (EstadoOrdenPago.Pendiente, EventoOrden.Expirar, null) => EstadoOrdenPago.Expirada,
            (EstadoOrdenPago.PorAutorizar, EventoOrden.Autorizar, not null) when director => EstadoOrdenPago.Pendiente,
            (EstadoOrdenPago.PorAutorizar, EventoOrden.Cancelar c, not null) when director => string.IsNullOrWhiteSpace(c.Justificacion)
                ? throw new Validacion("justificacion", "La cancelación requiere justificación")
                : EstadoOrdenPago.Cancelada,
            (_, EventoOrden.Cancelar or EventoOrden.Autorizar, _) when !director => throw new Prohibido("solo el Director decide los cobros"),
            _ => throw new TransicionInvalida("orden de pago", Estado.Texto(), evento switch
            {
                EventoOrden.CargoCompletado => "cargo completado",
                EventoOrden.Expirar => "expirar",
                EventoOrden.Autorizar => "autorizar",
                _ => "cancelar",
            }),
        };
    }

    /// <summary>¿El cargo que reporta Openpay paga ESTA orden? Monto exacto, nunca "aproximado".</summary>
    public bool Cubre(CargoPasarela cargo) => cargo is not null && cargo.Estado == EstadoCargo.Completed && cargo.Monto == Monto;
}

/// <summary>Cómo paga el ciudadano. La tarjeta llega tokenizada por Openpay.js (RF-PAG-02).</summary>
public abstract record MetodoCargo
{
    public abstract MetodoPago Metodo { get; }

    public sealed record Tarjeta(string SourceId, string DeviceSessionId, string UrlRetorno) : MetodoCargo
    {
        public override MetodoPago Metodo => MetodoPago.Tarjeta;
    }

    public sealed record Spei(DateTimeOffset? FechaLimite = null) : MetodoCargo
    {
        public override MetodoPago Metodo => MetodoPago.Spei;
    }

    public sealed record Tienda(DateTimeOffset FechaLimite) : MetodoCargo
    {
        public override MetodoPago Metodo => MetodoPago.Tienda;
    }
}

/// <summary>
/// A quién se le cobra. Openpay lo exige en todo cargo sin cliente registrado. Solo nombre y correo:
/// nada más de la persona sale hacia la pasarela.
/// </summary>
public sealed record ClienteCargo(string Nombre, Correo Correo);

public sealed record SolicitudCargo(string OrderId, Dinero Monto, string Descripcion, MetodoCargo Metodo, ClienteCargo Cliente);

/// <summary>Lo que Openpay dice de un cargo (al crearlo o al re-consultarlo).</summary>
/// <param name="Referencia">Referencia Paynet o CLABE SPEI.</param>
/// <param name="Url3ds">Redirección de 3D Secure (tarjeta).</param>
public sealed record CargoPasarela(
    string OpenpayId,
    EstadoCargo Estado,
    Dinero Monto,
    string? Referencia = null,
    string? UrlComprobante = null,
    string? Url3ds = null,
    string? Autorizacion = null,
    int? ErrorCode = null);

/// <summary>Renglón de la orden: una tarifa vigente del tipo de trámite (RF-PAG-01).</summary>
/// <param name="Unidad"><c>MXN</c> o <c>UMA</c>.</param>
/// <param name="HistorialId">Bimestre del predial; entonces no hay tarifa (RF-PAG-09).</param>
public sealed record Concepto(long TarifaId, string Descripcion, Dinero Monto, string Unidad, long? HistorialId = null)
{
    public DesglosePredial? DesglosePredial { get; init; }
    public Dinero? PrecioPorLote { get; init; }
    public decimal? BaseM2 { get; init; }
    public decimal? BloqueM2 { get; init; }
}

/// <summary>Componentes monetarios del padrón en el momento en que se seleccionó el bimestre.</summary>
public sealed record DesglosePredial(decimal ImporteBase, decimal Recargos, decimal Descuentos, decimal AbonosAnteriores);

/// <summary>
/// Un renglón que propone el Gestor: tarifa vigente del tipo de trámite y cuántas veces se cobra o, desde #1119, el
/// importe en pesos que escribe el Gestor (con cantidad 1). Lo que se cobra por bloque de superficie sigue con cantidad.
/// </summary>
public sealed record RenglonCobro(long TarifaId, int Cantidad, Dinero? Importe = null);

/// <summary>La orden más reciente de un movimiento, como la ven el Gestor y el Director (RF-COB-01).</summary>
public sealed record PropuestaCobro(OrdenPago Orden, UsuarioId? Autor, string? Observaciones, IReadOnlyList<Concepto> Conceptos);

/// <summary>Lo que resuelve el Director sobre los cobros.</summary>
public enum DecisionCobro
{
    Autoriza,
    Devuelve,
    Rechaza,
}

public static class Cobro
{
    public const int CantidadMaximaRenglon = 1000;

    /// <summary>#1119: tope del importe que escribe el Gestor en un renglón.</summary>
    public static readonly Dinero ImporteMaximoRenglon = Dinero.Nuevo(999_999.99m);

    /// <summary>#1119: lo que se cobra por bloque de superficie se propone con cantidad; lo demás, con importe.</summary>
    public static bool PorUnidad(Concepto tarifa) => tarifa?.BloqueM2 is not null;

    /// <summary>Movimientos cuyos cobros propone el Gestor y autoriza el Director antes de trabajar.</summary>
    public static bool SeProponen(TipoTramite t) => t is TipoTramite.Alta or TipoTramite.Fusion or TipoTramite.Subdivision;

    /// <summary>Movimientos que se pagan antes de abrir su orden de trabajo.</summary>
    public static bool AntesDeLaOrden(TipoTramite t) => SeProponen(t) || t == TipoTramite.CambioPropietario;

    /// <summary>Conceptos con su importe. El servidor calcula: del navegador solo llegan tarifa y cantidad.</summary>
    public static IReadOnlyList<Concepto> Renglones(IReadOnlyList<Concepto> tarifas, IReadOnlyList<RenglonCobro> pedidos)
    {
        ArgumentNullException.ThrowIfNull(tarifas);
        ArgumentNullException.ThrowIfNull(pedidos);
        if (pedidos.Count == 0 || pedidos.Select(p => p.TarifaId).Distinct().Count() != pedidos.Count)
        {
            throw new Validacion("renglones", "Elige al menos un concepto, sin repetir");
        }
        return [.. pedidos.Select(p =>
        {
            var t = tarifas.FirstOrDefault(x => x.TarifaId == p.TarifaId) ?? throw new Validacion("renglones", "Hay un concepto que no es de este trámite");
            if (p.Importe is { } importe)
            {
                // #1119: el Gestor escribe cuánto se cobra; el Director lo revisa al autorizar (ADR-0007).
                return PorUnidad(t) ? throw new Validacion("renglones", $"«{t.Descripcion}» se cobra por bloque: escribe la cantidad")
                    : p.Cantidad != 1 ? throw new Validacion("renglones", "Escribe el importe o la cantidad, no los dos")
                    : importe == Dinero.Cero ? throw new Validacion("renglones", "El importe debe ser mayor que $0.00")
                    : importe.CompareTo(ImporteMaximoRenglon) > 0 ? throw new Validacion("renglones", "El importe máximo de un concepto es $999,999.99")
                    : t with { Monto = importe };
            }
            return p.Cantidad is < 1 or > CantidadMaximaRenglon
                ? throw new Validacion("renglones", $"La cantidad va de 1 a {CantidadMaximaRenglon}")
                : t with { Monto = t.Monto.Multiplicar(p.Cantidad), Descripcion = p.Cantidad == 1 ? t.Descripcion : $"{t.Descripcion} × {p.Cantidad}" };
        })];
    }

    /// <summary>Total de la orden. El navegador nunca calcula montos: sale de aquí. Solo tarifas en MXN.</summary>
    public static Dinero MontoOrden(IReadOnlyList<Concepto> conceptos)
    {
        ArgumentNullException.ThrowIfNull(conceptos);
        if (conceptos.Count == 0)
        {
            throw new Conflicto("No hay tarifa vigente para este trámite");
        }
        if (conceptos.Any(c => c.Unidad != "MXN"))
        {
            throw new Conflicto("Hay tarifas en UMA; todavía no se cobran en línea");
        }
        var total = Dinero.Sumar(conceptos.Select(c => c.Monto));
        return total == Dinero.Cero ? throw new Conflicto("El trámite no tiene costo") : total;
    }

    /// <summary>
    /// <c>order_id</c> que va a Openpay en cada intento: Openpay no acepta repetirlo, y eso mismo frena el
    /// doble clic (dos intentos simultáneos piden el mismo número).
    /// </summary>
    public static string OrderIdIntento(OrdenPago orden, long intentosPrevios)
    {
        ArgumentNullException.ThrowIfNull(orden);
        return $"{orden.OrderId}-{intentosPrevios + 1}";
    }

    /// <summary>El identificador base de un intento generado por <see cref="OrderIdIntento"/>.</summary>
    public static string? OrderIdBase(string orderId)
    {
        var separador = orderId.LastIndexOf('-');
        if (separador <= 0)
        {
            return null;
        }
        var intento = orderId.AsSpan(separador + 1);
        return intento.Length > 0 && intento[0] is >= '1' and <= '9' && long.TryParse(
            intento, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)
            ? orderId[..separador]
            : null;
    }
}

/// <summary>Un cargo de la orden, para mostrarlo.</summary>
public sealed record CargoResumen(string OpenpayId, MetodoPago Metodo, EstadoCargo Estado, Dinero Monto, string? Referencia, string? UrlComprobante, DateTimeOffset CreadoEn, int? ErrorCode = null);

/// <summary>Un cargo ya registrado, tal como lo tenemos (no como lo cuenta el webhook).</summary>
public sealed record PagoRegistrado(PagoId Id, OrdenPagoId OrdenId, EstadoCargo Estado);

/// <summary>Datos del listado del comercio necesarios para vincular un cargo con su orden local.</summary>
public sealed record CargoListado(string OrderId, MetodoPago Metodo, DateTimeOffset CreadoEn, CargoPasarela Cargo);

/// <summary>Renglón de la bandeja del webhook. Sin cuerpo: puede traer nombre y correo del cliente.</summary>
public sealed record EventoWebhook(WebhookId Id, string Tipo, string OpenpayId, DateTimeOffset RecibidoEn, DateTimeOffset? ProcesadoEn, string? Error);

/// <summary>Cargo que requiere revisión (RF-PAG-07). El motivo lo calcula <c>pagos.v_discrepancia</c>.</summary>
public sealed record Discrepancia(PagoId PagoId, string OpenpayId, string Folio, string Metodo, Dinero Monto, Dinero MontoOrden, DateTimeOffset? CompletadoEn, string Motivo, string? Propuesta, UsuarioId? PropuestaPor, bool RequiereConfirmarDevolucion);

/// <summary>Recibo oficial tal como está guardado, para consultarlo o cancelarlo. Sin datos personales.</summary>
public sealed record ReciboOficialGuardado(
    long ReciboId, long? DocumentoEmitidoId, string Folio, string FolioTramite, Dinero Monto, DateTimeOffset EmitidoEn,
    DateTimeOffset? CanceladoEn, string? MotivoCancelacion, string? CancelacionPedida, UsuarioId? PedidaPor)
{
    public bool Cancelado => CanceladoEn is not null;
}

/// <summary>
/// El Gestor pide cancelar un recibo oficial con justificación y el Director, que debe ser otra persona, decide
/// (ERS §14.1, RF-PAG-07).
/// Cancelar solo marca el recibo y su documento firmado: no regresa el trámite, no cancela la cédula, no toca
/// el pago ni reembolsa.
/// </summary>
public static class CancelacionRecibo
{
    public const int MinimoMotivo = 5;

    /// <summary>El motivo sin espacios de sobra, o <see cref="Validacion"/> si no alcanza el mínimo.</summary>
    public static string Justificacion(string? motivo)
    {
        var m = (motivo ?? "").Trim();
        return m.EnumerateRunes().Count() < MinimoMotivo
            ? throw new Validacion("motivo", $"Explica por qué se cancela (mínimo {MinimoMotivo} caracteres)")
            : m;
    }

    /// <summary>Un recibo ya cancelado no se vuelve a cancelar.</summary>
    public static void ExigirVigente(ReciboOficialGuardado recibo)
    {
        ArgumentNullException.ThrowIfNull(recibo);
        if (recibo.Cancelado)
        {
            throw new Conflicto("El recibo ya está cancelado");
        }
    }

    /// <summary>Pedir: el recibo sigue vigente y nadie lo ha pedido.</summary>
    public static void ExigirSinPedir(ReciboOficialGuardado recibo)
    {
        ExigirVigente(recibo);
        if (recibo.CancelacionPedida is not null)
        {
            throw new Conflicto("Ya hay una solicitud de cancelación de este recibo");
        }
    }

    /// <summary>Decidir: hay una solicitud y es de otra persona.</summary>
    public static string ExigirPedida(ReciboOficialGuardado recibo, UsuarioId quien)
    {
        ExigirVigente(recibo);
        if (recibo.CancelacionPedida is not { } motivo)
        {
            throw new Conflicto("Nadie ha pedido cancelar este recibo");
        }
        return recibo.PedidaPor == quien ? throw new SeparacionFunciones("no puedes autorizar lo que tú pediste") : motivo;
    }
}

/// <summary>Lo que hizo una corrida de la conciliación diaria.</summary>
public sealed record CorridaConciliacion(int OrdenesExpiradas, int CargosPorConsultar);

/// <summary>Lo que lleva el recibo oficial de un cargo completado (RF-PAG-06), ya leído de la BD.</summary>
public sealed record DatosRecibo
{
    public required TramiteId TramiteId { get; init; }
    public required string TramiteFolio { get; init; }
    public required TipoTramite TipoTramite { get; init; }
    public PredioId? PredioId { get; init; }
    public string? Clave { get; init; }
    public string? Direccion { get; init; }
    public required string Contribuyente { get; init; }
    public string? Curp { get; init; }

    public required IReadOnlyList<ConceptoRecibo> Conceptos { get; init; }

    public required Dinero Total { get; init; }
    public required MetodoPago Metodo { get; init; }
    public required string OpenpayId { get; init; }
    public string? Autorizacion { get; init; }
    public required string OrderId { get; init; }
    public required DateTimeOffset PagadoEn { get; init; }
}

public sealed record ConceptoRecibo(string Descripcion, string Clave, Dinero Importe, DesglosePredial? DesglosePredial);

/// <summary>Recibo ya emitido, para mostrarlo y descargarlo.</summary>
public sealed record ReciboEmitido(string Folio, Guid Uuid, string PdfLlave, bool Cancelado);

/// <summary>Openpay en sandbox (RF-PAG-02..05). Nombres de estado iguales a los de Openpay.</summary>
public interface IPasarelaPago
{
    Task<CargoPasarela> CrearCargo(SolicitudCargo solicitud, CancellationToken ct = default);

    /// <summary>La verdad sobre un cargo: se consulta SIEMPRE antes de creerle a un webhook.</summary>
    Task<CargoPasarela> ConsultarCargo(string openpayId, CancellationToken ct = default);

    Task<CargoListado?> BuscarCargoPorOrden(string orderId, CancellationToken ct = default);

    /// <summary>Cargos del comercio por fecha de creación, en días de la Ciudad de México.</summary>
    Task<IReadOnlyList<CargoListado>> ListarCargos(DateOnly desde, DateOnly hasta, CancellationToken ct = default);

    /// <summary>Devuelve completo un cargo con tarjeta. Openpay no devuelve SPEI ni tienda.</summary>
    Task<CargoPasarela> Devolver(string openpayId, CancellationToken ct = default);
}
