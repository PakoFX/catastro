using System.Security.Cryptography;
using Catastro.Api.Infra;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>Casos de uso de trámites (portado de dominio/tramites/servicio.rs). Cada uno en una transacción con RLS.</summary>
public static class ServicioTramites
{
    private static Conflicto CambioMientras() => new("El trámite cambió mientras tanto; vuelve a cargarlo");

    /// <summary>
    /// RF-TRA-01/02/04: cédula o no adeudo sobre un predio que el actor ve (RLS), a nombre del titular
    /// principal, con fecha límite a 15 días hábiles.
    /// </summary>
    public static async Task<DetalleTramite> Solicitar<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, TipoTramite tipo, Guid predio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        if (!tipo.SeSolicitaEnLinea())
        {
            throw new Validacion("tipo", "En línea solo se solicita cédula catastral o constancia de no adeudo");
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        var p = await tx.PredioParaTramite(predio, ct) ?? throw new NoEncontrado("predio");
        if (await tx.TramiteAbierto(p.PredioId, tipo, ct) is { } folioAbierto)
        {
            throw new Conflicto($"Ya hay un trámite abierto para este predio: {folioAbierto}");
        }
        if (tipo == TipoTramite.NoAdeudo && await tx.TieneAdeudoPredial(p.PredioId, ct))
        {
            throw new Conflicto("El predio tiene adeudo de predial; ponte al corriente antes de pedir la constancia");
        }
        var hoy = reloj.Hoy();
        // 15 hábiles caben de sobra en 45 naturales aunque caiga Semana Santa.
        var inhabiles = await tx.DiasInhabiles(hoy, hoy.AddDays(45), ct);
        var (_, folio) = await tx.CrearTramite(
            new NuevoTramite(tipo, actor.UsuarioId, p.TitularId, [p.PredioId], DiasHabiles.Sumar(hoy, DiasHabiles.PlazoTramite, inhabiles)), ct);
        var detalle = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return detalle;
    }

    /// <summary>Mis trámites (solicitante) o la bandeja (personal): RLS decide cuáles.</summary>
    public static async Task<Pagina<ResumenTramite>> Listar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, FiltroTramites filtro, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var pagina = await tx.ListarTramites(filtro, ct);
        await tx.Confirmar(ct);
        return pagina;
    }

    public static async Task<DetalleTramite> Detalle<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>El solicitante cancela mientras siga en «recibido» (ERS §8.1).</summary>
    public static async Task<DetalleTramite> Cancelar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        var cambio = t.Transicionar(EventoTramite.Cancelar, actor, null);
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    // -----------------------------------------------------------------
    // Expediente (RF-DOC-01/02/05)
    // -----------------------------------------------------------------

    /// <summary>Antes de subir nada: es el solicitante, el trámite admite documentos y pide ese tipo.</summary>
    private static async Task<Tramite> ValidarSubida<TTx>(TTx tx, Actor actor, string folio, string clave, CancellationToken ct)
        where TTx : IRepoTramites, IRepoDocumentos
    {
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.SolicitanteId != actor.UsuarioId)
        {
            throw new Prohibido("solo quien solicitó el trámite sube documentos");
        }
        if (t.Estado is not (EstadoTramite.Recibido or EstadoTramite.Observaciones))
        {
            throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; ya no recibe documentos");
        }
        var (requisitos, vigentes) = await tx.Expediente(folio, ct);
        Documentos.PuedeSubir(requisitos, vigentes, clave);
        return t;
    }

    /// <summary>
    /// El solicitante sube un documento. El archivo va al almacenamiento con la transacción cerrada; si la
    /// segunda transacción falla, queda un objeto huérfano. Con todo lo obligatorio entregado, el trámite
    /// pasa a revisión.
    /// </summary>
    /// <summary>
    /// DIO-6: cuánto espera la limpieza de una carga antes de revisar si el documento quedó registrado. De sobra para
    /// una subida normal; si la API se cae a la mitad, el archivo huérfano se borra después.
    /// </summary>
    public static readonly TimeSpan PlazoCarga = TimeSpan.FromMinutes(15);

    public static async Task<DetalleTramite> SubirDocumento<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, string folio, string clave, byte[] datos, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoAperturaMovimientos, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(archivos);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(datos);
        var actor = ctx.ExigirActor();
        clave = (clave ?? "").Trim().ToUpperInvariant();
        var mime = Documentos.TipoArchivo(datos);
        var sha256 = SHA256.HashData(datos);
        var llave = $"tramites/{folio}/{Guid.CreateVersion7()}.{Documentos.Extension(mime)}";

        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            await ValidarSubida(tx, actor, folio, clave, ct);
            // DIO-6: la intención de carga queda registrada antes de subir el archivo. Si la carga no termina
            // (falla la segunda validación, el INSERT o se cae la API), el worker borra el archivo que nadie registró.
            await tx.Encolar(new LimpiarCarga(llave), DateTimeOffset.UtcNow.Add(PlazoCarga), ct);
            await tx.Confirmar(ct);
        }

        try
        {
            await archivos.Guardar(llave, mime, datos, ct);
            return await RegistrarDocumento(almacen, ctx, actor, folio, clave, llave, sha256, mime, datos.Length, ct);
        }
        catch
        {
            // Lo de inmediato; si esto también falla, queda el trabajo de limpieza.
            await BorrarSinFallar(archivos, llave);
            throw;
        }
    }

    private static async Task BorrarSinFallar(IArchivos archivos, string llave)
    {
        try
        {
            await archivos.Borrar(llave, CancellationToken.None);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // El trabajo limpiar_carga lo vuelve a intentar.
        }
    }

    private static async Task<DetalleTramite> RegistrarDocumento<TTx>(
        IAlmacen<TTx> almacen, Contexto ctx, Actor actor, string folio, string clave, string llave, byte[] sha256, string mime, int bytes, CancellationToken ct)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoAperturaMovimientos
    {
        await using var tx2 = await almacen.Iniciar(ctx, ct);
        var t = await ValidarSubida(tx2, actor, folio, clave, ct);
        // Sin validadores automáticos todavía (RF-DOC-03): el sistema lo manda a revisión manual.
        var validando = Documentos.Aplicar(EstadoDocumento.Pendiente, new EventoDocumento.TomarValidacion(), null);
        var estado = Documentos.Aplicar(validando.Estado, new EventoDocumento.EnviarARevision(), null).Estado;
        await tx2.RegistrarDocumento(new NuevoDocumento(t.Id, estado, clave, llave, sha256, mime, bytes), ct);
        var (requisitos, vigentes) = await tx2.Expediente(folio, ct);
        if (Documentos.Situacion(requisitos, vigentes).Completo && !await tx2.FaltaAceptar(t.Id, ct))
        {
            var cambio = t.Estado == EstadoTramite.Recibido
                ? t.Transicionar(EventoTramite.DocumentosCompletos, null, null)
                : t.Transicionar(EventoTramite.Corregir, actor, null);
            if (!await tx2.GuardarEstadoTramite(t, cambio, ct))
            {
                throw CambioMientras();
            }
            if (t.Estado == EstadoTramite.EnRevision && await tx2.EsDeOficio(t.Id, ct))
            {
                // RF-MOV-10: sin cobro ni revisión de otro Gestor; el Director ve el documento al autorizar el plano.
                await tx2.AbrirOrdenTrabajo(t.Id, t.Tipo, actor.UsuarioId, ct);
                var abierto = await tx2.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
                if (!await tx2.GuardarEstadoTramite(abierto, abierto.Transicionar(EventoTramite.AbrirExento, null, null), ct))
                {
                    throw CambioMientras();
                }
            }
        }
        var d = await tx2.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx2.Confirmar(ct);
        return d;
    }

    /// <summary>
    /// Ventanilla aprueba o rechaza un documento (RF-DOC-05). Al revisar el último, el trámite pasa solo:
    /// todo aprobado → por pagar (o por autorizar si es exento o es un movimiento); algo rechazado → observaciones.
    /// </summary>
    public static async Task<DetalleTramite> RevisarDocumento<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, string folio, DocumentoId documento, EventoDocumento evento, string? titularDocumento = null, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoAperturaMovimientos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Estado != EstadoTramite.EnRevision)
        {
            throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; no hay documentos por revisar");
        }
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie revisa su propio trámite");
        }
        await ServicioCasos.LlevarDocumento(tx, t, actor, ct);
        var doc = await tx.DocumentoParaActualizar(t.Id, documento, ct) ?? throw new NoEncontrado("documento");
        var cambioDoc = Documentos.Aplicar(doc.Estado, evento, actor);
        // RF-DOC-06: el documento de propiedad solo se aprueba si nombra al titular del trámite.
        if (evento is EventoDocumento.AprobarManual
            && await tx.DatosCotejo(t.Id, doc.Id, ct) is { } cotejo
            && CotejoTitular.SePide(t.Tipo, cotejo.Clave)
            && CotejoTitular.Motivo(titularDocumento, cotejo.Titular) is { } noCoincide)
        {
            throw new Validacion("titular_documento", noCoincide);
        }
        await tx.GuardarEstadoDocumento(doc.Id, cambioDoc, ct);

        var (requisitos, vigentes) = await tx.Expediente(folio, ct);
        var s = Documentos.Situacion(requisitos, vigentes);
        CambioEstado? cambio = null;
        switch (s.Dictamen)
        {
            // Baja (gratis) y movimientos exentos: directo a la orden de trabajo.
            case true when t.Tipo == TipoTramite.Baja || (Cobro.SeProponen(t.Tipo) && await tx.TramiteExento(t.Id, ct)):
                await tx.AbrirOrdenTrabajo(t.Id, t.Tipo, actor.UsuarioId, ct);
                cambio = t.Transicionar(EventoTramite.AprobarExento, actor, null);
                break;
            // RF-COB-01: con el expediente completo falta que el Gestor proponga los cobros; nadie traza sin pago.
            case true when Cobro.SeProponen(t.Tipo):
                break;
            // RF-MOV-11: solo hasta aquí el cambio bloquea el predio; se paga con la tarifa vigente.
            case true when t.Tipo == TipoTramite.CambioPropietario:
                if (await tx.MotivoNoCambio(t.Id, ct) is { } no)
                {
                    throw new Conflicto(no);
                }
                if (await tx.TramiteExento(t.Id, ct))
                {
                    // Exento: no hay pago que esperar; el plazo de oposición corre desde hoy.
                    var hoy = reloj.Hoy();
                    var inhabiles = await tx.DiasInhabiles(hoy, hoy.AddDays(45), ct);
                    await tx.AbrirOrdenTrabajo(t.Id, t.Tipo, actor.UsuarioId, ct);
                    await tx.AbrirOposicion(t.Id, DiasHabiles.Sumar(hoy, DiasHabiles.PlazoOposicion, inhabiles), ct);
                    cambio = t.Transicionar(EventoTramite.AprobarExento, actor, null);
                    break;
                }
                cambio = t.Transicionar(EventoTramite.AprobarExpediente, actor, null);
                break;
            // BPMN G7: la cédula exenta se queda en revisión hasta que el Gestor captura y la envía a firma.
            case true when t.Tipo == TipoTramite.Cedula && await tx.TramiteExento(t.Id, ct):
                break;
            // RF-TRA-02: antes de abrir el pago (o pasar a firma si es exento), comprobar que no deba en los últimos 30 bimestres.
            case true when t.Tipo == TipoTramite.NoAdeudo && await tx.TramiteTieneAdeudo(t.Id, ct):
                throw new Conflicto("El predio tiene adeudo de predial; ponte al corriente antes de continuar");
            // D2: lo ya pagado que el Director regresó a corregir vuelve a firma sin otro cobro.
            case true when await tx.YaPagado(t.Id, ct):
                cambio = t.Transicionar(EventoTramite.AprobarPagado, actor, null);
                break;
            // RF-PAG-08: exento (municipal, ejido, institución) → directo a firma, sin orden de pago.
            case true:
                var aprobar = await tx.TramiteExento(t.Id, ct) ? EventoTramite.AprobarExento : EventoTramite.AprobarExpediente;
                cambio = t.Transicionar(aprobar, actor, null);
                break;
            case false:
                cambio = t.Transicionar(EventoTramite.Observar, actor, s.Observaciones);
                break;
            default:
                break;
        }
        if (cambio is not null && !await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>RF-DOC-07: revisiones manuales del expediente, si quien pide ve el trámite (RLS).</summary>
    public static async Task<IReadOnlyList<DocumentoRevision>> HistorialRevisiones<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var revisiones = await tx.HistorialRevisiones(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return revisiones;
    }

    /// <summary>El archivo de un documento, si quien pide ve el trámite (RLS).</summary>
    public static async Task<(byte[] Datos, string Mime)> ArchivoDocumento<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, string folio, DocumentoId documento, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(archivos);
        (string Llave, string Mime) archivo;
        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            archivo = await tx.ArchivoDocumento(folio, documento, ct) ?? throw new NoEncontrado("documento");
            await tx.Confirmar(ct);
        }
        return (await archivos.Leer(archivo.Llave, ct), archivo.Mime);
    }

    // -----------------------------------------------------------------
    // Firma del Director (RF-TRA-07/09). La emisión del PDF la hace el worker.
    // -----------------------------------------------------------------

    /// <summary>
    /// RF-TRA-07/09: el Director firma un trámite «por autorizar» (pagado o exento, con expediente aprobado).
    /// Necesita llave de firma vigente; la constancia, además, que el predio no deba nada. Encola la emisión.
    /// </summary>
    public static async Task<DetalleTramite> Firmar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoEmision, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Tipo is not (TipoTramite.Cedula or TipoTramite.NoAdeudo))
        {
            throw new Conflicto("Este trámite se autoriza desde su orden de trabajo");
        }
        var cambio = t.Transicionar(EventoTramite.Firmar, actor, null);
        if (!await tx.TieneLlave(actor.UsuarioId, ct))
        {
            throw new Conflicto("No tienes una llave de firma vigente; pídela al administrador");
        }
        var datos = await tx.DatosEmision(t.Id, ct) ?? throw new NoEncontrado("predio del trámite");
        if (datos.Clave is null)
        {
            throw new Conflicto("El predio aún no tiene clave catastral; no se puede emitir");
        }
        if (t.Tipo == TipoTramite.NoAdeudo && (!datos.SinAdeudo || await tx.TieneAdeudoPredial(datos.PredioId, ct)))
        {
            throw new Conflicto("El predio tiene adeudo de predial; no procede la constancia");
        }
        if (t.Tipo == TipoTramite.Cedula && !await tx.TieneCaptura(t.Id, ct))
        {
            throw new Conflicto("La cédula no tiene captura; devuélvela al Gestor");
        }
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        if (t.Tipo == TipoTramite.Cedula)
        {
            await tx.AplicarCaptura(t.Id, ct);
        }
        await tx.Encolar(new EmitirDocumento(t.Id), null, ct);
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>
    /// El Director regresa el trámite con motivo (BPMN D2): la cédula vuelve al Gestor para corregir la captura
    /// (a «pagado», o a «en revisión» si es exenta); la constancia, a observaciones para que la corrija el solicitante.
    /// </summary>
    public static async Task<DetalleTramite> Regresar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, string motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Tipo is not (TipoTramite.Cedula or TipoTramite.NoAdeudo))
        {
            throw new Conflicto("Este trámite se regresa desde su orden de trabajo");
        }
        var evento = t.Tipo != TipoTramite.Cedula ? EventoTramite.Regresar
            : await tx.YaPagado(t.Id, ct) ? EventoTramite.DevolverAlGestor
            : EventoTramite.DevolverAlGestorExento;
        var cambio = t.Transicionar(evento, actor, motivo);
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>
    /// Por qué la cédula aún no se puede enviar a firma; <c>null</c> si ya se puede (BPMN G7): con captura y pagada,
    /// o exenta con el expediente aprobado.
    /// </summary>
    public static async Task<string?> PorQueNoSeEnvia<TTx>(TTx tx, Tramite t, CancellationToken ct = default)
        where TTx : IRepoTramites, IRepoEmision, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(t);
        if (t.Tipo != TipoTramite.Cedula)
        {
            return "Solo la cédula se envía a firma desde la captura";
        }
        if (t.Estado == EstadoTramite.EnRevision)
        {
            var (requisitos, vigentes) = await tx.Expediente(t.Folio, ct);
            if (Documentos.Situacion(requisitos, vigentes).Dictamen != true || !await tx.TramiteExento(t.Id, ct))
            {
                return "La cédula se envía a firma cuando está pagada, o exenta con el expediente aprobado";
            }
        }
        else if (t.Estado != EstadoTramite.Pagado)
        {
            return $"El trámite está en «{t.Estado.Texto()}»; no se envía a firma";
        }
        return await tx.TieneCaptura(t.Id, ct) ? null : "Primero guarda la captura de la cédula";
    }

    /// <summary>BPMN G7: el Gestor que lleva la cédula revisa su captura y la envía a la firma del Director.</summary>
    public static async Task<DetalleTramite> EnviarAFirma<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoEmision, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (await PorQueNoSeEnvia(tx, t, ct) is { } no)
        {
            throw new Conflicto(no);
        }
        await ServicioCasos.Llevar(tx, t, actor, ct);
        var cambio = t.Transicionar(EventoTramite.EnviarAFirma, actor, null);
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>El documento emitido de un trámite visible (RLS), si ya existe.</summary>
    public static async Task<DocumentoTramite?> Documento<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoEmision
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        var d = await tx.DocumentoDelTramite(t.Id, ct);
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>El PDF del documento emitido: (folio, bytes).</summary>
    public static async Task<(string Folio, byte[] Pdf)> PdfDocumento<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoEmision
    {
        ArgumentNullException.ThrowIfNull(archivos);
        var d = await Documento(almacen, ctx, folio, ct) ?? throw new NoEncontrado("documento emitido");
        return (d.Folio, await archivos.Leer(d.PdfLlave, ct));
    }

    /// <summary>
    /// RF-TRA-03: el PDF del acuse de recibo: (folio, bytes). RLS decide quién ve el trámite: un trámite ajeno
    /// es 404, igual que si no existiera; mientras el worker no lo emite, también 404.
    /// </summary>
    public static async Task<(string Folio, byte[] Pdf)> PdfAcuse<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoAcuses
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(archivos);
        AcuseTramite? a;
        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
            a = await tx.AcuseDelTramite(t.Id, ct);
            await tx.Confirmar(ct);
        }
        return a is null ? throw new NoEncontrado("acuse") : (a.Folio, await archivos.Leer(a.PdfLlave, ct));
    }
}
