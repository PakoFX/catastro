using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Catastro.Api.Dominio.Catalogos;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Ordenes;
using Catastro.Core.Pagos;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Ordenes;

/// <summary>Lo que declara el ciudadano al dar de alta su predio.</summary>
/// <param name="CalleId">#506: calle del catálogo del mapa; sin ella, el domicilio queda como referencia.</param>
/// <param name="EntreCalles">#506: hasta dos calles del catálogo entre las que está el terreno.</param>
/// <param name="NumeroExterior">#1173: número exterior declarado; al autorizar pasa a la ficha del predio.</param>
public sealed record DatosAlta(string TipoPredio, decimal? SuperficieM2, long? Colonia, string Domicilio, double[]? Punto = null, string? Terreno = null, long? CalleId = null, long[]? EntreCalles = null, string? NumeroExterior = null);

/// <summary>
/// Casos de uso del editor cartográfico (RF-EDI-01..04), del alta en línea (RF-MOV-01), de los movimientos
/// (RF-MOV-02..05) y del cambio de zona. Cada uno en una transacción con RLS. Portado de
/// dominio/ordenes/{servicio,propiedad,zona}.rs.
/// </summary>
/// <summary>Lo que declara quien pide un cambio de propietario (RF-MOV-11).</summary>
public sealed record DatosCambio(string Clave, MotivoCambio Motivo, decimal Porcentaje, string? Transmite);

public static class ServicioOrdenes
{
    /// <summary>#1139: el punto del alta cayó en el mar o en otro municipio.</summary>
    public const string FueraDelMunicipio = "Ese punto está fuera del municipio de Coatzacoalcos; marca tu terreno dentro del límite municipal";

    private static NoEncontrado SinOrden() => new("orden de trabajo");

    private static Conflicto CambioMientras() => new("El trámite cambió mientras tanto");

    private static async Task<DetalleTramite> CrearYDetallar<TTx>(TTx tx, IReloj reloj, TipoTramite tipo, UsuarioId solicitante, PersonaId titular, IReadOnlyList<PredioId> predios, CancellationToken ct)
        where TTx : IRepoTramites
    {
        var hoy = reloj.Hoy();
        var inhabiles = await tx.DiasInhabiles(hoy, hoy.AddDays(45), ct);
        var (_, folio) = await tx.CrearTramite(
            new NuevoTramite(tipo, solicitante, titular, predios, DiasHabiles.Sumar(hoy, DiasHabiles.PlazoTramite, inhabiles)), ct);
        return await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
    }

    /// <summary>
    /// RF-MOV-01 / RF-MAP-05: el ciudadano pide el alta de un predio. Queda en trámite, sin geometría ni clave,
    /// visible solo para él y el personal; sigue el expediente de siempre.
    /// </summary>
    public static async Task<DetalleTramite> SolicitarAlta<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, DatosAlta s, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoOrdenes, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(s);
        var actor = ctx.ExigirActor();
        ValidarAlta(s);
        if (s.Colonia is null && s.Punto is null)
        {
            throw new Validacion("colonia_id", "Elige la colonia o marca tu terreno en el mapa");
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        // RF-CTA-16: antes de buscar predios, que la RLS oculta a la cuenta sin validar (sería un 404 sin motivo).
        await tx.ExigirIdentidad(actor, ct);
        // La colonia sale del punto; si la persona eligió otra que no le queda cerca, se le dice cuál es.
        var colonia = s.Colonia;
        if (s.Punto is [var lng, var lat])
        {
            if (!await tx.EnMunicipio(lng, lat, ct))
            {
                throw new Validacion("punto", FueraDelMunicipio);
            }
            var delPunto = await tx.ColoniaDelPunto(lng, lat, s.Colonia, ct);
            if (s.Colonia is null)
            {
                // #1139: zona rural o sin catalogar. La colonia queda por definir; si el trazo cae en una, se pone al autorizar.
                colonia = delPunto?.Id;
            }
            else if (delPunto is { } otra && otra.Id != s.Colonia)
            {
                throw new Validacion("punto", $"El punto que marcaste está en la colonia {otra.Nombre}; corrige la colonia o el punto");
            }
        }
        s = s with { Colonia = colonia };
        if ((s.CalleId is not null || s.EntreCalles is { Length: > 0 })
            && await tx.ValidarCalles(s.CalleId, s.EntreCalles ?? [], s.Punto, ct) is { } malo)
        {
            throw new Validacion(malo.Campo, malo.Mensaje);
        }
        // #1130: el alta crea su predio, así que el candado es por cuenta: dos envíos iguales a la vez dejan un solo trámite.
        var (superficie, domicilio) = (s.SuperficieM2 is { } m2 ? Math.Round(m2, 2) : (decimal?)null, s.Domicilio.Trim());
        await tx.BloquearPredio($"alta:{actor.UsuarioId.Valor}", ct);
        if (await tx.AltaIgualAbierta(actor.UsuarioId, s.TipoPredio, superficie, s.Colonia, domicilio, s.Punto, ct) is { } abierta)
        {
            throw new Conflicto($"Ya pediste el alta de este predio: {abierta}. Si es otro predio, cambia el domicilio o el punto en el mapa");
        }
        var predio = await tx.CrearPredioEnTramite(s.TipoPredio, superficie, s.Colonia, domicilio, s.Punto, s.Terreno, s.CalleId, s.EntreCalles, s.NumeroExterior, ct);
        var d = await CrearYDetallar(tx, reloj, TipoTramite.Alta, actor.UsuarioId, actor.PersonaId, [predio], ct);
        await tx.Confirmar(ct);
        return d;
    }

    private static bool EsVisible(Rune r) => !Rune.IsWhiteSpace(r)
        && Rune.GetUnicodeCategory(r) is not (UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse);

    public static void ValidarAlta(DatosAlta s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.EntreCalles is { } entre && (entre.Length > 2 || entre.Distinct().Count() != entre.Length || (s.CalleId is { } c && entre.Contains(c))))
        {
            throw new Validacion("entre_calles", "Elige hasta dos calles distintas de la tuya");
        }
        // #1173: la misma regla de la pantalla (12, 12-A, Mz 3 Lt 5).
        if (s.NumeroExterior is { } n && (n.Length > 20 || !n.Any(char.IsAsciiDigit) || !char.IsLetterOrDigit(n[0])
            || n.Any(x => !char.IsLetterOrDigit(x) && x is not (' ' or '.' or '#' or '/' or '-'))))
        {
            throw new Validacion("numero_exterior", "Escribe el número, por ejemplo 12, 12-A o Mz 3 Lt 5");
        }
        if (s.TipoPredio is not ("urbano" or "suburbano" or "rural"))
        {
            throw new Validacion("tipo_predio", "Elige urbano, suburbano o rural");
        }
        // #1139: puede faltar; si viene, tiene que ser una superficie de verdad.
        if (s.SuperficieM2 is <= 0 or > 10_000_000)
        {
            throw new Validacion("superficie_m2", "Escribe la superficie de tu escritura en m²");
        }
        var domicilio = (s.Domicilio ?? "").Trim();
        // #689: los espacios (también los de ancho cero) no cuentan como letras.
        if (domicilio.EnumerateRunes().Count(EsVisible) < 5)
        {
            throw new Validacion("domicilio", "Escribe la calle y el número");
        }
        if (domicilio.EnumerateRunes().Count() > 200)
        {
            throw new Validacion("domicilio", "Máximo 200 caracteres");
        }
        if (s.Punto is { } punto && (punto is not [var lng, var lat]
            || !double.IsFinite(lng) || !double.IsFinite(lat)
            || lng < -94.63 || lng > -94.23
            || lat < 18.05 || lat > 18.22))
        {
            throw new Validacion("punto", "Marca el terreno dentro del municipio");
        }
        if (s.Terreno is not null and not ("baldio" or "casa_1" or "casa_2" or "casa_3" or "local" or "casa_con_local" or "en_construccion" or "bodega_taller" or "otro"))
        {
            throw new Validacion("terreno", "Elige una de las opciones");
        }
    }

    /// <summary>
    /// RF-MOV-03/04/05: el ciudadano pide fusionar predios colindantes suyos, subdividir uno o darlo de baja.
    /// Se valida de entrada (colindancia, propietarios, adeudo); el expediente sigue igual.
    /// </summary>
    public static async Task<DetalleTramite> SolicitarMovimiento<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, TipoTramite tipo, IReadOnlyList<Guid> predios, string? causa, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoOrdenes, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(predios);
        var actor = ctx.ExigirActor();
        if (tipo is not (TipoTramite.Fusion or TipoTramite.Subdivision or TipoTramite.Baja))
        {
            throw new Validacion("tipo", "Elige fusión, subdivisión o baja");
        }
        if (tipo == TipoTramite.Baja && causa is not ("duplicado" or "error_registro" or "via_publica" or "sentencia"))
        {
            throw new Validacion("causa", "Elige la causa de la baja");
        }
        if (predios.Count is 0 or > 10)
        {
            throw new Validacion("predios", "Elige de 1 a 10 predios");
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        // RF-CTA-16: antes de buscar predios, que la RLS oculta a la cuenta sin validar (sería un 404 sin motivo).
        await tx.ExigirIdentidad(actor, ct);
        var ids = new List<PredioId>();
        PersonaId? titular = null;
        var encontrados = new List<PredioParaTramite>();
        foreach (var uuid in predios)
        {
            encontrados.Add(await tx.ExigirPredioParaTramite(uuid, ct));
        }
        // #637: en orden de id, para que dos fusiones con los mismos predios en distinto orden no se esperen entre sí.
        foreach (var id in encontrados.Select(e => e.PredioId.Valor).Distinct().Order())
        {
            await tx.BloquearPredio($"predio:{id}", ct);
        }
        foreach (var p in encontrados)
        {
            // EVE-1: ver el predio (seguirlo, tenerlo por instrumento o haberlo vinculado) no basta para moverlo.
            if (!await tx.EsDuenoVigente(p.PredioId, ct))
            {
                throw new Prohibido("Solo el dueño del predio puede pedir este movimiento");
            }
            // #1135: también su propio cambio de propietario, desde que lo pide; el de otra persona lo revisa MotivoNoMovimiento.
            foreach (var abierto in TramitesExtensiones.MovimientosDelPredio)
            {
                if (await tx.TramiteAbierto(p.PredioId, abierto, ct) is { } folio)
                {
                    throw new Conflicto($"Uno de los predios ya está en el trámite {folio}");
                }
            }
            // #871: con una cédula o constancia en curso, el movimiento espera a que se emita o se cancele.
            foreach (var documento in new[] { TipoTramite.Cedula, TipoTramite.NoAdeudo })
            {
                if (await tx.TramiteAbierto(p.PredioId, documento, ct) is { } folio)
                {
                    throw new Conflicto($"Uno de los predios tiene {documento.ConArticulo()} en curso ({folio}); espera a que se emita o cancélala");
                }
            }
            titular ??= p.TitularId;
            if (!ids.Contains(p.PredioId))
            {
                ids.Add(p.PredioId);
            }
        }
        if (await tx.MotivoNoMovimiento(tipo, ids, ct) is { } motivo)
        {
            throw new Validacion("predios", motivo);
        }
        var d = await CrearYDetallar(tx, reloj, tipo, actor.UsuarioId, titular ?? actor.PersonaId, ids, ct);
        if (tipo == TipoTramite.Baja)
        {
            await tx.GuardarCausaBaja(d.Resumen.Folio, causa!, ct);
        }
        await tx.Confirmar(ct);
        return d;
    }

    /// <summary>Polígono de vértices <c>[longitud, latitud]</c> (WGS84, RF-EDI-02) a GeoJSON; cierra el anillo.</summary>
    public static string Poligono(IReadOnlyList<double[]> vertices)
    {
        ArgumentNullException.ThrowIfNull(vertices);
        if (vertices.Count is < 3 or > 500)
        {
            throw new Validacion("poligonos", "Cada polígono necesita de 3 a 500 vértices");
        }
        // En Rust el tipo `[f64; 2]` ya rechazaba (422) un vértice que no fuera un par.
        if (vertices.Any(v => v is not { Length: 2 }))
        {
            throw new Validacion("poligonos", "Cada vértice es un par [longitud, latitud]");
        }
        if (vertices.Any(v => !double.IsFinite(v[0]) || !double.IsFinite(v[1]) || Math.Abs(v[0]) > 180 || Math.Abs(v[1]) > 90))
        {
            throw new Validacion("poligonos", "Hay una coordenada fuera de rango (longitud, latitud en grados)");
        }
        var anillo = vertices.ToList();
        if (anillo[0][0] != anillo[^1][0] || anillo[0][1] != anillo[^1][1])
        {
            anillo.Add(vertices[0]);
        }
        if (anillo.Count < 4)
        {
            throw new Validacion("poligonos", "El polígono necesita al menos 3 vértices distintos");
        }
        // Llaves en orden alfabético, como serde_json.
        using var m = new MemoryStream();
        using (var w = new Utf8JsonWriter(m))
        {
            w.WriteStartObject();
            w.WriteStartArray("coordinates");
            w.WriteStartArray();
            foreach (var v in anillo)
            {
                w.WriteStartArray();
                w.WriteNumberValue(v[0]);
                w.WriteNumberValue(v[1]);
                w.WriteEndArray();
            }
            w.WriteEndArray();
            w.WriteEndArray();
            w.WriteString("type", "Polygon");
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(m.ToArray());
    }

    /// <summary>Los lotes del editor a GeoJSON (a lo más 50).</summary>
    public static IReadOnlyList<string> Poligonos(IReadOnlyList<double[][]> lotes)
    {
        ArgumentNullException.ThrowIfNull(lotes);
        return lotes.Count > 50
            ? throw new Validacion("poligonos", "A lo más 50 lotes por orden")
            : [.. lotes.Select(l => Poligono(l ?? []))];
    }

    /// <summary>Valida cada lote (municipio, manzana, traslape fuera de la OT) y luego el conjunto.</summary>
    private static async Task<ValidacionOt> ValidarEn<TTx>(TTx tx, DetalleOt d, IReadOnlyList<string> lotes, CancellationToken ct)
        where TTx : IRepoOrdenes
    {
        var excluir = d.Excluir();
        var alta = d.TipoTramite == TipoTramite.Alta ? d.Trazo()?.PredioId : null;
        var cada = new List<ValidacionTrazo>(lotes.Count);
        foreach (var g in lotes)
        {
            cada.Add(await tx.ValidarTrazo(excluir, g, alta, ct));
        }
        var origen = d.TipoTramite == TipoTramite.Subdivision ? d.Trazo()?.PredioId : null;
        // Un polígono que se cruza consigo mismo no se compara con nada más (GEOS truena).
        var (encimados, dentro, hueco) = cada.All(v => v.Valida) && (lotes.Count > 1 || origen is not null)
            ? await tx.RevisarLotes(origen, lotes, ct)
            : (false, null, null);
        // La referencia y las diferencias de la fusión incluyen los huecos que cierra la unión.
        decimal? referencia;
        DiferenciaUnion? union = null;
        if (d.TipoTramite == TipoTramite.Fusion)
        {
            var trazo = lotes.Count == 1 && cada[0].Valida ? lotes[0] : null;
            (referencia, union) = await tx.DiferenciaConUnion(excluir, trazo, ct);
        }
        else
        {
            referencia = d.SuperficieReferencia();
        }
        return ReglasOrdenes.Evaluar(d.TipoTramite, cada, encimados, dentro, referencia, union, hueco);
    }

    public static async Task<IReadOnlyList<ResumenOt>> Listar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, IReadOnlyList<EstadoOt> estados, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var l = await tx.ListarOrdenesTrabajo(estados, ct);
        await tx.Confirmar(ct);
        return l;
    }

    /// <summary>
    /// Lo que falta en el trámite (no en el trazo) para que el plano vaya al Director, o <c>null</c>. Lo usan «Enviar» y el
    /// detalle de la orden, que lo avisa desde que se abre en vez de esperar al envío.
    /// </summary>
    private static async Task<string?> FaltaParaEnviar<TTx>(TTx tx, Tramite t, CancellationToken ct)
        where TTx : IRepoOrdenes, IRepoTramites
    {
        // #628: la fusión y la subdivisión no exigen visita, pero si se hizo y no procedió, el plano no va al Director.
        if (t.Tipo != TipoTramite.Alta)
        {
            return await tx.UltimoResultadoImprocedente(t.Id, ct) ? ReglasOrdenes.MotivoVisita(EstadoVisita.Improcedente) : null;
        }
        // RF-MOV-08 (EVE-4): el Gestor visita y luego traza; sin visita procedente el plano no va al Director.
        // El alta de oficio de un bien municipal, ejido o institución (RF-MOV-10) no lleva visita.
        if (await tx.EsDeOficio(t.Id, ct))
        {
            return null;
        }
        // MIG-12 (#311): en la visita el Gestor confirma el destino y captura las construcciones; sin eso el plano no va.
        return ReglasOrdenes.MotivoVisita(await tx.UltimaVisita(t.Id, ct))
            ?? (tx is PgTx captura ? await Tramites.ServicioCaptura.MotivoSinCaptura(captura, t.Id, ct) : null);
    }

    /// <summary>
    /// #1054 (RF-MOV-08): el alta no se traza hasta que la visita más reciente procede; <c>null</c> si ya se puede trazar.
    /// La fusión, la subdivisión (#628) y el alta de oficio (RF-MOV-10) no la esperan.
    /// </summary>
    private static async Task<string?> FaltaParaTrazar<TTx>(TTx tx, Tramite t, CancellationToken ct)
        where TTx : IRepoOrdenes, IRepoTramites =>
        t.Tipo != TipoTramite.Alta || await tx.EsDeOficio(t.Id, ct) ? null : ReglasOrdenes.MotivoParaTrazar(await tx.UltimaVisita(t.Id, ct));

    private static async Task ExigirCita<TTx>(TTx tx, DetalleOt d, CancellationToken ct)
        where TTx : IRepoOrdenes, IRepoTramites
    {
        if (d.TipoTramite == TipoTramite.Alta
            && await tx.TramiteParaActualizar(d.Resumen.TramiteFolio, ct) is { } t
            && await FaltaParaTrazar(tx, t, ct) is { } falta)
        {
            throw new Conflicto(falta);
        }
    }

    /// <summary>La orden y, si tiene borrador abierto, cómo valida hoy (otro predio pudo aparecer entretanto).</summary>
    public static async Task<(DetalleOt Detalle, ValidacionOt? Validacion)> Detalle<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites
    {
        var (d, v, _, _) = await DetalleParaEditar(almacen, ctx, id, conFalta: false, ct);
        return (d, v);
    }

    /// <summary>Como <see cref="Detalle"/> y, con la orden en trazo, lo que falta en el trámite para poder enviarla y para poder trazarla.</summary>
    public static async Task<(DetalleOt Detalle, ValidacionOt? Validacion, string? Falta, string? FaltaTrazar)> DetalleParaEditar<TTx>(
        IAlmacen<TTx> almacen, Contexto ctx, long id, bool conFalta = true, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        var abierta = d.Resumen.Estado is not (EstadoOt.Cerrada or EstadoOt.Cancelada);
        var v = abierta && d.Lotes().Count > 0 ? await ValidarEn(tx, d, Poligonos(d.Lotes()), ct) : null;
        string? falta = null, faltaTrazar = null;
        if (conFalta && d.Resumen.Estado is EstadoOt.Abierta or EstadoOt.EnTrazo && Cobro.SeProponen(d.TipoTramite)
            && await tx.TramiteParaActualizar(d.Resumen.TramiteFolio, ct) is { } t)
        {
            falta = await FaltaParaEnviar(tx, t, ct);
            faltaTrazar = await FaltaParaTrazar(tx, t, ct);
        }
        await tx.Confirmar(ct);
        return (d, v, falta, faltaTrazar);
    }

    /// <summary>Validación en vivo mientras el editor dibuja; no guarda nada.</summary>
    public static async Task<ValidacionOt> Validar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, IReadOnlyList<double[][]> lotes, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes
    {
        ArgumentNullException.ThrowIfNull(almacen);
        var geo = Poligonos(lotes);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        var v = await ValidarEn(tx, d, geo, ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>
    /// Aplica un evento de la OT con el bloqueo puesto; <paramref name="antes"/> corre dentro de la misma
    /// transacción (guardar o borrar el borrador, autorizar el movimiento).
    /// </summary>
    private static async Task<DetalleOt> ConOt<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, EventoOt evento, Func<TTx, DetalleOt, Actor, Task> antes, CancellationToken ct, Action<TipoTramite>? exigir = null)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        var ot = await tx.OrdenTrabajoParaActualizar(id, ct) ?? throw SinOrden();
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        exigir?.Invoke(ot.Tipo);
        ot.Aplicar(evento, actor, d.Lotes().Count > 0);
        await antes(tx, d, actor);
        await tx.GuardarOrdenTrabajo(ot, ct);
        d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        await tx.Confirmar(ct);
        return d;
    }

    private static PredioId RenglonTrazo(DetalleOt d) =>
        d.Trazo()?.PredioId ?? throw new Conflicto("La orden no tiene predio que trazar");

    /// <summary>RF-EDI-01/03: el editor guarda su borrador (uno o varios lotes); se rechaza si no valida.</summary>
    public static Task<DetalleOt> Trazar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, IReadOnlyList<double[][]> lotes, string? version = null, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites
    {
        var geo = Poligonos(lotes);
        return ConOt(almacen, ctx, id, new EventoOt.Trazar(), async (tx, d, _) =>
        {
            await ExigirCita(tx, d, ct);
            // La OT ya está bloqueada (FOR UPDATE): la comparación y el guardado no se cruzan con otro guardado.
            if (version is not null && version != d.VersionBorrador())
            {
                throw new Conflicto("El trazo de esta orden cambió en otra pestaña o por otra persona. Recarga la orden para ver el último antes de guardar");
            }
            if ((await ValidarEn(tx, d, geo, ct)).Problema is { } p)
            {
                throw new Validacion("poligonos", p);
            }
            await tx.GuardarLotes(id, RenglonTrazo(d), geo, ct);
        }, ct);
    }

    public static Task<DetalleOt> Descartar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites =>
        ConOt(almacen, ctx, id, new EventoOt.Descartar(), (tx, d, _) => tx.GuardarLotes(id, RenglonTrazo(d), [], ct), ct);

    /// <summary>PAK-19: guarda el lote y propone su manzana sin publicarla en cartografía.</summary>
    /// <summary>
    /// #490: regiones para la manzana que propone el Gestor, de la más cercana a <paramref name="lon"/>/<paramref name="lat"/>
    /// (el lote o el punto que marcó el ciudadano) a la más lejana, cada una con el siguiente número libre.
    /// </summary>
    public static async Task<IReadOnlyList<RegionManzana>> RegionesManzana(Pg almacen, Contexto ctx, long id, double lon, double lat, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(almacen);
        if (!double.IsFinite(lon) || Math.Abs(lon) > 180)
        {
            throw new Validacion("lon", "Longitud fuera de rango");
        }
        if (!double.IsFinite(lat) || Math.Abs(lat) > 90)
        {
            throw new Validacion("lat", "Latitud fuera de rango");
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        if (d.TipoTramite != TipoTramite.Alta)
        {
            throw new Conflicto("Solo se puede proponer una manzana desde una orden de alta");
        }
        var regiones = await tx.RegionesParaManzana(lon, lat, ct);
        await tx.Confirmar(ct);
        return regiones;
    }

    public static Task<DetalleOt> ProponerManzana(Pg almacen, Contexto ctx, IReloj reloj, long id, SolicitudManzanaOt solicitud, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(solicitud);
        var motivo = ServicioValores.MotivoPropuesta(solicitud.Motivo);
        var lote = Poligono(solicitud.Lote ?? []);
        var poligono = Poligono(solicitud.Poligono ?? []);
        return ConOt(almacen, ctx, id, new EventoOt.Trazar(), async (tx, d, actor) =>
        {
            if (d.TipoTramite != TipoTramite.Alta)
            {
                throw new Conflicto("Solo se puede proponer una manzana desde una orden de alta");
            }
            await ExigirCita(tx, d, ct); // también guarda el lote
            var v = (await ValidarEn(tx, d, [lote], ct)).Lotes[0];
            if (!v.Valida || !v.DentroMunicipio || v.Traslape is not null || v.Manzana is not null || v.SectorRural is not null)
            {
                throw new Validacion("lote", "El lote debe estar dentro del municipio, sin manzana ni traslapes");
            }
            if (await tx.PropuestaManzanaPendiente(id, ct))
            {
                throw new Conflicto("Esta orden ya tiene una propuesta de manzana pendiente");
            }
            var (datos, descripcion) = await DatosManzanaOt(tx, solicitud, poligono, ct);
            if (!await tx.ManzanaCubreLote(poligono, lote, ct))
            {
                throw new Validacion("poligono", "La manzana debe quedar dentro del municipio y cubrir el lote completo");
            }
            datos["ot_id"] = id;
            await tx.CrearPropuestaValor("manzana", datos.ToJsonString(), $"{descripcion} · orden {id}", motivo, reloj.Hoy(), actor.UsuarioId, ct);
            await tx.GuardarLotes(id, RenglonTrazo(d), [lote], ct);
        }, ct);
    }

    private static async Task<(JsonObject Datos, string Descripcion)> DatosManzanaOt(PgTx tx, SolicitudManzanaOt solicitud, string poligono, CancellationToken ct)
    {
        var region = solicitud.Region ?? "existente";
        if (region is "existente" or "ampliar")
        {
            var nombre = await tx.NombreObjetivoValor("manzana", solicitud.Objetivo, ct) ?? throw new Validacion("objetivo", "Elige una región");
            return await ServicioValores.DatosManzana(tx, solicitud.Objetivo, nombre, solicitud.Numero, poligono, region, ct);
        }
        if (region != "nueva")
        {
            throw new Validacion("region", "Elige existente, ampliar o nueva");
        }
        if (solicitud.TipoZona is not ("urbana" or "suburbana" or "rural"))
        {
            throw new Validacion("tipo_zona", "Elige urbana, suburbana o rural");
        }
        var nombreRegion = string.IsNullOrWhiteSpace(solicitud.NombreRegion) ? null : solicitud.NombreRegion.Trim();
        if (nombreRegion?.Length > 120)
        {
            throw new Validacion("nombre_region", "Escribe un nombre de hasta 120 caracteres");
        }
        if (await tx.MotivoNoRegion(null, poligono, ct) is { } motivo)
        {
            throw new Validacion("poligono", motivo);
        }
        var zona = await tx.ZonaDeRegion(solicitud.Objetivo, ct) ?? throw new Validacion("objetivo", "Elige una región");
        var datos = new JsonObject
        {
            ["numero"] = "001",
            ["geojson"] = poligono,
            ["region_nueva"] = new JsonObject { ["zona"] = zona, ["tipo_zona"] = solicitud.TipoZona, ["nombre"] = nombreRegion },
        };
        var descripcion = $"Manzana 001 en una región nueva de la zona {zona} ({solicitud.TipoZona})";
        return (datos, nombreRegion is null ? descripcion : $"{descripcion} «{nombreRegion}»");
    }

    public static Task<DetalleOt> Enviar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites =>
        ConOt(almacen, ctx, id, new EventoOt.EnviarAAutorizacion(), async (tx, d, actor) =>
        {
            var v = await ValidarEn(tx, d, Poligonos(d.Lotes()), ct);
            if (v.Problema is { } problema)
            {
                throw new Conflicto(problema);
            }
            if (!Cobro.SeProponen(d.TipoTramite) || await tx.TramiteParaActualizar(d.Resumen.TramiteFolio, ct) is not { } t)
            {
                return;
            }
            if (await FaltaParaEnviar(tx, t, ct) is { } pendiente)
            {
                throw new Conflicto(pendiente);
            }
            // #692 y #702 (ERS §14.3): pasa a «por autorizar» con el trazo, no antes.
            if (t.Estado == EstadoTramite.Pagado
                && !await tx.GuardarEstadoTramite(t, t.Transicionar(EventoTramite.EnviarTrazo, actor, null), ct))
            {
                throw CambioMientras();
            }
            // RF-MOV-08: si mide más de lo pagado, la diferencia llega al Director como propuesta de cobro.
            if (t.Tipo != TipoTramite.Alta || await tx.TramiteExento(t.Id, ct))
            {
                return;
            }
            if (tx is PgTx pg && await pg.DiferenciaPorSuperficie(t.Id, v.AreaM2, soloPagado: false, ct) is { } falta)
            {
                var conceptos = Cobro.Renglones(await pg.ConceptosVigentes(t.Tipo, ct), [falta]);
                await pg.ProponerOrden(t.Id, conceptos, Cobro.MontoOrden(conceptos), actor.UsuarioId, DateTimeOffset.UtcNow.AddHours(Pagos.ServicioPagos.VigenciaOrdenHoras), ct);
            }
        }, ct);

    public static Task<DetalleOt> Regresar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, string motivo, Action<TipoTramite> exigir, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites, IRepoDevolucion =>
        ConOt(almacen, ctx, id, new EventoOt.Regresar(motivo), async (tx, d, actor) =>
        {
            await tx.RegistrarDevolucion(d.Resumen.TramiteFolio, motivo, ct); // MIG-9 (#308): historial del caso
            if (Cobro.SeProponen(d.TipoTramite) && tx is PgTx pg && await tx.TramiteParaActualizar(d.Resumen.TramiteFolio, ct) is { } t)
            {
                // La diferencia sin pagar era de ese trazo: al corregirlo se propone otra.
                await pg.ExpirarOrdenes(t.Id, ct);
                // Lo exento que no es de oficio nunca estuvo en «pagado»: se queda por autorizar.
                if (await tx.YaPagado(t.Id, ct) && !await tx.GuardarEstadoTramite(t, t.Transicionar(EventoTramite.DevolverTrazo, actor, motivo), ct))
                {
                    throw CambioMientras();
                }
            }
        }, ct, exigir);

    /// <summary>Manzana, siguiente lote y dígito verificador para un predio nuevo.</summary>
    private static async Task<(UbicacionClave U, char Digito)> ClavePara<TTx>(TTx tx, string geojson, CancellationToken ct)
        where TTx : IRepoOrdenes
    {
        var u = await tx.UbicacionParaClave(geojson, ct) ?? throw new Conflicto("El trazo ya no cae dentro de una manzana");
        if (!u.Alcanzan(1))
        {
            throw new Conflicto(u.SinClaves(1));
        }
        ClaveCatastral clave;
        try
        {
            clave = ClaveCatastral.Componer(new PartesClave(u.Zona, "040", "0001", u.Region, u.Manzana, u.Lote, "00", "00"));
        }
        catch (ErrorValor e)
        {
            throw new Conflicto(e.Message);
        }
        return (u, clave.Valor[^1]);
    }

    /// <summary>
    /// RF-EDI-04 / RF-MOV-01..05 / ERS §7.3: el Director autoriza y todo se aplica en la misma transacción; los
    /// triggers de PostGIS revalidan cada geometría.
    /// Alta: el predio se activa con clave nueva y el titular del trámite como propietario.
    /// Fusión: los demás predios a baja y el lote menor conserva su clave con la geometría unida.
    /// Subdivisión: la madre a baja; cada lote nace con su clave y los propietarios de la madre.
    /// Baja, cambio de zona y de propietario: sin trazo.
    /// </summary>
    public static Task<DetalleOt> Autorizar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, Action<TipoTramite> exigir, string urlPublica, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites, IRepoPropiedad, IRepoAperturaMovimientos, IColaTrabajo =>
        ConOt(almacen, ctx, id, new EventoOt.Autorizar(), async (tx, d, actor) =>
        {
            var folio = d.Resumen.TramiteFolio;
            var t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
            if (d.TipoTramite is TipoTramite.Alta or TipoTramite.CambioPropietario)
            {
                // RF-CTA-13: GES y DIR ya revisaron la identificación; el titular puede pasar a ser su persona del padrón.
                if (await tx.ConfirmarIdentidad(t.Id, ct) is { } duda)
                {
                    throw new Conflicto(duda);
                }
                t = await tx.TramiteParaActualizar(folio, ct) ?? throw new NoEncontrado("trámite");
            }
            // RF-MOV-10 (#692): al bien exento nadie le revisó el documento; al autorizar, el Director lo aprueba.
            if (d.TipoTramite == TipoTramite.Alta && tx is PgTx expediente && await tx.EsDeOficio(t.Id, ct))
            {
                foreach (var doc in (await expediente.Expediente(folio, ct)).Vigentes.Where(x => x.Estado == EstadoDocumento.EnRevisionManual))
                {
                    await expediente.GuardarEstadoDocumento(doc.Id, Documentos.Aplicar(doc.Estado, new EventoDocumento.AprobarAlAutorizar(), actor), ct);
                }
            }
            if (d.TipoTramite == TipoTramite.Baja)
            {
                // RF-MOV-05: sin trazo; se revalida que siga sin adeudo.
                var ids = d.Excluir();
                if (await tx.MotivoNoMovimiento(TipoTramite.Baja, ids, ct) is { } m)
                {
                    throw new Conflicto(m);
                }
                foreach (var p in ids)
                {
                    var porque = (await tx.CausaBaja(t.Id, ct))?.Replace('_', ' ');
                    await tx.DarDeBajaPredio(t.Id, p, $"Baja de predio{(porque is null ? "" : $" ({porque})")} por el trámite {folio}", ct);
                }
                await Firmar(tx, t, actor, ct);
                return;
            }
            if (d.TipoTramite == TipoTramite.CambioZona && d.Zona is { } z)
            {
                foreach (var p in d.Excluir())
                {
                    var causa = $"Cambio de zona a {EnumBd.Texto(z.Propuesta)} por el trámite {folio}: {z.Motivo}";
                    await tx.AplicarZona(t.Id, p, z.Propuesta, causa, ct);
                }
                await Firmar(tx, t, actor, ct);
                return;
            }
            if (d.TipoTramite == TipoTramite.CambioPropietario)
            {
                // RF-MOV-02: vencido el plazo y sin oposiciones, o resueltas todas a favor del comprador.
                (d.Oposicion ?? throw new Conflicto("El trámite no tiene plazo de oposición")).PermiteAutorizar();
                if (await tx.MotivoNoCambio(t.Id, ct) is { } no)
                {
                    throw new Conflicto(no);
                }
                // #921: los dueños de antes (los mismos a quienes se avisó del plazo de oposición) se enteran de que se
                // autorizó; se leen antes de cambiar la propiedad, porque después ya no son dueños.
                var antes = await tx.AvisosOposicion(t.Id, ct);
                foreach (var p in d.Excluir())
                {
                    var causa = $"Cambio de propietario a {d.Resumen.Titular} por el trámite {folio}";
                    if (await tx.CambiarPropietario(t.Id, p, t.TitularId, causa, ct) is { } m)
                    {
                        throw new Conflicto(m);
                    }
                }
                foreach (var (correo, clave, _) in antes)
                {
                    await tx.Encolar(Correos.CambioAutorizado(correo, clave, $"{urlPublica.TrimEnd('/')}/mis-predios"), null, ct);
                }
                await Firmar(tx, t, actor, ct);
                return;
            }
            var lotes = Poligonos(d.Lotes());
            var validacion = await ValidarEn(tx, d, lotes, ct);
            if (validacion.Problema is { } problema)
            {
                throw new Conflicto(problema);
            }
            var trazo = d.Trazo() ?? throw new Conflicto("La orden no tiene predio");
            var claveTrazo = trazo.Clave ?? "";
            string? rechazo;
            switch (d.TipoTramite)
            {
                case TipoTramite.Alta:
                    {
                        // #1054: si después de enviar el plano se programó otra visita, el Director espera su resultado.
                        if (!await tx.EsDeOficio(t.Id, ct) && ReglasOrdenes.MotivoVisita(await tx.UltimaVisita(t.Id, ct)) is { } visita)
                        {
                            throw new Conflicto(visita);
                        }
                        if (tx is PgTx pg && !await tx.TramiteExento(t.Id, ct)
                            && await pg.DiferenciaPorSuperficie(t.Id, validacion.AreaM2, soloPagado: true, ct) is not null)
                        {
                            throw new Conflicto("El predio mide más de lo que se pagó: falta que se pague la diferencia");
                        }
                        if (validacion.Lotes[0].SectorRural is not null)
                        {
                            await tx.CrearSectorRural(id, ct);
                        }
                        var (u, dv) = await ClavePara(tx, lotes[0], ct);
                        rechazo = await tx.ActivarPredio(id, t.Id, trazo.PredioId, lotes[0], u, dv, null, $"Alta de predio por el trámite {folio}", ct);
                        break;
                    }
                case TipoTramite.Fusion:
                    {
                        if (await tx.MotivoNoMovimiento(TipoTramite.Fusion, d.Excluir(), ct) is { } m)
                        {
                            throw new Conflicto(m);
                        }
                        foreach (var p in d.Predios.Where(p => p.Rol == RolOt.Origen))
                        {
                            await tx.DarDeBajaPredio(t.Id, p.PredioId, $"Baja por fusión en el predio {claveTrazo} (trámite {folio})", ct);
                        }
                        rechazo = await tx.CambiarGeometriaPredio(id, t.Id, trazo.PredioId, lotes[0], $"Fusión por el trámite {folio}", ct);
                        break;
                    }
                case TipoTramite.Subdivision:
                    {
                        var madre = trazo.PredioId;
                        if (await tx.MotivoNoMovimiento(TipoTramite.Subdivision, [madre], ct) is { } m)
                        {
                            throw new Conflicto(m);
                        }
                        // EVE-2: antes de tocar nada, que alcancen las claves de cada manzana para todos sus lotes.
                        var porManzana = new Dictionary<long, (UbicacionClave U, int Lotes)>();
                        foreach (var g in lotes)
                        {
                            var u = await tx.UbicacionParaClave(g, ct) ?? throw new Conflicto("Un lote ya no cae dentro de una manzana");
                            porManzana[u.ManzanaId] = porManzana.TryGetValue(u.ManzanaId, out var x) ? (x.U, x.Lotes + 1) : (u, 1);
                        }
                        foreach (var (u, n) in porManzana.Values)
                        {
                            if (!u.Alcanzan(n))
                            {
                                throw new Conflicto(u.SinClaves(n));
                            }
                        }
                        await tx.DarDeBajaPredio(t.Id, madre, $"Baja por subdivisión (trámite {folio})", ct);
                        rechazo = null;
                        // RF-EDI-05: los lotes nuevos se numeran en espiral horaria.
                        var orden = await tx.OrdenEspiral(lotes, ct);
                        for (var k = 0; k < orden.Count && rechazo is null; k++)
                        {
                            var g = lotes[orden[k]];
                            var nuevo = await tx.NuevoLote(id, madre, g, ct);
                            var (u, dv) = await ClavePara(tx, g, ct);
                            var causa = $"Lote {k + 1} de la subdivisión de {claveTrazo} (trámite {folio})";
                            rechazo = await tx.ActivarPredio(id, t.Id, nuevo, g, u, dv, madre, causa, ct);
                        }
                        break;
                    }
                default:
                    throw new Conflicto("Este movimiento aún no se autoriza aquí");
            }
            if (rechazo is not null)
            {
                throw new Conflicto(rechazo);
            }
            await tx.GenerarPredial(t.Id, ct);
            await Firmar(tx, t, actor, ct);
            // MIG-12 (#311): lo que capturó el Gestor (destino y construcciones) pasa al predio nuevo, igual que al firmar una cédula.
            if (d.TipoTramite == TipoTramite.Alta && tx is PgTx emitido)
            {
                await emitido.AplicarCaptura(t.Id, ct);
            }
        }, ct, exigir);

    /// <summary>El movimiento aplicado deja el trámite emitido.</summary>
    private static async Task Firmar<TTx>(TTx tx, Tramite t, Actor actor, CancellationToken ct)
        where TTx : IRepoTramites
    {
        var cambio = t.Transicionar(EventoTramite.Firmar, actor, null);
        if (!await tx.GuardarEstadoTramite(t, cambio, ct))
        {
            throw CambioMientras();
        }
    }

    // ---------------------------------------------------------------------
    // Cambio de propietario (RF-MOV-02): el comprador lo pide con la clave catastral, el propietario
    // vigente puede oponerse en su plazo y el Director resuelve la controversia.
    // ---------------------------------------------------------------------

    /// <summary>
    /// RF-MOV-11: el solicitante pide el cambio sobre un predio que no ve. La respuesta es la misma exista o no la
    /// clave, y el predio no se bloquea hasta que el Gestor valida el documento.
    /// </summary>
    public static async Task<DetalleTramite> SolicitarCambioPropietario<TTx>(IAlmacen<TTx> almacen, IReloj reloj, Contexto ctx, DatosCambio c, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoTramites, IRepoPropiedad, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(c);
        var actor = ctx.ExigirActor();
        var valida = ClaveDe(new string([.. c.Clave.Where(x => !char.IsWhiteSpace(x))]));
        if (c.Porcentaje is <= 0 or > 100 || decimal.Round(c.Porcentaje, 2) != c.Porcentaje)
        {
            throw new Validacion("porcentaje", "Va de 0.01 a 100, con dos decimales");
        }
        var transmite = c.Transmite?.Trim().ToUpperInvariant() is { Length: > 0 } x ? x : null;
        if (c.Porcentaje < 100 && transmite is null)
        {
            throw new Validacion("transmite", "Escribe la CURP o el RFC de quien te transmite su parte");
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        // RF-CTA-16: antes de buscar predios, que la RLS oculta a la cuenta sin validar (sería un 404 sin motivo).
        await tx.ExigirIdentidad(actor, ct);
        // #641: nadie se transmite a sí mismo. Se compara con sus propios datos, así que no revela nada del predio.
        if (transmite is not null && await tx.EsDeQuienPide(transmite, ct))
        {
            throw new Validacion("transmite", "Escribe la CURP o el RFC de quien te transmite su parte, no los tuyos");
        }
        // #637: dos solicitudes del mismo cambio a la vez ya no crean dos trámites.
        await tx.BloquearPredio($"clave:{valida.Valor}", ct);
        var r = await tx.PredioParaCambio(valida.Valor, transmite, ct) switch
        {
            PredioCompra.Recibida ok => ok,
            PredioCompra.NoSePuede n => throw new Conflicto(n.Motivo),
            _ => throw new NoEncontrado("predio"),
        };
        var d = await CrearYDetallar(tx, reloj, TipoTramite.CambioPropietario, actor.UsuarioId, actor.PersonaId, r.Predio is { } p ? [p] : [], ct);
        await tx.GuardarDatosCambio(d.Resumen.Folio, valida.Valor, c.Motivo, c.Porcentaje, r.Transmite, ct);
        // Los documentos que se piden dependen del motivo.
        d = await tx.DetalleTramite(d.Resumen.Folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }

    private static ClaveCatastral ClaveDe(string texto)
    {
        try
        {
            return ClaveCatastral.Nueva(texto);
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("clave", e);
        }
    }

    public static async Task<IReadOnlyList<OposicionPendiente>> Pendientes<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPropiedad
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var v = await tx.OposicionesPendientes(ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>El propietario vigente se opone dentro del plazo; el predio pasa a controversia.</summary>
    public static async Task Oponerse<TTx>(IAlmacen<TTx> almacen, Contexto ctx, string folio, string motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPropiedad
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(motivo);
        var m = motivo.Trim();
        // Como Rust (`chars().count()`): se cuentan caracteres Unicode, no unidades UTF-16.
        var largo = m.EnumerateRunes().Count();
        if (largo < 10)
        {
            throw new Validacion("motivo", "Explica por qué te opones (mínimo 10 caracteres)");
        }
        if (largo > 2000)
        {
            throw new Validacion("motivo", "Máximo 2000 caracteres");
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        switch (await tx.Oponerse(folio, m, ct))
        {
            case null:
                break;
            case "no_encontrado":
                throw new NoEncontrado("trámite");
            case var otro:
                throw new Conflicto(otro);
        }
        await tx.Confirmar(ct);
    }

    /// <summary>
    /// El Director resuelve una oposición. A favor del comprador: la orden sigue por autorizar y, si no queda otra sin
    /// resolver, el predio vuelve a activo. A favor del propietario: la orden se cancela y el trámite se rechaza con el motivo.
    /// </summary>
    public static async Task<DetalleOt> Resolver<TTx>(IAlmacen<TTx> almacen, Contexto ctx, long id, long? oposicionId, AFavor aFavor, string motivo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoOrdenes, IRepoTramites, IRepoPropiedad
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(ctx);
        var actor = ctx.ExigirActor();

        async Task ResolverEn(TTx tx, DetalleOt d)
        {
            if (d.TipoTramite != TipoTramite.CambioPropietario)
            {
                throw new Conflicto("Solo los cambios de propietario tienen controversia");
            }
            var t = await tx.TramiteParaActualizar(d.Resumen.TramiteFolio, ct) ?? throw new NoEncontrado("trámite");
            var oposicion = await tx.OposicionParaResolver(t.Id, ct) ?? throw new Conflicto("No hay una controversia por resolver");
            await tx.GuardarResolucion(oposicion.PorResolver(oposicionId).Resolver(aFavor, motivo), actor.UsuarioId, ct);
            if (aFavor == AFavor.Comprador && oposicion.Presentadas.Count(x => x.AFavor is null) > 1)
            {
                return; // #639: queda otra oposición por resolver; el predio sigue en controversia.
            }
            foreach (var p in d.Predios)
            {
                // #1064: otro heredero puede tener su propia oposición; el predio sigue en controversia hasta la última.
                await tx.BloquearPredio($"predio:{p.PredioId.Valor}", ct);
                if (await tx.OtraControversia(t.Id, p.PredioId, ct))
                {
                    continue;
                }
                var estado = EnumBd.TryParse<EstadoPredio>(p.Estado, out var e) ? e : throw new Validacion("predio", "estado de predio desconocido");
                await tx.CambiarEstadoPredio(p.PredioId, ReglasPredio.Aplicar(estado, EventoPredio.Resolver, actor), ct);
            }
        }

        if (aFavor == AFavor.Propietario)
        {
            return await ConOt(almacen, ctx, id, new EventoOt.Cancelar(motivo), async (tx, d, a) =>
            {
                await ResolverEn(tx, d);
                var t = await tx.TramiteParaActualizar(d.Resumen.TramiteFolio, ct) ?? throw new NoEncontrado("trámite");
                var cambio = t.Transicionar(EventoTramite.Denegar, a, motivo);
                if (!await tx.GuardarEstadoTramite(t, cambio, ct))
                {
                    throw CambioMientras();
                }
            }, ct);
        }
        await using var tx = await almacen.Iniciar(ctx, ct);
        var d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        await ResolverEn(tx, d);
        d = await tx.DetalleOrdenTrabajo(id, ct) ?? throw SinOrden();
        await tx.Confirmar(ct);
        return d;
    }


}
