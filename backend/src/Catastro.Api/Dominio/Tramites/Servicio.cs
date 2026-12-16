using System.Security.Cryptography;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Pagos;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;

namespace Catastro.Api.Dominio.Tramites;

/// <summary>Casos de uso de trámites (portado de dominio/tramites/servicio.rs). Cada uno en una transacción con RLS.</summary>
public static class ServicioTramites
{
    private static Conflicto CambioMientras() => new("El trámite cambió mientras tanto; vuelve a cargarlo");

    /// <summary>#1135: el predio sobre el que se pide un trámite. Si aún no está a nombre de nadie, 409 con el motivo.</summary>
    public static async Task<PredioParaTramite> ExigirPredioParaTramite(this IRepoTramites tx, Guid predio, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        return await tx.ImpedimentoPredio(predio, ct) is { } impedimento
            ? throw new Conflicto(ImpedimentosPredio.Motivo(impedimento))
            : await tx.PredioParaTramite(predio, ct) ?? throw new NoEncontrado("predio");
    }

    /// <summary>
    /// RF-TRA-01/02/04: cédula o no adeudo sobre un predio que el actor ve (RLS), a nombre del titular
    /// principal, con fecha límite a 15 días hábiles.
    /// </summary>
    public static async Task<DetalleTramite> Solicitar<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, TipoTramite tipo, Guid predio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoPredios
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
        // RF-CTA-16: antes que buscar el predio, que la RLS oculta a la cuenta sin validar (sería un 404 sin motivo).
        await tx.ExigirIdentidad(actor, ct);
        var p = await tx.ExigirPredioParaTramite(predio, ct);
        await tx.BloquearPredio($"predio:{p.PredioId.Valor}", ct);
        if (await tx.TramiteAbierto(p.PredioId, tipo, ct) is { } folioAbierto)
        {
            throw new Conflicto($"Ya hay un trámite abierto para este predio: {folioAbierto}");
        }
        // #871: no se emite cédula ni constancia de un predio que se está dando de baja, fusionando o subdividiendo.
        foreach (var movimiento in TramitesExtensiones.MovimientosDelPredio)
        {
            if (await tx.TramiteAbierto(p.PredioId, movimiento, ct) is { } folioMovimiento)
            {
                throw new Conflicto($"El predio tiene {movimiento.ConArticulo()} en curso ({folioMovimiento}); espera a que termine para pedir {tipo.ConArticulo()}");
            }
        }
        if (tipo == TipoTramite.NoAdeudo && await tx.TieneAdeudoPredial(p.PredioId, ct))
        {
            throw new Conflicto("El predio tiene adeudo de predial; ponte al corriente antes de pedir la constancia");
        }
        var hoy = reloj.Hoy();
        var limite = await tx.Vencimiento(hoy, DiasHabiles.PlazoTramite, ct);
        var (_, folio) = await tx.CrearTramite(new NuevoTramite(tipo, actor.UsuarioId, p.TitularId, [p.PredioId], limite), ct);
        var detalle = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return detalle;
    }

    /// <summary>Mis trámites (solicitante) o la bandeja (personal): RLS decide cuáles.</summary>
    public static async Task<Pagina<ResumenTramite>> Listar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, FiltroTramites filtro, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        await using var tx = await almacen.Iniciar(ctx, ct);
        await tx.ExigirIdentidad(ctx.ExigirActor(), ct);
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

    /// <summary>
    /// El solicitante cancela en «recibido», o en «en revisión» hasta una hora después de enviarlo y mientras ningún
    /// Gestor lo lleve (DIO-12, ERS §8.1). La fila queda bloqueada: nadie toma el caso mientras se cancela.
    /// </summary>
    public static async Task<DetalleTramite> Cancelar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        var antes = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        var cambio = t.Transicionar(t.Estado == EstadoTramite.Pagado ? EventoTramite.CancelarExento : EventoTramite.Cancelar, actor, null);
        if (antes.Cancelacion is not { Puede: true })
        {
            throw new Conflicto(antes.Cancelacion?.Motivo ?? "Este trámite ya no se puede cancelar");
        }
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        // RF-MOV-10 (#692): el alta exenta cierra también su orden de trabajo y su borrador de predio.
        if (tx is PgTx pg && await tx.EsDeOficio(t.Id, ct))
        {
            if (antes.Resumen.Orden is { } orden && await pg.OrdenTrabajoParaActualizar(orden.Id, ct) is { } ot)
            {
                ot.CancelarPorSolicitante("La canceló el Gestor que abrió el alta");
                await pg.GuardarOrdenTrabajo(ot, ct);
            }
            await pg.CerrarBorradores(t.Id, ct);
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    // -----------------------------------------------------------------
    // Expediente (RF-DOC-01/02/05)
    // -----------------------------------------------------------------

    /// <summary>
    /// #634 (RF-MOV-11, RF-MOR-03): quien pidió la cédula o la constancia tiene que seguir viendo el predio para subir,
    /// enviar o pagar. Si ya no lo ve (le retiraron el seguimiento o el predio cambió de dueño), el trámite se cancela
    /// con el motivo, su orden de pago expira (#762), se confirma la transacción y se responde 404, como con cualquier predio ajeno. Ya pagado no se
    /// cancela solo: lo resuelve el personal.
    /// </summary>
    public static async Task ExigirAccesoAlPredio<TTx>(TTx tx, Tramite t, CancellationToken ct)
        where TTx : ITransaccion, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(tx);
        ArgumentNullException.ThrowIfNull(t);
        if (!t.Tipo.SeSolicitaEnLinea() || t.SolicitanteId is null || await tx.VePrediosDelTramite(t.Id, ct))
        {
            return;
        }
        if (t.Estado is EstadoTramite.Recibido or EstadoTramite.EnRevision or EstadoTramite.Observaciones or EstadoTramite.PorPagar)
        {
            var cambio = t.Transicionar(EventoTramite.PerderAcceso, null, "Quien lo pidió ya no tiene acceso al predio");
            if (await tx.GuardarEstadoTramite(t, cambio, ct))
            {
                // #762: la CLABE SPEI o la referencia de tienda que ya tenía deja de cobrarse.
                await tx.ExpirarOrdenes(t.Id, ct);
                await tx.Confirmar(ct);
            }
        }
        throw new NoEncontrado("predio");
    }

    /// <summary>Antes de subir nada: es el solicitante, ve el predio, el trámite admite documentos y pide ese tipo.</summary>
    private static async Task<Subida> ValidarSubida<TTx>(TTx tx, Actor actor, string folio, string clave, CancellationToken ct)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoAperturaMovimientos
    {
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.SolicitanteId != actor.UsuarioId)
        {
            throw new Prohibido("solo quien solicitó el trámite sube documentos");
        }
        await ExigirAccesoAlPredio(tx, t, ct);
        if (t.Estado is not (EstadoTramite.Recibido or EstadoTramite.Observaciones))
        {
            throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; ya no recibe documentos");
        }
        var deOficio = await tx.EsDeOficio(t.Id, ct);
        var antesDelEnvio = AntesDelEnvio(t, deOficio);
        var (requisitos, vigentes) = await tx.Expediente(folio, ct);
        return new Subida(t, deOficio, antesDelEnvio, Documentos.PuedeSubir(requisitos, vigentes, clave, antesDelEnvio));
    }

    /// <summary>
    /// #635: en «recibido» el solicitante todavía arma su expediente: lo que sube espera en «pendiente» y lo puede
    /// reemplazar o quitar hasta enviarlo. #993: en «observaciones», lo mismo con lo que corrige. Lo que abre el Gestor
    /// de oficio avanza solo al completarse, sin envío.
    /// </summary>
    private static bool AntesDelEnvio(Tramite t, bool deOficio) => t.Estado is EstadoTramite.Recibido or EstadoTramite.Observaciones && !deOficio;

    private sealed record Subida(Tramite Tramite, bool DeOficio, bool AntesDelEnvio, DocumentoExpediente? Reemplaza);

    /// <summary>
    /// DIO-6: cuánto espera <c>limpiar_archivo</c> antes de revisar si el documento quedó registrado. De sobra para una
    /// subida normal; si la API se cae a la mitad, el archivo que nadie usa se borra después.
    /// </summary>
    public static readonly TimeSpan PlazoLimpieza = TimeSpan.FromMinutes(15);

    /// <summary>
    /// El solicitante sube un documento. El archivo va al almacenamiento con la transacción cerrada; si la
    /// segunda transacción falla, el archivo se borra (DIO-6). Entregar lo obligatorio no cambia el estado: el
    /// solicitante lo manda con <see cref="EnviarARevision"/>, también al corregir observaciones (#993). Solo avanza
    /// solo lo que abre el Gestor de oficio.
    /// </summary>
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
            // DIO-6: primero queda la intención de carga (limpiar_archivo, el mismo trabajo de «Mi identidad»). Si la carga
            // no termina (falla la segunda validación, el INSERT o se cae la API), el worker borra el archivo que ninguna fila usa.
            await tx.Encolar(new LimpiarArchivo(llave), DateTimeOffset.UtcNow.Add(PlazoLimpieza), ct);
            await tx.Confirmar(ct);
        }

        var confirmando = false;
        try
        {
            await archivos.Guardar(llave, mime, datos, ct);
            await using var tx2 = await almacen.Iniciar(ctx, ct);
            var (t, deOficio, antesDelEnvio, reemplaza) = await ValidarSubida(tx2, actor, folio, clave, ct);
            // #635: antes del envío espera en «pendiente»; lo de oficio va directo a revisión
            // manual, porque todavía no hay validadores automáticos (RF-DOC-03).
            var estado = antesDelEnvio ? EstadoDocumento.Pendiente : Documentos.AlEnviar(EstadoDocumento.Pendiente).Estado;
            if (reemplaza is not null)
            {
                await Quitar(tx2, reemplaza.Id, ct);
            }
            await tx2.RegistrarDocumento(new NuevoDocumento(t.Id, estado, clave, llave, sha256, mime, datos.Length), ct);
            var (requisitos, vigentes) = await tx2.Expediente(folio, ct);
            if (Documentos.Situacion(requisitos, vigentes).Completo && deOficio)
            {
                var cambio = t.Estado == EstadoTramite.Recibido
                    ? t.Transicionar(EventoTramite.DocumentosCompletos, null, null)
                    : t.Transicionar(EventoTramite.Corregir, actor, null);
                if (!await tx2.GuardarEstadoTramite(t, cambio, ct))
                {
                    throw CambioMientras();
                }
                // RF-MOV-10: sin cobro ni revisión de otro Gestor; el Director aprueba el documento al autorizar el trazo.
                await tx2.AbrirOrdenTrabajo(t.Id, t.Tipo, actor.UsuarioId, ct);
                var abierto = await tx2.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
                if (!await tx2.GuardarEstadoTramite(abierto, abierto.Transicionar(EventoTramite.AbrirExento, actor, null), ct))
                {
                    throw CambioMientras();
                }
            }
            var d = await tx2.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
            confirmando = true;
            await tx2.Confirmar(ct);
            return d;
        }
        catch when (!confirmando)
        {
            // Falló antes de confirmar: la fila no existe y el archivo sobra. Si falla al confirmar no se sabe si quedó
            // la fila, así que decide el trabajo con lo que diga la base.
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
#pragma warning disable CA1031 // limpieza de mejor esfuerzo: el trabajo encolado lo reintenta
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    /// <summary>#636 (RF-DOC-01): los requisitos del catálogo para la ficha pública de un servicio.</summary>
    public static async Task<IReadOnlyList<RequisitoServicio>> RequisitosServicio<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string tipo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        var t = EnumBd.TryParse<TipoTramite>(tipo ?? "", out var x) ? x : throw new Validacion("tipo", "Ese tipo de trámite no existe");
        await using var tx = await almacen.Iniciar(ctx, ct);
        var r = await tx.RequisitosServicio(t, ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>
    /// #635: antes de enviar el expediente, el solicitante quita un documento que subió por error. Su archivo lo
    /// borra después el trabajo <c>limpiar_archivo</c>, cuando ya ninguna fila lo usa.
    /// </summary>
    public static async Task<DetalleTramite> QuitarDocumento<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, DocumentoId documento, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoAperturaMovimientos, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.SolicitanteId != actor.UsuarioId)
        {
            throw new Prohibido("solo quien solicitó el trámite quita sus documentos");
        }
        await ExigirAccesoAlPredio(tx, t, ct);
        var (_, vigentes) = await tx.Expediente(folio, ct);
        Documentos.PuedeQuitar(vigentes.FirstOrDefault(d => d.Id == documento), AntesDelEnvio(t, await tx.EsDeOficio(t.Id, ct)));
        await Quitar(tx, documento, ct);
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    private static async Task Quitar<TTx>(TTx tx, DocumentoId documento, CancellationToken ct)
        where TTx : IRepoDocumentos, IColaTrabajo
    {
        var llave = await tx.QuitarDocumento(documento, ct) ?? throw CambioMientras();
        await tx.Encolar(new LimpiarArchivo(llave), DateTimeOffset.UtcNow, ct);
    }

    /// <summary>
    /// DIO-11 (RF-DOC-01, RF-MOR-04): el solicitante manda su expediente a revisión cuando ya subió lo obligatorio y
    /// los opcionales que necesite (por ejemplo, el plano topográfico del alta). Hasta entonces sigue en «recibido» y puede cancelar.
    /// #993: lo que corrige en «observaciones» se manda igual.
    /// El reparto de casos (RF-CAS-05) cuenta desde este envío, que es el último evento del trámite.
    /// #986: la constancia que no lleva documentos (persona física) no tiene nada que revisar: pasa sola a pago.
    /// </summary>
    public static async Task<DetalleTramite> EnviarARevision<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.SolicitanteId == actor.UsuarioId)
        {
            await ExigirAccesoAlPredio(tx, t, ct);
        }
        var corrige = t.Estado == EstadoTramite.Observaciones;
        var cambio = t.Transicionar(corrige ? EventoTramite.Corregir : EventoTramite.EnviarARevision, actor, null);
        // RF-TRA-12: aceptar es el primer paso de la constancia; se dice antes que lo que falta subir.
        if (await tx.FaltaAceptar(t.Id, ct))
        {
            throw new Conflicto("Primero acepta tu solicitud con el código que llega a tu correo");
        }
        var (requisitos, vigentes) = await tx.Expediente(folio, ct);
        var s = Documentos.Situacion(requisitos, vigentes);
        // #993: lo vencido se reemplaza aunque sea opcional (DIO-5); si no, volvería a revisión sin nada que revisar.
        bool Vencio(string clave) => corrige && vigentes.Any(v => v.Clave == clave && v.Estado == EstadoDocumento.Vencido);
        var faltan = requisitos.Where(r => s.Faltan.Contains(r.Clave) || s.Rechazados.Any(x => x.Clave == r.Clave) || Vencio(r.Clave)).Select(r => r.Nombre).ToList();
        if (faltan.Count > 0)
        {
            throw new Conflicto($"Falta subir: {string.Join(", ", faltan)}");
        }
        // #635: lo que esperaba en «pendiente» entra a revisión hasta ahora.
        foreach (var p in vigentes.Where(v => v.Estado == EstadoDocumento.Pendiente && requisitos.Any(r => r.Clave == v.Clave)))
        {
            await tx.GuardarEstadoDocumento(p.Id, Documentos.AlEnviar(p.Estado), ct);
        }
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        if (t.Tipo == TipoTramite.NoAdeudo && !vigentes.Any(v => requisitos.Any(r => r.Clave == v.Clave)))
        {
            // RF-TRA-02: la misma comprobación que al aprobar el último documento.
            if (await tx.TramiteTieneAdeudo(t.Id, ct))
            {
                throw new Conflicto("El predio tiene adeudo de predial; ponte al corriente antes de continuar");
            }
            var enviado = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
            var evento = await tx.TramiteExento(t.Id, ct) ? EventoTramite.AprobarSinDocumentosExento : EventoTramite.AprobarSinDocumentos;
            if (!await tx.GuardarEstadoTramite(enviado, enviado.Transicionar(evento, null, null), ct))
            {
                throw CambioMientras();
            }
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>
    /// Ventanilla aprueba o rechaza un documento (RF-DOC-05). Al revisar el último, el trámite pasa solo:
    /// todo aprobado → por pagar (o por autorizar si es exento o es un movimiento); algo rechazado → observaciones.
    /// </summary>
    /// <summary>
    /// #859 (RF-DOC-05): el Gestor deshace un rechazo hecho por error; el documento vuelve a revisión manual. Solo mientras
    /// el trámite siga en revisión (en observaciones el solicitante ya fue avisado) y nadie haya subido otro archivo para
    /// ese requisito. Queda en el historial de revisiones y en la bitácora.
    /// </summary>
    public static async Task<DetalleTramite> DeshacerRechazo<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, DocumentoId documento, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Estado != EstadoTramite.EnRevision)
        {
            throw new Conflicto("El trámite ya no está en revisión: el solicitante ya recibió las observaciones");
        }
        await ServicioCasos.LlevarDocumento(tx, t, actor, ct);
        var doc = await tx.DocumentoParaActualizar(t.Id, documento, ct) ?? throw new NoEncontrado("documento");
        if (doc.Estado != EstadoDocumento.Rechazado)
        {
            throw new Conflicto("Ese documento no está rechazado");
        }
        if (await tx.HayDocumentoPosterior(t.Id, doc, ct))
        {
            throw new Conflicto("El solicitante ya subió otro archivo para ese requisito");
        }
        await tx.GuardarEstadoDocumento(doc.Id, Documentos.Aplicar(doc.Estado, new EventoDocumento.DeshacerRechazo(), actor), ct);
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    public static async Task<DetalleTramite> RevisarDocumento<TTx>(IAlmacen<TTx> almacen, IReloj reloj, string urlPublica, Contexto ctx, string folio, DocumentoId documento, EventoDocumento evento, string? titularDocumento = null, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoAperturaMovimientos, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Estado != EstadoTramite.EnRevision)
        {
            throw new Conflicto("El trámite ya no está en revisión: no hay documentos por revisar");
        }
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie revisa su propio trámite");
        }
        await ServicioCasos.LlevarDocumento(tx, t, actor, ct);
        var doc = await tx.DocumentoParaActualizar(t.Id, documento, ct) ?? throw new NoEncontrado("documento");
        // #682: a quien llega segundo se le dice qué pasó, no el nombre interno del estado.
        // #766: lo aprobado sí se rechaza, con su motivo, mientras el trámite siga en revisión.
        if ((doc.Estado.Aprobado() && evento is not EventoDocumento.Rechazar) || doc.Estado == EstadoDocumento.Rechazado)
        {
            throw new Conflicto(doc.Estado.Aprobado() ? "Ese documento ya está aprobado" : "Ese documento está rechazado; si fue un error, usa «Deshacer rechazo» y vuelve a revisarlo");
        }
        if (doc.Estado.Aprobado() && await tx.CobrosConElDirector(t.Id, ct))
        {
            throw new Conflicto("Los cobros están con el Director; espera su decisión");
        }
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
            // RF-CAS-04 (#236): la orden que el Director devolvió sigue viva; el Gestor la reenvía, no se abre otra.
            case true when await tx.OrdenDevuelta(t.Id, ct) is not null:
                break;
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
                    await tx.AbrirOrdenTrabajo(t.Id, t.Tipo, actor.UsuarioId, ct);
                    await AbrirOposicion(tx, t.Id, reloj.Hoy(), urlPublica, ct);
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
            // #1049: con algo rechazado el trámite sigue en revisión: el Gestor puede seguir aprobando o rechazando
            // (también lo ya aprobado, #766) y manda todas las observaciones juntas con EnviarObservaciones.
            case false:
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

    /// <summary>
    /// #1049 (RF-DOC-05): el Gestor termina la revisión y manda al solicitante todas las observaciones juntas: lo
    /// rechazado con su motivo y lo obligatorio que falta. Solo con todo revisado y algo que corregir; con todo aprobado
    /// el trámite ya avanzó solo al revisar el último documento.
    /// </summary>
    public static async Task<DetalleTramite> EnviarObservaciones<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Estado != EstadoTramite.EnRevision)
        {
            throw new Conflicto("El trámite ya no está en revisión");
        }
        if (t.SolicitanteId == actor.UsuarioId)
        {
            throw new SeparacionFunciones("nadie revisa su propio trámite");
        }
        await ServicioCasos.LlevarDocumento(tx, t, actor, ct);
        var (requisitos, vigentes) = await tx.Expediente(folio, ct);
        var s = Documentos.Situacion(requisitos, vigentes);
        switch (s.Dictamen)
        {
            case null:
                throw new Conflicto("Aún hay documentos por revisar; revísalos antes de enviar las observaciones");
            case true:
                throw new Conflicto("No hay nada que corregir: el expediente está completo y aprobado");
        }
        if (!await tx.GuardarEstadoTramite(t, t.Transicionar(EventoTramite.Observar, actor, s.Observaciones), ct))
        {
            throw CambioMientras();
        }
        var d = await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>
    /// RF-MOV-02: abre el plazo de oposición de un cambio de propietario, pagado o exento, y avisa por correo a quien
    /// se puede oponer (EVE-12, #760). Los avisos salen por la cola, en la misma transacción.
    /// </summary>
    internal static async Task AbrirOposicion<TTx>(TTx tx, TramiteId tramite, DateOnly hoy, string urlPublica, CancellationToken ct)
        where TTx : IRepoTramites, IRepoAperturaMovimientos, IColaTrabajo
    {
        await tx.AbrirOposicion(tramite, await tx.Vencimiento(hoy, DiasHabiles.PlazoOposicion, ct), ct);
        foreach (var (correo, clave, plazo) in await tx.AvisosOposicion(tramite, ct))
        {
            await tx.Encolar(Correos.AvisoOposicion(correo, clave, plazo, $"{urlPublica.TrimEnd('/')}/mis-predios"), null, ct);
        }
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
    /// Necesita una llave de firma suya que el servidor pueda usar (la misma que tomará el worker, #235); la
    /// constancia, además, que el predio no deba nada. Encola la emisión.
    /// </summary>
    public static async Task<DetalleTramite> Firmar<TTx>(IAlmacen<TTx> almacen, Llavero llavero, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoEmision, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(llavero);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
        if (t.Tipo is not (TipoTramite.Cedula or TipoTramite.NoAdeudo))
        {
            throw new Conflicto("Este trámite se autoriza desde su orden de trabajo");
        }
        var cambio = t.Transicionar(EventoTramite.Firmar, actor, null);
        if (await llavero.De(tx, actor.UsuarioId, ct) is null)
        {
            throw new Conflicto("No tienes una llave de firma vigente en el servidor; pídela al administrador");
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
    /// RF-CAS-04 (#234): la constancia dice qué <paramref name="requisito"/> se reabre; su documento pasa a «rechazado»
    /// con el motivo, el solicitante lo vuelve a subir y, ya pagada, vuelve a firma sin otro cobro.
    /// </summary>
    public static async Task<DetalleTramite> Regresar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, string motivo, string? requisito = null, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoDocumentos, IRepoDevolucion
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
        if (t.Tipo == TipoTramite.Cedula && !string.IsNullOrWhiteSpace(requisito))
        {
            throw new Validacion("requisito", "La cédula vuelve al Gestor; no se reabre un documento del solicitante");
        }
        if (t.Tipo == TipoTramite.NoAdeudo)
        {
            var (requisitos, vigentes) = await tx.Expediente(folio, ct);
            var documento = Devolucion.DocumentoAReabrir(requisitos, vigentes, requisito);
            if (!await tx.ReabrirDocumento(documento, cambio.Motivo ?? motivo, ct))
            {
                throw CambioMientras();
            }
        }
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
        await tx.RegistrarDevolucion(folio, cambio.Motivo ?? motivo, ct); // MIG-9 (#308): historial del caso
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
        // #628: con una visita que no procedió, la cédula no va a firma.
        if (tx is Infra.Postgres.PgTx visita && await visita.UltimaVisita(t.Id, ct) == Core.Ordenes.EstadoVisita.Improcedente)
        {
            return Core.Ordenes.ReglasOrdenes.MotivoVisita(Core.Ordenes.EstadoVisita.Improcedente);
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
        var t = await tx.TramiteVisible(folio, ct) ?? throw new NoEncontrado("trámite");
        var d = await tx.DocumentoDelTramite(t, ct);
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
    /// <summary>#1140: en qué va el acuse del trámite (listo, preparando, fallido o sin acuse).</summary>
    public static async Task<EstadoAcuse> ConsultarAcuse<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoAcuses
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteVisible(folio, ct) ?? throw new NoEncontrado("trámite");
        var estado = Acuses.Estado(await tx.AcuseDelTramite(t, ct), await tx.TrabajoAcuse(t, ct));
        await tx.Confirmar(ct);
        return estado;
    }

    /// <summary>
    /// #1140: si el acuse falló, se encola otro intento (emitir es idempotente: nunca sale dos veces). En cualquier otro
    /// estado no hace nada, así que repetirlo no llena la cola.
    /// </summary>
    public static async Task<EstadoAcuse> ReintentarAcuse<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoAcuses, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var t = await tx.TramiteVisible(folio, ct) ?? throw new NoEncontrado("trámite");
        var estado = Acuses.Estado(await tx.AcuseDelTramite(t, ct), await tx.TrabajoAcuse(t, ct));
        if (estado == EstadoAcuse.Fallido)
        {
            await tx.Encolar(new EmitirAcuse(t), null, ct);
            estado = EstadoAcuse.Preparando;
        }
        await tx.Confirmar(ct);
        return estado;
    }

    public static async Task<(string Folio, byte[] Pdf)> PdfAcuse<TTx>(IAlmacen<TTx> almacen, IArchivos archivos, Contexto ctx, string folio, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoAcuses
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(archivos);
        AcuseTramite? a;
        await using (var tx = await almacen.Iniciar(ctx, ct))
        {
            var t = await tx.TramiteVisible(folio, ct) ?? throw new NoEncontrado("trámite");
            a = await tx.AcuseDelTramite(t, ct);
            await tx.Confirmar(ct);
        }
        return a is null ? throw new NoEncontrado("acuse") : (a.Folio, await archivos.Leer(a.PdfLlave, ct));
    }
}
