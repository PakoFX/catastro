using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Npgsql;

namespace Catastro.Api.Dominio.Pagos;

/// <summary>Qué hizo la conciliación con un cargo.</summary>
public abstract record Conciliacion
{
    internal string? Url3ds { get; init; }

    /// <summary>No hay <c>pagos.pago</c> con ese <c>openpay_id</c>: evento cerrado con error, sin reintento.</summary>
    public sealed record PagoDesconocido : Conciliacion;

    /// <summary>Openpay confirma el mismo estado que ya teníamos (evento repetido).</summary>
    public sealed record SinCambio : Conciliacion;

    /// <summary>El pago avanzó al estado que confirmó Openpay.</summary>
    public sealed record Avanzo(EstadoCargo Estado) : Conciliacion;

    /// <summary>Openpay reporta un estado anterior o incompatible: el pago no retrocede.</summary>
    public sealed record Ignorado : Conciliacion;
}

/// <summary>Cuánto se paga y qué intentos lleva.</summary>
/// <param name="Explicacion">Por qué se cobra la diferencia de un alta (#490).</param>
public sealed record EstadoPago(bool Exento, IReadOnlyList<Concepto> Conceptos, Dinero Monto, OrdenPago? Orden, IReadOnlyList<CargoResumen> Cargos, ReciboEmitido? Recibo, TipoTramite Tipo, IReadOnlyList<CargoHistorico> Historial, string? Explicacion = null, bool VerificacionPendiente = false, ConfirmacionPago? Confirmacion = null);

public sealed record IntentoEnRevision(string Folio, string OrderId, string Metodo);
public sealed record ReporteConciliacionPagos(IReadOnlyList<Discrepancia> Discrepancias, IReadOnlyList<string> Cancelaciones, long CargosAbiertos, DateTimeOffset? Siguiente, IReadOnlyList<IntentoEnRevision> IntentosEnRevision);

/// <summary>
/// Pagos (portado de dominio/pagos/servicio.rs). El webhook no trae firma: su cuerpo solo dice "algo pasó con el
/// cargo X". Se guarda en la bandeja (idempotente), se encola <c>consultar_cargo</c> en la MISMA transacción y se
/// responde 200. El worker re-consulta el cargo a Openpay y solo entonces avanza el pago (nunca retrocede).
/// </summary>
public sealed class ServicioPagos(Pg pg, PgSistema sistema, IPasarelaPago pasarela, IReloj reloj, IArchivos archivos, Typst typst, Configuracion config)
{
    /// <summary>Tipo con el que se guarda el ping de registro del webhook.</summary>
    public const string Verificacion = "verification";

    /// <summary>Horas que vive una orden (y la ficha de tienda).</summary>
    public const int VigenciaOrdenHoras = 72;

    /// <summary>Ventana usada por predial al consultar cargos anteriores al registro de intentos.</summary>
    public const int MinutosTarjetaEnCurso = 10;

    private const string PagoDesconocido = "pago desconocido";
    internal const string ResultadoPendiente = "No se pudo confirmar el resultado del pago. Verifica el intento antes de volver a pagar.";
    internal const string PredialPendiente = "Ya hay un pago por verificar para el adeudo seleccionado.";

    /// <summary>Guarda el evento y, si es nuevo, encola la re-consulta. <c>true</c> si era nuevo.</summary>
    internal async Task<bool> RecibirEvento(Contexto ctx, string tipo, string openpayId, DatosCargoWebhook datos, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var nuevo = await tx.RegistrarWebhook(tipo, openpayId, datos, ct);
        if (nuevo)
        {
            await tx.Encolar(new ConsultarCargo(openpayId), null, ct);
        }
        await tx.Confirmar(ct);
        return nuevo;
    }

    /// <summary>Ping de registro: el código queda en la bandeja (ya procesado) para copiarlo al panel de Openpay.</summary>
    public async Task RecibirVerificacion(Contexto ctx, string codigo, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        if (await tx.RegistrarWebhook(Verificacion, codigo, default, ct))
        {
            await tx.CerrarWebhooks(codigo, null, ct);
        }
        await tx.Confirmar(ct);
    }

    public async Task<(IReadOnlyList<EventoWebhook> Elementos, long Total)> ListarWebhooks(Contexto ctx, Pagina pagina, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var r = await tx.ListarWebhooks(pagina, ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>
    /// RF-PAG-05: re-consulta el cargo y aplica lo que diga Openpay. Fallas de red o de BD lanzan y el worker
    /// reintenta con backoff. Corre como sistema.
    /// </summary>
    public Task<Conciliacion> ConciliarCargo(Contexto ctx, string openpayId, CancellationToken ct) =>
        Conciliar(ctx, openpayId, avisado: null, ct);

    /// <summary>Con <paramref name="avisado"/>, se aplica ese cargo en lugar de consultarlo a Openpay.</summary>
    private async Task<Conciliacion> Conciliar(Contexto ctx, string openpayId, CargoPasarela? avisado, CancellationToken ct)
    {
        // Antes de llamar a Openpay: un id que no es nuestro (p. ej. el evento de prueba del panel) se cierra ya.
        PagoRegistrado previo;
        await using (var tx = await sistema.Iniciar(ctx, ct))
        {
            if (await tx.BuscarPago(openpayId, bloquear: false, ct) is not { } registrado)
            {
                await tx.CerrarWebhooks(openpayId, PagoDesconocido, ct);
                await tx.Confirmar(ct);
                return new Conciliacion.PagoDesconocido();
            }
            previo = registrado;
            await tx.Confirmar(ct);
        }

        var cargo = avisado ?? await pasarela.ConsultarCargo(openpayId, ct);
        if (cargo.OpenpayId != openpayId)
        {
            throw new InvalidOperationException("Openpay respondió con un identificador de cargo distinto al consultado");
        }

        await using var tx2 = await sistema.Iniciar(ctx, ct);
        // Igual que al iniciar el pago, se bloquea el trámite antes que la orden.
        var tramite = cargo.Estado == EstadoCargo.Completed && await tx2.FolioDeOrden(previo.OrdenId, ct) is { } folio
            ? await tx2.TramiteParaActualizar(folio, ct)
            : null;
        var pago = await tx2.BuscarPago(openpayId, bloquear: true, ct);
        if (pago is null)
        {
            await tx2.CerrarWebhooks(openpayId, PagoDesconocido, ct);
            await tx2.Confirmar(ct);
            return new Conciliacion.PagoDesconocido();
        }
        var resultado = await ActualizarCargo(tx2, pago, tramite, cargo, ct);
        await tx2.Confirmar(ct);
        return resultado with { Url3ds = UrlAutenticacion(cargo) };
    }

    internal static string? UrlAutenticacion(CargoPasarela cargo) =>
        cargo.Estado == EstadoCargo.ChargePending && Uri.TryCreate(cargo.Url3ds, UriKind.Absolute, out var url) &&
        url.Scheme == Uri.UriSchemeHttps && url.Host == Openpay.HostSandbox && url.UserInfo.Length == 0
            ? url.AbsoluteUri
            : null;

    private async Task<Conciliacion> ActualizarCargo(PgTx tx, PagoRegistrado pago, Tramite? tramite, CargoPasarela cargo, CancellationToken ct)
    {
        string? error = null;
        Conciliacion resultado;
        if (pago.Estado == cargo.Estado)
        {
            resultado = new Conciliacion.SinCambio();
        }
        else if (pago.Estado.PuedePasarA(cargo.Estado))
        {
            await tx.ActualizarPago(pago.Id, cargo, ct);
            if (cargo.Estado == EstadoCargo.Completed)
            {
                error = await PagarOrden(tx, pago.Id, pago.OrdenId, tramite, cargo, ct);
            }
            else if (pago.Estado == EstadoCargo.Completed && cargo.Estado == EstadoCargo.Refunded)
            {
                // #643 y #761: bloquea la orden para serializar reembolsos simultáneos de la misma orden.
                await tx.OrdenParaActualizar(pago.OrdenId, ct);
                var (predialRevertido, pagoSustituto) = await tx.AnularPorReembolso(pago.Id, ct);
                if (predialRevertido)
                {
                    await tx.Encolar(new RefrescarAdeudos(), null, ct);
                }
                if (pagoSustituto is { } sustituto)
                {
                    await tx.Encolar(new EmitirRecibo(sustituto), null, ct);
                }
                if (await tx.DevolucionManualSolicitada(pago.Id, ct))
                {
                    await tx.Encolar(new AvisarDevolucion(pago.Id), null, ct);
                }
            }
            resultado = new Conciliacion.Avanzo(cargo.Estado);
        }
        else
        {
            resultado = new Conciliacion.Ignorado();
        }
        await tx.CerrarWebhooks(cargo.OpenpayId, error, ct);
        await tx.CerrarIntentoConfirmado(cargo.OpenpayId, ct);
        return resultado;
    }

    private async Task RegistrarCargo(PgTx tx, OrdenPagoId orden, MetodoPago metodo, Tramite? tramite, CargoPasarela cargo, CancellationToken ct)
    {
        if (await tx.RegistrarCargo(orden, metodo, cargo, ct) is { } pago && cargo.Estado == EstadoCargo.Completed)
        {
            var error = await PagarOrden(tx, pago, orden, tramite, cargo, ct);
            await tx.CerrarWebhooks(cargo.OpenpayId, error, ct);
        }
    }

    /// <summary>
    /// Orden pendiente + cargo que la cubre exacto → pagada, y el trámite pasa a «pagado» y «por autorizar» en la
    /// misma transacción. Si no, el pago queda completado y el evento con el error para revisarlo en la conciliación.
    /// El recibo oficial (RF-PAG-06) se encola aquí: PDF, firma y R2 van fuera de la transacción.
    /// </summary>
    private async Task<string?> PagarOrden(PgTx tx, PagoId pago, OrdenPagoId ordenId, Tramite? t, CargoPasarela cargo, CancellationToken ct)
    {
        var orden = await tx.OrdenParaActualizar(ordenId, ct);
        if (orden is null)
        {
            return "orden de pago inexistente";
        }
        if (!orden.Cubre(cargo))
        {
            return "el monto del cargo no cubre la orden";
        }
        try
        {
            orden.Aplicar(new EventoOrden.CargoCompletado(), null);
        }
        catch (ErrorDominio e)
        {
            return e.Message;
        }
        if (t is null)
        {
            return "trámite inexistente";
        }
        if (t.Tipo == TipoTramite.Alta && t.Estado == EstadoTramite.PorAutorizar)
        {
            await tx.GuardarOrden(orden, ct);
            await tx.CancelarOtrosCargosAbiertos(ordenId, pago, ct);
            await tx.Encolar(new EmitirRecibo(pago), null, ct);
            return null;
        }
        CambioEstado c;
        try
        {
            c = t.Transicionar(EventoTramite.ConfirmarPago, null, null);
        }
        catch (ErrorDominio e)
        {
            return $"pago completado pero el trámite no avanzó: {e.Message}";
        }
        // RF-PAG-09: antes de tocar nada. Si algún bimestre ya cambió, el cargo queda completado y sale como discrepancia.
        if (t.Tipo == TipoTramite.Predial && await tx.AbonarPredial(ordenId, ct) is { } no)
        {
            return no;
        }
        await tx.GuardarOrden(orden, ct);
        await tx.CancelarOtrosCargosAbiertos(ordenId, pago, ct);
        if (!await tx.GuardarEstadoTramite(t, c, ct))
        {
            throw new Conflicto("el trámite cambió mientras tanto");
        }
        // RF-PAG-09: ya abonado arriba; el trámite termina.
        if (t.Tipo == TipoTramite.Predial)
        {
            var pagado = Siguiente(t);
            if (!await tx.GuardarEstadoTramite(pagado, pagado.Transicionar(EventoTramite.AplicarPredial, null, null), ct))
            {
                throw new Conflicto("el trámite cambió mientras tanto");
            }
            await tx.Encolar(new EmitirRecibo(pago), null, ct);
            await tx.Encolar(new RefrescarAdeudos(), null, ct);
            return null;
        }
        // Pagado y con expediente aprobado: pasa solo a la firma del Director (§8.1). La cédula no: se queda
        // pagada con el Gestor, que la captura y la envía a firma (BPMN G7). Lo que se traza tampoco (#702): espera
        // pagado hasta que el Gestor envía el trazo.
        var emitirConstancia = false;
        if (t.Tipo != TipoTramite.Cedula && !Cobro.SeProponen(t.Tipo))
        {
            var siguiente = Siguiente(t);
            // #1068: la constancia solo certifica que el predial está al corriente: se emite sola, con la firma del sistema.
            // Si al confirmarse el pago aparece un adeudo o el predio no tiene clave, la decide el Director.
            var sola = t.Tipo == TipoTramite.NoAdeudo && await SeEmiteSola(tx, t.Id, ct);
            var c2 = siguiente.Transicionar(sola ? EventoTramite.EmitirAlPagar : EventoTramite.PasarAAutorizacion, null, null);
            if (!await tx.GuardarEstadoTramite(siguiente, c2, ct))
            {
                throw new Conflicto("el trámite cambió mientras tanto");
            }
            if (sola)
            {
                // Después del recibo: el recibo manda «Recibimos tu pago» y la constancia «Tu documento está listo»;
                // encolada antes, el ciudadano recibía primero el de listo. Los segundos de espera dejan que el aviso
                // del pago (que encola el recibo al emitirse) salga antes que el de la constancia.
                emitirConstancia = true;
            }
        }
        // RF-COB-01: ya pagado, se abre la orden de trabajo (y corre el plazo de oposición en el cambio de propietario).
        if (Cobro.AntesDeLaOrden(t.Tipo) && (await tx.PropuestaCobro(t.Id, ct))?.Autor is var autor && (autor ?? t.AtendidoPor) is { } abre)
        {
            await tx.AbrirOrdenTrabajo(t.Id, t.Tipo, abre, ct);
            if (t.Tipo == TipoTramite.CambioPropietario)
            {
                await Tramites.ServicioTramites.AbrirOposicion(tx, t.Id, reloj.Hoy(), config.UrlPublica, ct);
            }
        }
        await tx.Encolar(new EmitirRecibo(pago), null, ct);
        if (emitirConstancia)
        {
            await tx.Encolar(new EmitirDocumento(t.Id), reloj.Ahora().AddSeconds(EsperaConstancia), ct);
        }
        return null;
    }

    /// <summary>Segundos que la constancia emitida sola espera al recibo, para que los correos lleguen en orden.</summary>
    private const int EsperaConstancia = 10;

    /// <summary>#1068: las mismas condiciones con que firmaba el Director: predio con clave y sin adeudo de predial.</summary>
    private static async Task<bool> SeEmiteSola(PgTx tx, TramiteId tramite, CancellationToken ct) =>
        await tx.DatosEmision(tramite, ct) is { Clave: not null, SinAdeudo: true } datos
            && !await tx.TieneAdeudoPredial(datos.PredioId, ct);

    /// <summary>El mismo trámite tras guardar un cambio: la versión avanzó.</summary>
    private static Tramite Siguiente(Tramite t) => new()
    {
        Id = t.Id,
        Folio = t.Folio,
        Tipo = t.Tipo,
        Estado = t.Estado,
        SolicitanteId = t.SolicitanteId,
        TitularId = t.TitularId,
        AtendidoPor = t.AtendidoPor,
        AutorizadoPor = t.AutorizadoPor,
        FechaLimite = t.FechaLimite,
        Version = t.Version + 1,
    };

    /// <summary>Los de la tarifa vigente, o los que autorizó el Director en los movimientos con propuesta.</summary>
    private static async Task<IReadOnlyList<Concepto>> ConceptosDe(PgTx tx, Tramite t, CancellationToken ct)
    {
        if (!Cobro.SeProponen(t.Tipo) && t.Tipo != TipoTramite.Predial)
        {
            return await tx.ConceptosVigentes(t.Tipo, ct);
        }
        var p = await tx.PropuestaCobro(t.Id, ct);
        return p is null || !CobrosAutorizados(p.Orden)
            ? throw new Conflicto("Este trámite no tiene cobros autorizados")
            : p.Conceptos;
    }

    private static bool CobrosAutorizados(OrdenPago orden) =>
        orden.Estado is not (EstadoOrdenPago.PorAutorizar or EstadoOrdenPago.Cancelada);

    private static async Task<Tramite> TramiteVisible(PgTx tx, string folio, CancellationToken ct) =>
        await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");

    public async Task<EstadoPago> Estado(Contexto ctx, string folio, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await TramiteVisible(tx, folio, ct);
        var exento = await tx.TramiteExento(t.Id, ct);
        var recibo = await tx.ReciboDelTramite(t.Id, ct);
        var historial = await tx.HistorialDePagos(t.Id, ct);
        if (t.Estado == EstadoTramite.Rechazado)
        {
            await tx.Confirmar(ct);
            return new EstadoPago(exento, [], Dinero.Nuevo(0), null, [], recibo, t.Tipo, historial);
        }
        var orden = await tx.OrdenDelTramite(t.Id, ct);
        if (orden is not null && (Cobro.SeProponen(t.Tipo) || t.Tipo == TipoTramite.Predial) && !CobrosAutorizados(orden))
        {
            throw new Conflicto("Este trámite no tiene cobros autorizados");
        }
        var conceptos = orden is null ? await ConceptosDe(tx, t, ct) : await tx.ConceptosDeOrden(orden.Id, ct);
        var cargos = orden is null ? [] : await tx.Cargos(orden.Id, ct);
        var confirmacion = orden is { Estado: EstadoOrdenPago.Pagada } ? await tx.ConfirmacionDeOrden(orden, ct) : null;
        var explicacion = orden is not null && t.Tipo == TipoTramite.Alta ? RevisionCobro.Explicacion(await tx.DiferenciaDelAlta(t.Id, ct)) : null;
        var intento = await tx.IntentoAbierto(t.Id, ct);
        await tx.Confirmar(ct);
        return new EstadoPago(exento, conceptos, orden?.Monto ?? Cobro.MontoOrden(conceptos), orden, cargos, recibo, t.Tipo, historial, explicacion,
            intento is not null && (intento.Estado != "pendiente" || !cargos.Any(c => c.OpenpayId == intento.OpenpayId)), confirmacion);
    }

    /// <summary>PDF del recibo oficial del trámite (lo ve quien ve el trámite): (folio, bytes).</summary>
    public Task<(string Folio, byte[] Pdf)> PdfRecibo(Contexto ctx, string folio, CancellationToken ct) =>
        PdfRecibo(ctx, folio, null, ct);

    public async Task<(string Folio, byte[] Pdf)> PdfRecibo(Contexto ctx, string folio, string? folioRecibo, CancellationToken ct)
    {
        ReciboEmitido recibo;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var t = await tx.TramiteParaConsultar(folio, ct) ?? throw new NoEncontrado("trámite");
            recibo = await tx.ReciboDelTramite(t.Id, folioRecibo, ct) ?? throw new NoEncontrado("recibo");
            await tx.Confirmar(ct);
        }
        try
        {
            return (recibo.Folio, await archivos.Leer(recibo.PdfLlave, ct));
        }
        catch (FileNotFoundException)
        {
            throw new NoEncontrado("PDF del recibo");
        }
    }

    public async Task<IReadOnlyList<ReciboDelTramiteDto>> RecibosDelTramite(Contexto ctx, string folio, CancellationToken ct)
    {
        IEnumerable<PgTx.FilaReciboDelTramite> recibos;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var t = await tx.TramiteParaConsultar(folio, ct) ?? throw new NoEncontrado("trámite");
            recibos = await tx.RecibosDelTramite(t.Id, ct);
            await tx.Confirmar(ct);
        }

        var lista = new List<ReciboDelTramiteDto>();
        foreach (var recibo in recibos)
        {
            lista.Add(new ReciboDelTramiteDto(recibo.Folio, new DateTimeOffset(recibo.EmitidoEn, TimeSpan.Zero),
                recibo.Cancelado ? "cancelado" : "vigente", recibo.TipoRecibo, await archivos.Existe(recibo.PdfStorageKey, ct)));
        }
        return lista;
    }

    /// <summary>
    /// PDF de la orden de pago vigente (RF-PAG-01): (folio OP, bytes). No se firma ni se guarda: no es comprobante.
    /// La referencia de tienda y la CLABE salen del último intento de cada uno.
    /// </summary>
    public async Task<(string Folio, byte[] Pdf)> PdfOrden(Contexto ctx, string folio, CancellationToken ct)
    {
        var (folioOp, datos) = await DatosOrdenPdf(ctx, folio, ct);
        return (folioOp, await typst.OrdenPago(datos, ct));
    }

    internal async Task<(string Folio, JsonObject Datos)> DatosOrdenPdf(Contexto ctx, string folio, CancellationToken ct)
    {
        var ahora = reloj.Ahora();
        Tramite t;
        OrdenPago orden;
        IReadOnlyList<CargoResumen> cargos;
        IReadOnlyList<Concepto> conceptos;
        (string Contribuyente, string? Curp, string? Clave) persona;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            t = await TramiteVisible(tx, folio, ct);
            orden = await tx.OrdenDelTramite(t.Id, ct) is { Estado: EstadoOrdenPago.Pendiente } o
                ? o
                : throw new NoEncontrado("orden de pago pendiente");
            if (orden.FechaLimite < ahora)
            {
                throw new Conflicto(t.SolicitanteId is null
                    ? "La orden venció; genera una nueva desde la bandeja"
                    : "La orden venció; genera una nueva desde la página de pago");
            }
            cargos = await tx.Cargos(orden.Id, ct);
            conceptos = await tx.ConceptosDeOrden(orden.Id, ct);
            persona = await tx.ContribuyenteDelTramite(t.Id, ct);
            await tx.Confirmar(ct);
        }
        string Referencia(MetodoPago m) => cargos
            .Where(c => c.Metodo == m && c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending
                && c.Referencia is not null)
            .OrderByDescending(c => c.CreadoEn)
            .FirstOrDefault()?.Referencia ?? (t.SolicitanteId is null ? "Sin referencia" : "Genérala en la página de pago");
        static DateTimeOffset Local(DateTimeOffset f) => f.ToOffset(Tramites.EmisorDocumentos.HoraLocal);
        var numero = new string([.. t.Folio.Where(char.IsAsciiDigit)]);
        var ejercicio = Local(ahora).ToString("yyyy", CultureInfo.InvariantCulture);
        var folioOp = t.Folio.StartsWith("CAT-", StringComparison.Ordinal) ? "OP-" + t.Folio[4..] : t.Folio;
        // Línea de captura = municipio + ejercicio + consecutivo del trámite; sin dígito de control bancario.
        var cola = numero[Math.Max(0, numero.Length - 8)..].PadLeft(8, '0');
        var datos = new JsonObject
        {
            ["folio"] = folioOp,
            ["ejercicio"] = ejercicio,
            ["linea"] = $"0401 {ejercicio} {cola[..4]} {cola[4..]}",
            ["emision"] = Local(ahora).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            ["limite"] = Local(orden.FechaLimite).ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
            ["tramite"] = t.Folio,
            ["conceptos"] = new JsonArray([.. conceptos.Select(c => (JsonNode)new JsonObject
            {
                ["descripcion"] = c.Descripcion,
                ["importe"] = c.Monto.ToString(),
                ["desglose_predial"] = c.DesglosePredial is { } d ? DatosPdf.Objeto(DesglosePredialPago.De(d)) : null,
            })]),
            ["contribuyente"] = persona.Contribuyente,
            ["curp"] = persona.Curp ?? "—",
            ["clave"] = persona.Clave ?? "—",
            ["total"] = orden.Monto.ToString(),
            ["subtotal"] = orden.Monto.ToString(),
            ["impuestos"] = ImpuestoPago.ParaPdf(t.Tipo),
            ["paynet"] = Referencia(MetodoPago.Tienda),
            ["clabe"] = Referencia(MetodoPago.Spei),
            ["url_pago"] = t.SolicitanteId is null ? null : $"{config.UrlPublica.TrimEnd('/')}/mis-tramites/{t.Folio}/pago",
            ["sin_cuenta"] = t.SolicitanteId is null,
        };
        return (folioOp, datos);
    }

    /// <summary>
    /// El solicitante paga un trámite «por pagar». La orden se crea (o reusa) con la transacción abierta; Openpay
    /// se llama con ella cerrada; el cargo se registra después.
    /// </summary>
    public Task<(CargoPasarela Cargo, MetodoPago Metodo)> Pagar(Contexto ctx, string folio, MetodoCargo metodo, CancellationToken ct) =>
        CrearCargoTramite(ctx, folio, metodo, null, ct);

    public Task<(CargoPasarela Cargo, MetodoPago Metodo)> GenerarReferencia(
        Contexto ctx, string folio, MetodoCargo metodo, Correo correo, CancellationToken ct) =>
        CrearCargoTramite(ctx, folio, metodo, correo, ct);

    private async Task<(CargoPasarela Cargo, MetodoPago Metodo)> CrearCargoTramite(
        Contexto ctx, string folio, MetodoCargo metodo, Correo? correoVentanilla, CancellationToken ct) =>
        await ConCandadoCargo(folio, () => CrearCargoTramiteFormado(ctx, folio, metodo, correoVentanilla, ct), ct);

    private async Task<T> ConCandadoCargo<T>(string folio, Func<Task<T>> operacion, CancellationToken ct)
    {
        // #642: los cargos de un trámite se crean de uno en uno. Sin esto, dos SPEI en paralelo pasaban los dos la revisión
        // de «¿hay una referencia viva?» antes de que existiera alguna y quedaban dos CLABE vivas para la misma orden.
        // Candado de sesión en una conexión aparte: no deja ninguna transacción abierta mientras se llama a Openpay.
        await using var candado = await pg.Fuente.OpenConnectionAsync(ct);
        await using (var bloquear = new NpgsqlCommand("SELECT pg_advisory_lock(hashtext('cargo_tramite'), hashtext($1))", candado))
        {
            bloquear.Parameters.Add(new NpgsqlParameter { Value = folio });
            bloquear.CommandTimeout = 60;
            await bloquear.ExecuteNonQueryAsync(ct);
        }
        try
        {
            return await operacion();
        }
        finally
        {
            await using var soltar = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", candado);
            await soltar.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private async Task<(CargoPasarela Cargo, MetodoPago Metodo)> CrearCargoTramiteFormado(
        Contexto ctx, string folio, MetodoCargo metodo, Correo? correoVentanilla, CancellationToken ct)
    {
        var actor = ctx.ExigirActor();
        OrdenPago orden;
        ClienteCargo cliente;
        string orderId;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var predio = await tx.PredioDelPagoPredial(folio, ct);
            if (predio is { } predial)
            {
                await tx.BloquearPredial(predial, ct);
            }
            var t = await TramiteVisible(tx, folio, ct);
            if (correoVentanilla is not null)
            {
                if (actor.Rol != Rol.Gestor || metodo is not (MetodoCargo.Spei or MetodoCargo.Tienda) || t.SolicitanteId is not null)
                {
                    throw new Prohibido("solo un Gestor puede generar referencias SPEI o de tienda para expedientes sin cuenta");
                }
            }
            else if (t.SolicitanteId != actor.UsuarioId)
            {
                throw new Prohibido("solo quien solicitó el trámite lo paga en línea");
            }
            else
            {
                // #634: si ya no ve el predio, el trámite se cancela y no se cobra.
                await Tramites.ServicioTramites.ExigirAccesoAlPredio(tx, t, ct);
            }
            if (await tx.IntentoAbierto(t.Id, ct) is { } intento)
            {
                if (intento.Estado != "preparado")
                {
                    throw new IntentoCargoPendiente();
                }
                // El candado asegura que no hay un emisor activo. Un envío exige cambiar preparado a enviado.
                if (!await tx.CambiarIntento(intento.OrderId, "preparado", "no_enviado", ct))
                {
                    throw new IntentoCargoPendiente();
                }
            }
            if (await tx.TramiteExento(t.Id, ct))
            {
                throw new Conflicto("Este trámite está exento de pago (bien municipal, ejido o institución)");
            }
            if (t.Tipo == TipoTramite.NoAdeudo && await tx.TramiteTieneAdeudo(t.Id, ct))
            {
                throw new Conflicto("El predio tiene adeudo de predial; ponte al corriente antes de pagar la constancia");
            }
            var existente = await tx.OrdenDelTramite(t.Id, ct);
            // RF-MOV-08: la diferencia del alta se paga con el plano ya enviado a autorizar.
            var diferencia = t.Tipo == TipoTramite.Alta && t.Estado == EstadoTramite.PorAutorizar
                && existente?.Estado is EstadoOrdenPago.Pendiente or EstadoOrdenPago.Expirada;
            // #490: la diferencia no se renueva: vencido su plazo de 15 días hábiles, el alta vence sin devolución.
            if (diferencia && (existente!.Estado == EstadoOrdenPago.Expirada || existente.FechaLimite <= reloj.Ahora()))
            {
                throw new Conflicto($"Venció el plazo de {PlazosExpediente.PlazoDiferencia} días hábiles para pagar la diferencia");
            }
            if (t.Estado != EstadoTramite.PorPagar && !diferencia)
            {
                throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; no hay nada por pagar");
            }
            if (correoVentanilla is not null)
            {
                await Tramites.ServicioCasos.Llevar(tx, t, actor, ct);
            }
            if (existente is { Estado: EstadoOrdenPago.Pendiente } p && p.FechaLimite > reloj.Ahora())
            {
                orden = p;
            }
            else if (existente is { Estado: EstadoOrdenPago.Pagada })
            {
                throw new Conflicto("Este trámite ya está pagado");
            }
            else
            {
                if (t.Tipo == TipoTramite.Predial)
                {
                    throw new Conflicto("La orden venció; vuelve a elegir los bimestres que vas a pagar");
                }
                // Sin orden, o vencida/cancelada: una nueva con la tarifa de hoy (o con los cobros ya autorizados).
                if (existente is { Estado: EstadoOrdenPago.Pendiente } vieja)
                {
                    vieja.Aplicar(new EventoOrden.Expirar(), null);
                    await tx.GuardarOrden(vieja, ct);
                }
                var conceptos = await ConceptosDe(tx, t, ct);
                orden = await tx.CrearOrden(t.Id, conceptos, Cobro.MontoOrden(conceptos), reloj.Ahora().AddHours(VigenciaOrdenHoras), ct);
            }
            var cargos = await tx.Cargos(orden.Id, ct);
            if (predio is { } id && await tx.PredialConIntento(id, await tx.BimestresDeOrden(orden.Id, ct), folio, ct))
            {
                throw new Conflicto(PredialPendiente);
            }
            // La referencia viva del mismo método se reutiliza. Cambiar de método sí se puede: pagar una referencia es un acto
            // aparte y, si se pagan las dos, sale como discrepancia. Una tarjeta en 3D Secure se espera.
            var abiertos = cargos.Where(c => c.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending).ToList();
            if (abiertos.Any(c => c.Metodo == MetodoPago.Tarjeta))
            {
                throw new Conflicto("Ya hay un pago con tarjeta en curso; termínalo o espera unos minutos");
            }
            if (abiertos.FirstOrDefault(c => c.Metodo == metodo.Metodo && c.Referencia is not null) is { } abierto)
            {
                await tx.Confirmar(ct);
                return (new CargoPasarela(abierto.OpenpayId, abierto.Estado, abierto.Monto, abierto.Referencia, abierto.UrlComprobante), abierto.Metodo);
            }
            cliente = correoVentanilla is { } correo
                ? new ClienteCargo((await tx.ContribuyenteDelTramite(t.Id, ct)).Contribuyente, correo)
                : await tx.ClienteDe(actor.UsuarioId, ct) ?? throw new NoEncontrado("usuario");
            orderId = $"i{Guid.CreateVersion7():N}";
            await tx.PrepararIntento(orden, orderId, metodo.Metodo, ct);
            await tx.Confirmar(ct);
        }

        var final = metodo switch
        {
            MetodoCargo.Tienda => new MetodoCargo.Tienda(orden.FechaLimite),
            MetodoCargo.Spei => new MetodoCargo.Spei(orden.FechaLimite),
            _ => metodo,
        };
        var solicitud = new SolicitudCargo(orderId, orden.Monto, $"Trámite {folio}", final, cliente);
        if (!await CambiarIntento(ctx, orderId, "preparado", "enviado", ct))
        {
            throw new IntentoCargoPendiente();
        }
        CargoPasarela cargo;
        try
        {
            cargo = await pasarela.CrearCargo(solicitud, ct);
        }
        catch (CargoNoEnviado)
        {
            await CambiarIntento(ctx, orderId, "enviado", "no_enviado", CancellationToken.None);
            throw;
        }
        catch (ErrorOpenpay e) when (e.EsOrdenRepetida)
        {
            var recuperado = await RecuperarIntento(orderId, ctx.RequestId, ct);
            return recuperado is not null
                ? (recuperado.Cargo, recuperado.Metodo)
                : throw new IntentoCargoPendiente();
        }
        catch (ErrorOpenpay e) when (final is MetodoCargo.Tarjeta && RechazoTarjeta.Confirmado(e))
        {
            await CambiarIntento(ctx, orderId, "enviado", "cerrado", CancellationToken.None);
            throw new Validacion("tarjeta", RechazoTarjeta.Mensaje(e.ErrorCode));
        }
        catch (ErrorOpenpay e) when (e.HttpCode is >= 400 and < 500 && e.ErrorCode == 1001)
        {
            await CambiarIntento(ctx, orderId, "enviado", "cerrado", CancellationToken.None);
            throw new Validacion("metodo", "Los datos del pago son inválidos.");
        }
        catch (Exception e) when (FalloPasarela(e, ct))
        {
            await CambiarIntento(ctx, orderId, "enviado", "revision", CancellationToken.None);
            throw new ResultadoCargoDesconocido();
        }

        // Openpay ya respondió: se registra aunque el cliente cierre la petición.
        var persistir = CancellationToken.None;
        var completado = cargo.Estado == EstadoCargo.Completed;
        await using var tx2 = completado
            ? await sistema.Iniciar(new Contexto(null, ctx.RequestId), persistir)
            : await pg.Iniciar(ctx, persistir);
        var tramite = completado ? await tx2.TramiteParaActualizar(folio, persistir) : null;
        await RegistrarCargo(tx2, orden.Id, final.Metodo, tramite, cargo, persistir);
        await tx2.AsociarIntento(orderId, final.Metodo, cargo, persistir);
        await tx2.CerrarIntentoConfirmado(cargo.OpenpayId, persistir);
        await tx2.Confirmar(persistir);
        return (cargo, final.Metodo);
    }

    private async Task<bool> CambiarIntento(Contexto ctx, string orderId, string anterior, string nuevo, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var cambio = await tx.CambiarIntento(orderId, anterior, nuevo, ct);
        await tx.Confirmar(ct);
        return cambio;
    }

    private static bool FalloPasarela(Exception e, CancellationToken ct) =>
        e is ErrorOpenpay or NoDisponible or HttpRequestException or JsonException or InvalidOperationException
            or KeyNotFoundException or FormatException or ErrorValor
        || (e is OperationCanceledException && !ct.IsCancellationRequested);

    private async Task<CargoListado?> RecuperarIntento(string orderId, Guid requestId, CancellationToken ct)
    {
        var ctx = new Contexto(null, requestId);
        CargoListado? listado;
        try
        {
            listado = await pasarela.BuscarCargoPorOrden(orderId, ct);
        }
        catch (Exception e) when (FalloPasarela(e, ct))
        {
            await CambiarIntento(ctx, orderId, "enviado", "revision", CancellationToken.None);
            throw new ResultadoCargoDesconocido();
        }
        if (listado is null || listado.OrderId != orderId || !await AplicarCargoListado(ctx, listado, CancellationToken.None))
        {
            await CambiarIntento(ctx, orderId, "enviado", "revision", CancellationToken.None);
            return null;
        }
        return listado;
    }

    public Task<string?> VerificarIntento(Contexto ctx, string folio, CancellationToken ct) => ConCandadoCargo(folio, async () =>
    {
        IntentoCargo? intento;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var tramite = await TramiteVisible(tx, folio, ct);
            if (tramite.SolicitanteId != ctx.ExigirActor().UsuarioId)
            {
                throw new Prohibido("Solo quien solicitó el trámite puede verificar este intento.");
            }
            intento = await tx.IntentoAbierto(tramite.Id, ct);
            if (intento?.Estado == "preparado")
            {
                await tx.CambiarIntento(intento.OrderId, "preparado", "no_enviado", ct);
            }
            await tx.Confirmar(ct);
        }
        if (intento?.Estado is "enviado" or "revision")
        {
            var recuperado = await RecuperarIntento(intento.OrderId, ctx.RequestId, ct);
            return recuperado is { Metodo: MetodoPago.Tarjeta } ? UrlAutenticacion(recuperado.Cargo) : null;
        }
        else if (intento?.OpenpayId is { } id)
        {
            try
            {
                return (await Conciliar(new Contexto(null, ctx.RequestId), id, null, ct)).Url3ds;
            }
            catch (Exception e) when (FalloPasarela(e, ct))
            {
                throw new ResultadoCargoDesconocido();
            }
        }
        return null;
    }, ct);

    /// <summary>
    /// «Ya pagué». Tarjeta: re-consulta el cargo a Openpay y aplica lo que diga, igual que el webhook. SPEI o tienda
    /// todavía abiertos: el aviso del ciudadano basta y el cargo se da por completado con su monto, porque en el
    /// sandbox nadie deposita ni paga en tienda (prototipo académico, decisión del equipo). La conciliación diaria
    /// no lo regresa: un cargo completado no vuelve a «en espera» ni a cancelado.
    /// </summary>
    public async Task<string?> VerificarPago(Contexto ctx, string folio, string openpayId, bool retorno3ds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        CargoResumen cargo;
        bool esSolicitante;
        await using (var tx = await pg.Iniciar(ctx, ct))
        {
            var t = await TramiteVisible(tx, folio, ct);
            var orden = await tx.OrdenDelTramite(t.Id, ct) ?? throw new NoEncontrado("pago");
            cargo = (await tx.Cargos(orden.Id, ct)).FirstOrDefault(c => c.OpenpayId == openpayId)
                ?? throw new NoEncontrado("pago");
            esSolicitante = t.SolicitanteId == ctx.ExigirActor().UsuarioId;
            if (retorno3ds && (cargo.Metodo != MetodoPago.Tarjeta || !esSolicitante))
            {
                throw new NoEncontrado("cargo de tarjeta");
            }
            await tx.Confirmar(ct);
        }
        var avisado = cargo.Metodo is MetodoPago.Spei or MetodoPago.Tienda
            && cargo.Estado is EstadoCargo.InProgress or EstadoCargo.ChargePending
                ? new CargoPasarela(openpayId, EstadoCargo.Completed, cargo.Monto, cargo.Referencia, cargo.UrlComprobante)
                : null;
        // Quien pregunta ya probó que ve el pago; la conciliación corre como sistema.
        try
        {
            var resultado = await Conciliar(new Contexto(null, ctx.RequestId), openpayId, avisado, ct);
            return esSolicitante && cargo.Metodo == MetodoPago.Tarjeta ? resultado.Url3ds : null;
        }
        catch (Exception e) when (FalloPasarela(e, ct))
        {
            throw new ResultadoCargoDesconocido();
        }
    }

    /// <summary>
    /// RF-PAG-07: recupera cargos de Openpay antes de expirar órdenes y encolar consultas por identificador.
    /// </summary>
    public async Task<CorridaConciliacion> ConciliacionDiaria(Contexto ctx, bool comoSistema, CancellationToken ct)
    {
        var contextoSistema = new Contexto(null, ctx.RequestId);
        await using (var agenda = await sistema.Iniciar(contextoSistema, ct))
        {
            // Se agenda primero para que una caída prolongada de la pasarela no detenga las corridas diarias.
            await agenda.AgendarConciliacion(ct);
            await agenda.Confirmar(ct);
        }

        var hoy = Openpay.DiaLocal(reloj.Ahora());
        var cargos = await pasarela.ListarCargos(hoy.AddDays(-6), hoy, ct);
        foreach (var cargo in cargos.OrderBy(c => c.CreadoEn))
        {
            await AplicarCargoListado(contextoSistema, cargo, ct);
        }
        IEnumerable<IntentoCargo> intentos;
        await using (var consulta = await sistema.Iniciar(contextoSistema, ct))
        {
            intentos = await consulta.IntentosPorRecuperar(ct);
            await consulta.Confirmar(ct);
        }
        foreach (var intento in intentos)
        {
            await ConCandadoCargo(intento.Folio, async () =>
            {
                if (intento.Estado == "preparado")
                {
                    await CambiarIntento(contextoSistema, intento.OrderId, "preparado", "no_enviado", ct);
                }
                else
                {
                    try
                    {
                        await RecuperarIntento(intento.OrderId, contextoSistema.RequestId, ct);
                    }
                    catch (ResultadoCargoDesconocido)
                    {
                        // La búsqueda falló. El intento sigue registrado para otra corrida o revisión operativa.
                    }
                }
                return true;
            }, ct);
        }

        await using var tx = comoSistema ? await sistema.Iniciar(ctx, ct) : await pg.Iniciar(ctx, ct);
        var r = await tx.ConciliacionDiaria(ct);
        await tx.Confirmar(ct);
        return r;
    }

    private async Task<bool> AplicarCargoListado(Contexto ctx, CargoListado listado, CancellationToken ct)
    {
        var cargo = listado.Cargo;
        await using var tx = await sistema.Iniciar(ctx, ct);
        var intento = await tx.IntentoPorOrden(listado.OrderId, ct);
        var ordenDeCargo = intento is not null ? new OrdenPagoId(intento.OrdenPagoId) : await tx.OrdenDePasarela(listado.OrderId, ct);
        if (ordenDeCargo is not { } orden)
        {
            return false;
        }
        if (intento is not null && (intento.Estado is "preparado" or "no_enviado" ||
            intento.Metodo != listado.Metodo.Texto() ||
            (intento.OpenpayId is not null && intento.OpenpayId != cargo.OpenpayId) ||
            (await tx.OrdenParaConsultar(orden, ct))?.Monto != cargo.Monto))
        {
            return false;
        }
        // El trámite se bloquea antes del pago y de la orden, como en la confirmación normal.
        var tramite = cargo.Estado == EstadoCargo.Completed && await tx.FolioDeOrden(orden, ct) is { } folio
            ? await tx.TramiteParaActualizar(folio, ct)
            : null;
        if (await tx.BuscarPago(cargo.OpenpayId, bloquear: true, ct) is { } pago)
        {
            if (pago.OrdenId == orden)
            {
                await ActualizarCargo(tx, pago, tramite, cargo, ct);
            }
            else
            {
                return false;
            }
        }
        else
        {
            await RegistrarCargo(tx, orden, listado.Metodo, tramite, cargo, ct);
        }
        if (intento is not null)
        {
            await tx.AsociarIntento(listado.OrderId, listado.Metodo, cargo, ct);
            await tx.CerrarIntentoConfirmado(cargo.OpenpayId, ct);
        }
        await tx.Confirmar(ct);
        return true;
    }

    public async Task<ReporteConciliacionPagos> Reporte(Contexto ctx, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var discrepancias = await tx.Discrepancias(ct: ct);
        var cancelaciones = await tx.CancelacionesPedidas(ct);
        var (abiertos, siguiente) = await tx.ResumenConciliacion(ct);
        var intentos = (await tx.IntentosPorRecuperar(ct)).Where(i => i.Estado is "enviado" or "revision")
            .Select(i => new IntentoEnRevision(i.Folio, i.OrderId, i.Metodo)).ToArray();
        await tx.Confirmar(ct);
        return new ReporteConciliacionPagos(discrepancias, cancelaciones, abiertos, siguiente, intentos);
    }

    /// <summary>Recibo oficial por su folio, para revisarlo antes de cancelarlo.</summary>
    public async Task<ReciboOficialGuardado> ReciboOficial(Contexto ctx, string folio, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var recibo = await tx.ReciboOficial(folio, bloquear: false, ct) ?? throw new NoEncontrado("recibo");
        await tx.Confirmar(ct);
        return recibo;
    }

    /// <summary>El Gestor pide cancelar un recibo con justificación (RF-PAG-07). El recibo sigue vigente.</summary>
    public async Task<ReciboOficialGuardado> PedirCancelacion(Contexto ctx, string folio, string? motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var justificacion = CancelacionRecibo.Justificacion(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var recibo = await tx.ReciboOficial(folio, bloquear: true, ct) ?? throw new NoEncontrado("recibo");
        CancelacionRecibo.ExigirSinPedir(recibo);
        await tx.PedirCancelacionRecibo(recibo, actor.UsuarioId, justificacion, ct);
        var pedido = await tx.ReciboOficial(folio, bloquear: false, ct) ?? throw new NoEncontrado("recibo");
        await tx.Confirmar(ct);
        return pedido;
    }

    /// <summary>
    /// El Director decide la cancelación que pidió el Gestor (ERS §14.1, RF-PAG-07). Al autorizar, en la misma
    /// transacción se marcan el recibo, su documento firmado y la cédula o constancia vigente que se pagó con él
    /// (RF-PAG-11, #704), y se encola el aviso al solicitante (outbox). El trámite y el pago no cambian. Al rechazar,
    /// el recibo sigue vigente.
    /// </summary>
    public async Task<ReciboOficialGuardado> CancelarRecibo(Contexto ctx, string folio, bool autoriza, string? motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var decision = CancelacionRecibo.Justificacion(motivo);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var recibo = await tx.ReciboOficial(folio, bloquear: true, ct) ?? throw new NoEncontrado("recibo");
        var pedido = CancelacionRecibo.ExigirPedida(recibo, actor.UsuarioId);
        if (!autoriza)
        {
            await tx.RechazarCancelacionRecibo(recibo, decision, ct);
        }
        else if (await tx.CancelarReciboOficial(recibo, actor.UsuarioId, $"{pedido} · Autorizado: {decision}", ct))
        {
            await tx.Encolar(new AvisarReciboCancelado(recibo.ReciboId), null, ct);
        }
        else
        {
            throw new Conflicto("El recibo ya está cancelado");
        }
        var guardado = await tx.ReciboOficial(folio, bloquear: false, ct) ?? throw new NoEncontrado("recibo");
        await tx.Confirmar(ct);
        return guardado;
    }

    private static string Nota(string? nota)
    {
        var n = (nota ?? "").Trim();
        return n.EnumerateRunes().Count() < 5 ? throw new Validacion("nota", "Explica qué se hizo (mínimo 5 caracteres)") : n;
    }

    /// <summary>El Gestor propone cómo resolver una discrepancia (p. ej. devolver en el panel de Openpay).</summary>
    public async Task ProponerResolucion(Contexto ctx, PagoId pago, string? nota, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var propuesta = Nota(nota);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        if (!await tx.ProponerResolucion(pago, actor.UsuarioId, propuesta, ct))
        {
            throw new NoEncontrado("discrepancia");
        }
        await tx.Confirmar(ct);
    }

    /// <summary>El Director decide una discrepancia: acepta la propuesta de otra persona o se la devuelve al Gestor.</summary>
    public async Task ResolverDiscrepancia(Contexto ctx, PagoId pago, bool acepta, string? nota, bool confirmaDevolucion, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var decision = Nota(nota);
        var actor = ctx.ExigirActor();
        await using var tx = await pg.Iniciar(ctx, ct);
        var estado = await tx.BloquearEstadoPago(pago, ct);
        var d = (await tx.Discrepancias(pago, ct)).SingleOrDefault();
        if (d is null)
        {
            if (confirmaDevolucion && estado == "refunded" && await tx.DevolucionManualSolicitada(pago, ct))
            {
                throw new Conflicto("La devolución ya se registró");
            }
            throw new NoEncontrado("discrepancia");
        }
        if (d.Propuesta is not { } propuesta)
        {
            throw new Conflicto("El Gestor todavía no propone una solución");
        }
        if (d.PropuestaPor == actor.UsuarioId)
        {
            throw new SeparacionFunciones("no puedes decidir lo que tú propusiste");
        }
        if (acepta && d.Metodo == "card" && await tx.DevolucionSolicitada(pago, ct))
        {
            throw new Conflicto("La devolución de tarjeta sigue pendiente en Openpay");
        }
        var devolucionManual = acepta && d.RequiereConfirmarDevolucion;
        if (devolucionManual != confirmaDevolucion)
        {
            throw new Validacion("confirma_devolucion", devolucionManual
                ? "Confirma que el dinero ya fue devuelto"
                : "Esta decisión no confirma una devolución manual");
        }
        var resuelta = !acepta
            ? await tx.DevolverPropuesta(pago, ct)
            : devolucionManual
                ? await tx.ConfirmarDevolucionManual(pago, decision, ct)
                : await tx.ResolverDiscrepancia(pago, actor.UsuarioId, $"{propuesta} · {decision}", ct);
        if (!resuelta)
        {
            throw new NoEncontrado("discrepancia");
        }
        await tx.Confirmar(ct);
    }
}
