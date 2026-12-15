using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Api.Trabajos;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Pagos;

// DTOs (portado de dominio/pagos/modelo.rs).

/// <summary>Renglón de la bandeja, sin los datos auxiliares de auditoría del cargo.</summary>
public sealed record EventoBandeja(long Id, string Tipo, string OpenpayId, DateTimeOffset RecibidoEn, DateTimeOffset? ProcesadoEn, string? Error);

public sealed record PaginaWebhooks(IReadOnlyList<EventoBandeja> Elementos, long Total);

public sealed record ConceptoPago(string Descripcion, Dinero Monto,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DesglosePredialPago? DesglosePredial = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dinero? PrecioPorLote = null);

/// <summary>Detalle del saldo predial guardado en la orden, en pesos con dos decimales.</summary>
public sealed record DesglosePredialPago(string ImporteBase, string Recargos, string Descuentos, string AbonosAnteriores)
{
    internal static DesglosePredialPago De(DesglosePredial d)
    {
        static string Pesos(decimal importe) => importe.ToString("F2", CultureInfo.InvariantCulture);
        return new(Pesos(d.ImporteBase), Pesos(d.Recargos), Pesos(d.Descuentos), Pesos(d.AbonosAnteriores));
    }
}

/// <param name="Estado"><c>pendiente</c>, <c>pagada</c>, <c>expirada</c> o <c>cancelada</c>.</param>
public sealed record OrdenTramite(string Estado, DateTimeOffset FechaLimite);

public sealed record CargoTramite(string OpenpayId, string Metodo, string Estado, Dinero Monto, string? Referencia, string? UrlComprobante, DateTimeOffset CreadoEn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MotivoRechazo);

public sealed record CargoHistorico(Dinero Monto, string Metodo, string Estado, DateTimeOffset? CompletadoEn, string? Devolucion);

public sealed record ReciboTramite(string Folio, Guid Uuid, bool Cancelado);

public sealed record ConfirmacionPago(string Metodo, Dinero Monto, DateTimeOffset? CompletadoEn, ReciboTramite? Recibo);

public sealed record ReciboDelTramiteDto(string Folio, DateTimeOffset EmitidoEn, string Estado, string TipoRecibo, bool PdfDisponible);

/// <summary>Cuánto cuesta el trámite y cómo van sus intentos de pago.</summary>
/// <param name="Explicacion">Por qué se cobra la diferencia de un alta: el terreno medido es más grande que la escritura (#490).</param>
public sealed record PagoTramite(bool Exento, Dinero Monto, IReadOnlyList<ConceptoPago> Conceptos, OrdenTramite? Orden, IReadOnlyList<CargoTramite> Cargos, ReciboTramite? Recibo, string? Explicacion,
    Dinero Subtotal, IReadOnlyList<ImpuestoPago> Impuestos, IReadOnlyList<CargoHistorico> Historial,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool VerificacionPendiente,
    [property: JsonPropertyName("url_3ds"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Url3ds,
    ConfirmacionPago? Confirmacion)
{
    public static PagoTramite De(EstadoPago e, string? url3ds = null)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(
            e.Exento,
            e.Monto,
            [.. e.Conceptos.Select(c => new ConceptoPago(c.Descripcion, c.Monto,
                c.DesglosePredial is { } d ? DesglosePredialPago.De(d) : null, c.PrecioPorLote))],
            e.Orden is { } o ? new OrdenTramite(o.Estado.Texto(), o.FechaLimite) : null,
            [.. e.Cargos.Select(c => new CargoTramite(c.OpenpayId, c.Metodo.Texto(), c.Estado.Texto(), c.Monto, c.Referencia, c.UrlComprobante, c.CreadoEn,
                MotivoCargo(c.Metodo, c.Estado, c.ErrorCode)))],
            e.Recibo is { } r ? new ReciboTramite(r.Folio, r.Uuid, r.Cancelado) : null,
            e.Explicacion,
            e.Monto, // El catálogo actual no agrega impuestos al importe de los conceptos.
            e.Exento ? [] : ImpuestoPago.DelTramite(e.Tipo),
            e.Historial,
            e.VerificacionPendiente,
            url3ds,
            e.Confirmacion);
    }

    internal static string? MotivoCargo(MetodoPago metodo, EstadoCargo estado, int? errorCode) =>
        metodo == MetodoPago.Tarjeta && estado == EstadoCargo.Failed ? RechazoTarjeta.Mensaje(errorCode) : null;
}

/// <summary>Cómo se quiere pagar. Con tarjeta van el token de Openpay.js y el <c>device_session_id</c>.</summary>
/// <param name="Metodo"><c>card</c>, <c>bank_account</c> (SPEI) o <c>store</c> (tienda).</param>
public sealed record SolicitudPago(string Metodo, string? SourceId, string? DeviceSessionId);

public sealed record SolicitudReferenciaPago(string Metodo, Correo Correo);

public sealed record CargoCreado(
    string OpenpayId,
    string Metodo,
    string Estado,
    Dinero Monto,
    string? Referencia,
    string? UrlComprobante,
    // snake_case daría "url3ds"; el contrato (y el front, para 3D Secure) usa "url_3ds".
    [property: JsonPropertyName("url_3ds")] string? Url3ds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? MotivoRechazo);

public sealed record DiscrepanciaPago(long PagoId, string OpenpayId, string Folio, string Metodo, Dinero Monto, Dinero MontoOrden, DateTimeOffset? CompletadoEn, string Motivo, string? Propuesta, bool RequiereConfirmarDevolucion);

/// <param name="Cancelaciones">Folios de recibos con una cancelación pedida, en espera del Director.</param>
public sealed record ReporteConciliacion(
    IReadOnlyList<DiscrepanciaPago> Discrepancias, IReadOnlyList<string> Cancelaciones, long CargosAbiertos, DateTimeOffset? Siguiente,
    IReadOnlyList<IntentoEnRevision> IntentosEnRevision);

public sealed record CorridaConciliacionDto(int OrdenesExpiradas, int CargosPorConsultar);

/// <param name="Nota">Qué se propone o por qué se decide así (mínimo 5 caracteres). Queda en la bitácora.</param>
public sealed record PropuestaDiscrepancia(string Nota);

/// <param name="Acepta"><c>false</c> devuelve la propuesta al Gestor.</param>
/// <param name="Nota">Por qué (mínimo 5 caracteres). Queda en la bitácora.</param>
public sealed record ResolucionDiscrepancia(bool Acepta, string Nota, bool ConfirmaDevolucion = false);

/// <summary>Recibo oficial: qué ampara y si sigue vigente. Sin datos personales.</summary>
/// <param name="Estado"><c>vigente</c> o <c>cancelado</c>.</param>
/// <param name="CancelacionPedida">Justificación del Gestor mientras el Director decide.</param>
public sealed record ReciboOficial(
    string Folio, string FolioTramite, Dinero Monto, DateTimeOffset EmitidoEn, string Estado, DateTimeOffset? CanceladoEn, string? MotivoCancelacion, string? CancelacionPedida)
{
    public static ReciboOficial De(ReciboOficialGuardado r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Folio, r.FolioTramite, r.Monto, r.EmitidoEn, r.Cancelado ? "cancelado" : "vigente", r.CanceladoEn, r.MotivoCancelacion, r.CancelacionPedida);
    }
}

/// <param name="Motivo">Por qué se cancela (obligatorio, mínimo 5 caracteres). Queda en la bitácora.</param>
public sealed record SolicitudCancelacionRecibo(string Motivo);

/// <param name="Autoriza"><c>false</c> rechaza la solicitud; el recibo sigue vigente.</param>
/// <param name="Motivo">Por qué (mínimo 5 caracteres). Queda en la bitácora.</param>
public sealed record DecisionCancelacionRecibo(bool Autoriza, string Motivo);

/// <summary>Campos del webhook que se usan para recibir y encaminar la notificación.</summary>
public sealed record EventoOpenpay(
    [property: System.Text.Json.Serialization.JsonPropertyName("type")] string Tipo,
    string? VerificationCode,
    TransaccionOpenpay? Transaction);

public sealed record TransaccionOpenpay(string Id);

/// <summary>Datos opcionales declarados por el webhook. Solo se conservan para auditoría.</summary>
internal readonly record struct DatosCargoWebhook(string? Estado, decimal? Importe, string? OrdenId)
{
    public static DatosCargoWebhook Leer(JsonElement evento)
    {
        if (!evento.TryGetProperty("transaction", out var cargo) || cargo.ValueKind != JsonValueKind.Object)
        {
            return default;
        }

        var estado = LeerTexto(cargo, "status");
        var orden = LeerTexto(cargo, "order_id");
        return new DatosCargoWebhook(
            estado is not null && EnumBd.TryParse<EstadoCargo>(estado, out var reconocido) ? reconocido.Texto() : null,
            cargo.TryGetProperty("amount", out var monto) && monto.ValueKind == JsonValueKind.Number
                && monto.TryGetDecimal(out var importe) && importe >= 0 ? importe : null,
            orden is { Length: > 0 and <= 100 } && orden.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ? orden : null);
    }

    private static string? LeerTexto(JsonElement objeto, string campo) =>
        objeto.TryGetProperty(campo, out var valor) && valor.ValueKind == JsonValueKind.String ? valor.GetString() : null;
}

public sealed record ConsultaPagina([property: FromQuery(Name = "pagina")] int? Pagina, [property: FromQuery(Name = "por_pagina")] int? PorPagina);

/// <summary>Pagos en línea, webhook de Openpay y conciliación (RF-PAG). Portado de dominio/pagos/mod.rs.</summary>
public sealed partial class PagosModulo : IModulo
{
    private const string Pagar = "pago:pagar:propios";
    private const string GenerarReferenciaPermiso = "pago:referencia:todos";
    private const string ConciliarPermiso = "pago:conciliar:todos";
    private const string ProponerPermiso = "pago:proponer:todos";
    private const string ResolverPermiso = "pago:resolver:todos";
    private const string CancelarReciboPermiso = "recibo:cancelar:todos";
    private const string PedirCancelacionPermiso = "recibo:pedir_cancelacion:todos";
    private static readonly string[] VerPago = [Pagar, "tramite:ver:todos", ConciliarPermiso];

    public static void Registrar(IServiceCollection servicios)
    {
        // Openpay sandbox si hay llaves; si no, el doble (pruebas y local sin llaves). Program.cs la resuelve al
        // arrancar para que su línea en el log salga de inmediato.
        servicios.AddSingleton(sp => ElegirPasarela.Desde(
            n => sp.GetRequiredService<IConfiguration>()[n],
            sp.GetRequiredService<ILoggerFactory>(),
            sp.GetRequiredService<IHostEnvironment>().EnvironmentName));
        servicios.AddSingleton<ServicioPagos>();
        servicios.AddSingleton<IManejadorTrabajo, ManejadorConsultarCargo>();
        servicios.AddSingleton<IManejadorTrabajo, ManejadorConciliar>();
        servicios.AddSingleton<IManejadorTrabajo, Tramites.ManejadorDevolverCargo>();
        servicios.AddSingleton<IManejadorTrabajo, Predios.ManejadorRefrescarAdeudos>();
        servicios.AddSingleton<IManejadorTrabajo, ManejadorAvisarReciboCancelado>();
        servicios.AddSingleton<IManejadorTrabajo, ManejadorAvisarDevolucion>();
        if (LlaveLocal.DesdeEntorno() is not null)
        {
            servicios.AddSingleton<EmisorRecibos>();
            servicios.AddSingleton<IManejadorTrabajo, ManejadorEmitirRecibo>();
        }
    }

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("pagos");
        g.MapPost("/openpay/webhook", Webhook).WithName("webhook_openpay")
            .WithSummary("Webhook de Openpay (RF-PAG-05). Público, autenticado con HTTP Basic.")
            .Accepts<EventoOpenpay>("application/json")
            .Produces(200).ProducesProblem(401).ProducesProblem(422);
        g.MapGet("/webhooks", ListarWebhooks).WithName("listar_webhooks")
            .WithSummary("Bandeja del webhook, más recientes primero. Sin el cuerpo del evento.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("/tramites/{folio}/recibo", ReciboPdf).WithName("recibo_tramite")
            .WithSummary("PDF del recibo oficial firmado del trámite.")
            .Produces(200, contentType: "application/pdf").ProducesProblem(401).ProducesProblem(404);
        g.MapGet("/tramites/{folio}/recibos", RecibosDelTramite).WithName("recibos_tramite")
            .WithSummary("Lista los recibos oficiales del trámite, incluidos los cancelados.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapGet("/tramites/{folio}/recibos/{folioRecibo}/pdf", ReciboIndividualPdf).WithName("recibo_tramite_por_folio")
            .WithSummary("Descarga el PDF original del recibo oficial identificado por su folio dentro del trámite.")
            .Produces(200, contentType: "application/pdf").ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapGet("/tramites/{folio}/orden-pago", OrdenPdf).WithName("orden_pago_tramite")
            .WithSummary("PDF de la orden de pago vigente (RF-PAG-01).")
            .Produces(200, contentType: "application/pdf").ProducesProblem(401).ProducesProblem(404).ProducesProblem(409);
        g.MapGet("/tramites/{folio}/pago", PagoDelTramite).WithName("pago_tramite")
            .WithSummary("Cuánto cuesta el trámite y cómo van sus intentos de pago.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
        g.MapPost("/tramites/{folio}/pagos", PagarTramite).WithName("pagar_tramite")
            .WithSummary("Paga un trámite «por pagar» con tarjeta (3D Secure), SPEI o tienda. Exige Idempotency-Key.")
            .AddEndpointFilter(ResponderResultadoDesconocido)
            .Produces<CargoCreado>(201).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422).ProducesProblem(503);
        g.MapPost("/tramites/{folio}/referencias-pago", GenerarReferencia).WithName("generar_referencia_pago")
            .WithSummary("Genera o reutiliza una referencia SPEI o de tienda para un expediente sin cuenta.")
            .WithDescription("Requiere pago:referencia:todos, rol Gestor, acceso al caso e Idempotency-Key. El correo se usa en el cargo de Openpay.")
            .AddEndpointFilter(ResponderResultadoDesconocido)
            .Produces<CargoCreado>(201).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422).ProducesProblem(503);
        g.MapPost("/tramites/{folio}/pagos/verificar-intento", VerificarIntento).WithName("verificar_intento_pago")
            .WithSummary("Consulta en Openpay el resultado de un intento de pago del solicitante.")
            .AddEndpointFilter(ResponderResultadoDesconocido)
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(503);
        g.MapPost("/tramites/{folio}/pagos/{openpay_id}/verificar", VerificarPago).WithName("verificar_pago")
            .WithSummary("«Ya pagué»: con tarjeta re-consulta el cargo a Openpay; un SPEI o pago en tienda abierto lo da por pagado (sandbox).")
            .AddEndpointFilter(ResponderResultadoDesconocido)
            .ProducesProblem(401).ProducesProblem(404).ProducesProblem(503);
        g.MapGet("/pagos/conciliacion", Reporte).WithName("reporte_conciliacion")
            .WithSummary("Cobros completados que no cuadran, cargos abiertos y la siguiente corrida.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/pagos/conciliacion", ConciliarAhora).WithName("conciliar_ahora")
            .WithSummary("Corre la conciliación diaria ahora.")
            .Produces<CorridaConciliacionDto>(200).ProducesProblem(401).ProducesProblem(403).ProducesProblem(503);
        g.MapPost("/pagos/{pago_id:long}/resolucion", Resolver).WithName("resolver_discrepancia")
            .WithSummary("El Director decide una discrepancia con la propuesta del Gestor: la acepta o la devuelve. Permiso `pago:resolver:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/pagos/{pago_id:long}/propuesta", Proponer).WithName("proponer_resolucion")
            .WithSummary("El Gestor propone cómo resolver una discrepancia. Permiso `pago:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(422);
        g.MapPost("/recibos-oficiales/{folio}/solicitud-cancelacion", PedirCancelacion).WithName("pedir_cancelacion_recibo")
            .WithSummary("El Gestor pide cancelar un recibo con justificación. Permiso `recibo:pedir_cancelacion:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/recibos-oficiales/{folio}", ReciboOficialPorFolio).WithName("recibo_oficial")
            .WithSummary("Recibo oficial por su folio, para revisarlo antes de pedir o autorizar su cancelación.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPost("/recibos-oficiales/{folio}/cancelar", CancelarRecibo).WithName("cancelar_recibo")
            .WithSummary("El Director autoriza o rechaza la cancelación que pidió el Gestor. Al autorizar se cancelan el recibo y su documento firmado; no cambia el trámite, la cédula ni el pago. Permiso `recibo:cancelar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    /// <summary>Exige el primer permiso de la lista que pase (o el primero, para el mensaje).</summary>
    private static void ExigirAlguno(Sesion s, string[] permisos)
    {
        foreach (var p in permisos)
        {
            try
            {
                s.Exigir(p);
                return;
            }
            catch (Prohibido)
            {
            }
        }
        s.Exigir(permisos[0]);
    }

    private static bool EsIdOpenpay(string? id) => id is not null && Openpay.EsIdentificador(id);

    /// <summary>
    /// Basic Auth antes que el cuerpo: sin credenciales no se lee nada. <c>verification</c> registra el código;
    /// eventos con <c>transaction.id</c> van a la bandeja y se encola la re-consulta; el cuerpo NUNCA cambia estados.
    /// </summary>
    private static async Task<IResult> Webhook(HttpContext http, Configuracion config, ServicioPagos pagos, Anonimo anonimo, CancellationToken ct)
    {
        if (config.WebhookOpenpay is not { } credenciales || !credenciales.Aceptan(http.Request.Headers.Authorization.ToString()))
        {
            // Se responde aquí (no con excepción): el manejador de errores borra los encabezados y se perdería WWW-Authenticate.
            http.Response.Headers.WWWAuthenticate = "Basic realm=\"openpay\"";
            await Problemas.Escribir(http, Problemas.De(new NoAutenticado()));
            return Results.Empty;
        }
        EventoOpenpay evento;
        DatosCargoWebhook datos;
        try
        {
            using var lector = new StreamReader(http.Request.Body);
            using var json = JsonDocument.Parse(await lector.ReadToEndAsync(ct));
            evento = json.RootElement.Deserialize<EventoOpenpay>(Json.Opciones) ?? throw new JsonException();
            if (evento.Tipo is null)
            {
                throw new JsonException();
            }
            datos = DatosCargoWebhook.Leer(json.RootElement);
        }
        catch (JsonException)
        {
            throw new Validacion("type", "No es un evento de Openpay");
        }
        if (evento.Tipo == ServicioPagos.Verificacion)
        {
            var codigo = EsIdOpenpay(evento.VerificationCode) ? evento.VerificationCode! : throw new Validacion("verification_code", "Falta el código de verificación");
            await pagos.RecibirVerificacion(anonimo.Ctx, codigo, ct);
            return Results.Ok();
        }
        if (evento.Transaction is not { } transaccion)
        {
            return Results.Ok(); // sin transacción (payouts, etc.): se ignora
        }
        if (!EsIdOpenpay(transaccion.Id) || evento.Tipo.Length > 64)
        {
            throw new Validacion("transaction.id", "Identificador de cargo inválido");
        }
        await pagos.RecibirEvento(anonimo.Ctx, evento.Tipo, transaccion.Id, datos, ct);
        return Results.Ok();
    }

    private static async Task<Ok<PaginaWebhooks>> ListarWebhooks([AsParameters] ConsultaPagina c, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir("webhook:leer:todos");
        var (elementos, total) = await pagos.ListarWebhooks(s.Ctx, Pagina.Nueva(c.Pagina, c.PorPagina), ct);
        return TypedResults.Ok(new PaginaWebhooks(
            [.. elementos.Select(e => new EventoBandeja(e.Id.Valor, e.Tipo, e.OpenpayId, e.RecibidoEn, e.ProcesadoEn, e.Error))], total));
    }

    private static async Task<IResult> ReciboPdf(string folio, Sesion s, ServicioPagos pagos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, VerPago);
        var (recibo, pdf) = await pagos.PdfRecibo(s.Ctx, folio, ct);
        return ResponderReciboPdf(recibo, pdf, res);
    }

    private static async Task<Ok<IReadOnlyList<ReciboDelTramiteDto>>> RecibosDelTramite(string folio, Sesion s, ServicioPagos pagos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, VerPago);
        var recibos = await pagos.RecibosDelTramite(s.Ctx, folio, ct);
        res.Headers.CacheControl = "private, no-store";
        return TypedResults.Ok(recibos);
    }

    private static async Task<IResult> ReciboIndividualPdf(string folio, string folioRecibo, Sesion s, ServicioPagos pagos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, VerPago);
        var (recibo, pdf) = await pagos.PdfRecibo(s.Ctx, folio, folioRecibo, ct);
        return ResponderReciboPdf(recibo, pdf, res);
    }

    private static IResult ResponderReciboPdf(string recibo, byte[] pdf, HttpResponse res)
    {
        res.Headers.ContentDisposition = $"inline; filename=\"{recibo}.pdf\"";
        res.Headers.CacheControl = "private, no-store";
        return Results.Bytes(pdf, "application/pdf");
    }

    private static async Task<IResult> OrdenPdf(string folio, Sesion s, ServicioPagos pagos, HttpResponse res, CancellationToken ct)
    {
        ExigirAlguno(s, VerPago);
        var (folioOp, pdf) = await pagos.PdfOrden(s.Ctx, folio, ct);
        res.Headers.ContentDisposition = $"inline; filename=\"{folioOp}.pdf\"";
        res.Headers.CacheControl = "private, no-store";
        return Results.Bytes(pdf, "application/pdf");
    }

    private static async Task<Ok<PagoTramite>> PagoDelTramite(string folio, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        ExigirAlguno(s, VerPago);
        return TypedResults.Ok(PagoTramite.De(await pagos.Estado(s.Ctx, folio, ct)));
    }

    private static async Task<IResult> PagarTramite(string folio, SolicitudPago p, Sesion s, ClaveIdempotencia clave, Pg pg, ServicioPagos pagos, Configuracion config, CancellationToken ct)
    {
        s.Exigir(Pagar);
        return await Idempotencia.UnaVez(pg, s.Ctx, clave, $"POST /tramites/{folio}/pagos", p, async () =>
        {
            MetodoCargo metodo = p.Metodo switch
            {
                "card" => new MetodoCargo.Tarjeta(
                    string.IsNullOrEmpty(p.SourceId) ? throw new Validacion("source_id", "Falta el dato de Openpay.js") : p.SourceId,
                    string.IsNullOrEmpty(p.DeviceSessionId) ? throw new Validacion("device_session_id", "Falta el dato de Openpay.js") : p.DeviceSessionId,
                    $"{config.UrlPublica}/mis-tramites/{folio}/pago"),
                "bank_account" => new MetodoCargo.Spei(),
                // La fecha la fija el servicio con la de la orden.
                "store" => new MetodoCargo.Tienda(DateTimeOffset.MinValue),
                _ => throw new Validacion("metodo", "card, bank_account o store"),
            };
            var (cargo, tipo) = await pagos.Pagar(s.Ctx, folio, metodo, ct);
            return (201, RespuestaCargo(cargo, tipo));
        }, ct);
    }

    private static async Task<IResult> GenerarReferencia(
        string folio, SolicitudReferenciaPago p, Sesion s, ClaveIdempotencia clave, Pg pg, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir(GenerarReferenciaPermiso);
        return await Idempotencia.UnaVez(pg, s.Ctx, clave, $"POST /tramites/{folio}/referencias-pago", p, async () =>
        {
            MetodoCargo metodo = p.Metodo switch
            {
                "bank_account" => new MetodoCargo.Spei(),
                "store" => new MetodoCargo.Tienda(DateTimeOffset.MinValue),
                _ => throw new Validacion("metodo", "Elige SPEI o tienda"),
            };
            var (cargo, tipo) = await pagos.GenerarReferencia(s.Ctx, folio, metodo, p.Correo, ct);
            return (201, RespuestaCargo(cargo, tipo));
        }, ct);
    }

    private static CargoCreado RespuestaCargo(CargoPasarela cargo, MetodoPago tipo) =>
        new(cargo.OpenpayId, tipo.Texto(), cargo.Estado.Texto(), cargo.Monto, cargo.Referencia, cargo.UrlComprobante,
            tipo == MetodoPago.Tarjeta ? ServicioPagos.UrlAutenticacion(cargo) : null,
            PagoTramite.MotivoCargo(tipo, cargo.Estado, cargo.ErrorCode));

    private static async ValueTask<object?> ResponderResultadoDesconocido(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        try
        {
            return await next(invocation);
        }
        catch (ResultadoCargoDesconocido)
        {
            var problema = new Problema("resultado-pago-desconocido", "El servicio de pagos no está disponible", 503, ServicioPagos.ResultadoPendiente);
            return TypedResults.Json(problema, contentType: Problemas.ContentType, statusCode: problema.Status);
        }
        catch (CargoNoEnviado)
        {
            var problema = new Problema("cargo-no-enviado", "El servicio de pagos no está disponible", 503,
                "El cargo no se envió. Intenta de nuevo cuando el servicio esté disponible.");
            return TypedResults.Json(problema, contentType: Problemas.ContentType, statusCode: problema.Status);
        }
        catch (IntentoCargoPendiente)
        {
            var problema = new Problema("intento-pago-pendiente", "Hay un intento de pago por verificar", 409, ServicioPagos.ResultadoPendiente);
            return TypedResults.Json(problema, contentType: Problemas.ContentType, statusCode: problema.Status);
        }
    }

    private static async Task<Ok<PagoTramite>> VerificarIntento(string folio, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir(Pagar);
        var url = await pagos.VerificarIntento(s.Ctx, folio, ct);
        return TypedResults.Ok(PagoTramite.De(await pagos.Estado(s.Ctx, folio, ct), url));
    }

    private static async Task<Ok<PagoTramite>> VerificarPago(string folio, [FromRoute(Name = "openpay_id")] string openpayId,
        [FromQuery(Name = "retorno_3ds")] bool? retorno3ds, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        ExigirAlguno(s, VerPago);
        var url = await pagos.VerificarPago(s.Ctx, folio, openpayId, retorno3ds == true, ct);
        return TypedResults.Ok(PagoTramite.De(await pagos.Estado(s.Ctx, folio, ct), url));
    }

    private static async Task<Ok<ReporteConciliacion>> Reporte(Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir(ConciliarPermiso);
        var r = await pagos.Reporte(s.Ctx, ct);
        return TypedResults.Ok(new ReporteConciliacion(
            [.. r.Discrepancias.Select(d => new DiscrepanciaPago(d.PagoId.Valor, d.OpenpayId, d.Folio, d.Metodo, d.Monto, d.MontoOrden, d.CompletadoEn, d.Motivo, d.Propuesta, d.RequiereConfirmarDevolucion))],
            r.Cancelaciones,
            r.CargosAbiertos,
            r.Siguiente,
            r.IntentosEnRevision));
    }

    private static readonly Problema ConciliacionNoDisponible = new(
        "no-disponible",
        "No se pudo completar la conciliación con Openpay; la conciliación automática de las 03:00 lo reintentará. Si el problema persiste, revisa la configuración de la pasarela.",
        StatusCodes.Status503ServiceUnavailable);

    private static async Task<IResult> ConciliarAhora(Sesion s, ServicioPagos pagos, ILogger<PagosModulo> log, CancellationToken ct)
    {
        s.Exigir(ConciliarPermiso);
        try
        {
            var r = await pagos.ConciliacionDiaria(s.Ctx, comoSistema: false, ct);
            return TypedResults.Ok(new CorridaConciliacionDto(r.OrdenesExpiradas, r.CargosPorConsultar));
        }
        catch (ErrorOpenpay e)
        {
            LogConciliacionErrorOpenpay(log, e.HttpCode, e.ErrorCode, e.Categoria, e.RequestId, e);
            return TypedResults.Json(ConciliacionNoDisponible, contentType: Problemas.ContentType, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (HttpRequestException e)
        {
            LogConciliacionErrorConexion(log, e);
            return TypedResults.Json(ConciliacionNoDisponible, contentType: Problemas.ContentType, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            LogConciliacionTimeout(log, e);
            return TypedResults.Json(ConciliacionNoDisponible, contentType: Problemas.ContentType, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "conciliación manual falló por error de Openpay {HttpCode}/{ErrorCode} ({Categoria}, request_id={RequestId})")]
    private static partial void LogConciliacionErrorOpenpay(ILogger log, int httpCode, int errorCode, string categoria, string? requestId, Exception e);

    [LoggerMessage(Level = LogLevel.Error, Message = "conciliación manual falló por error de conexión o HTTP con Openpay")]
    private static partial void LogConciliacionErrorConexion(ILogger log, Exception e);

    [LoggerMessage(Level = LogLevel.Error, Message = "conciliación manual falló por timeout al consultar Openpay")]
    private static partial void LogConciliacionTimeout(ILogger log, Exception e);

    private static async Task<Ok<ReciboOficial>> ReciboOficialPorFolio(string folio, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        ExigirAlguno(s, [PedirCancelacionPermiso, CancelarReciboPermiso]);
        return TypedResults.Ok(ReciboOficial.De(await pagos.ReciboOficial(s.Ctx, folio, ct)));
    }

    private static async Task<Ok<ReciboOficial>> CancelarRecibo(string folio, DecisionCancelacionRecibo c, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.ExigirReciente(CancelarReciboPermiso);
        return TypedResults.Ok(ReciboOficial.De(await pagos.CancelarRecibo(s.Ctx, folio, c.Autoriza, c.Motivo, ct)));
    }

    private static async Task<Ok<ReciboOficial>> PedirCancelacion(string folio, SolicitudCancelacionRecibo c, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir(PedirCancelacionPermiso);
        return TypedResults.Ok(ReciboOficial.De(await pagos.PedirCancelacion(s.Ctx, folio, c.Motivo, ct)));
    }

    private static async Task<NoContent> Proponer([FromRoute(Name = "pago_id")] long pagoId, PropuestaDiscrepancia p, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir(ProponerPermiso);
        await pagos.ProponerResolucion(s.Ctx, new PagoId(pagoId), p.Nota, ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> Resolver([FromRoute(Name = "pago_id")] long pagoId, ResolucionDiscrepancia r, Sesion s, ServicioPagos pagos, CancellationToken ct)
    {
        s.Exigir(ResolverPermiso);
        await pagos.ResolverDiscrepancia(s.Ctx, new PagoId(pagoId), r.Acepta, r.Nota, r.ConfirmaDevolucion, ct);
        return TypedResults.NoContent();
    }
}
