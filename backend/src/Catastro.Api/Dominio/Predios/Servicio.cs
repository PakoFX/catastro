using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;

namespace Catastro.Api.Dominio.Predios;

/// <summary>
/// Casos de uso de predios y mapa (portado de dominio/predios/servicio.rs). Cada uno en una transacción con RLS:
/// la base decide qué predios ve el actor; aquí solo se traduce «no lo veo» a 404.
/// </summary>
public static class ServicioPredios
{
    /// <summary>RF-VIN-03 / RF-MAP-03: predios propios o vinculados (ciudadano) o del instrumento (notaría).</summary>
    public static async Task<IReadOnlyList<PredioMio>> Mios<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        await tx.ExigirIdentidad(ctx.ExigirActor(), ct);
        var mios = await tx.MisPredios(ct);
        await tx.Confirmar(ct);
        return mios;
    }

    public static async Task<FichaPredio> Ficha<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid uuid, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var ficha = await tx.FichaPredio(uuid, ct) ?? throw new NoEncontrado("predio");
        await tx.Confirmar(ct);
        return ficha;
    }

    /// <summary>RF-MAP-04: búsqueda del personal, paginada.</summary>
    public static async Task<Pagina<PredioEncontrado>> Buscar<TTx>(IAlmacen<TTx> almacen, Contexto ctx, FiltroPredios filtro, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var pagina = await tx.BuscarPredios(filtro, ct);
        await tx.Confirmar(ct);
        return pagina;
    }

    /// <summary>Una geometría (<paramref name="uuid"/>) o todas las visibles (<c>null</c>, solo ciudadano y notaría).</summary>
    public static async Task<IReadOnlyList<GeometriaPredio>> Geometrias<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Guid? uuid, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var geos = await tx.GeometriasPredios(uuid, ct);
        await tx.Confirmar(ct);
        return uuid is not null && geos.Count == 0 ? throw new NoEncontrado("predio") : geos;
    }

    public static async Task<TeselaMvt> Tesela<TTx>(IAlmacen<TTx> almacen, Contexto ctx, Tesela t, string? fondo,
        CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var mvt = await tx.TeselaPredios(t, fondo, ct);
        await tx.Confirmar(ct);
        return mvt;
    }

    public static async Task<long> VersionMapa<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var v = await tx.VersionMapa(ct);
        await tx.Confirmar(ct);
        return v;
    }

    public static async Task<IReadOnlyList<Colonia>> Colonias<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        await using var tx = await almacen.Iniciar(ctx, ct);
        var colonias = await tx.ColoniasMapa(ct);
        await tx.Confirmar(ct);
        return colonias;
    }

    /// <summary>RF-VIN-05: predios a la CURP o RFC de la cuenta que aún no ve; se vinculan con el folio.</summary>
    public static async Task<(string? Identificador, IReadOnlyList<PredioSugerido> Predios)> Sugerencias<TTx>(IAlmacen<TTx> almacen, Contexto ctx, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios
    {
        ArgumentNullException.ThrowIfNull(almacen);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        await tx.ExigirIdentidad(actor, ct);
        var r = await tx.PrediosSugeridos(ct);
        await tx.Confirmar(ct);
        return r;
    }

    /// <summary>
    /// RF-VIN-01/02: vincula por CURP/RFC del propietario + folio del último recibo predial. Cada intento queda
    /// registrado; 5 fallidos en una hora bloquean. El intento fallido se confirma (cuenta para el bloqueo)
    /// aunque la respuesta sea error. #638: si los datos son de otra persona, a la persona moral se le pide permiso al
    /// dueño y regresa <c>null</c>; como al seguir un predio ajeno (RF-MOR-03), no se muestra nada hasta que acepte.
    /// #959: un ciudadano no ve predios de otras personas: con datos ajenos recibe la misma respuesta que con un folio
    /// que no coincide, y cuenta como intento fallido.
    /// </summary>
    public static async Task<PredioMio?> Vincular<TTx>(IAlmacen<TTx> almacen, IReloj reloj, string urlPublica, Contexto ctx, IdPropietario propietario, string folioRecibo, CancellationToken ct = default)
        where TTx : ITransaccion, IRepoPredios, IColaTrabajo
    {
        ArgumentNullException.ThrowIfNull(almacen);
        ArgumentNullException.ThrowIfNull(reloj);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(folioRecibo);
        var actor = ctx.ExigirActor();
        await using var tx = await almacen.Iniciar(ctx, ct);
        await tx.ExigirIdentidad(actor, ct);
        // EVE-10: el conteo toma un candado por cuenta; los intentos simultáneos se forman y no pasan del máximo.
        var desde = reloj.Ahora().AddMinutes(-ReglasPredio.VentanaVincularMin);
        ReglasPredio.PuedeIntentarVincular(await tx.IntentosFallidosVinculacion(actor.UsuarioId, desde, ct));

        if (await tx.PredioParaVincular(propietario, folioRecibo.Trim(), ct) is not { } candidato)
        {
            await NoCoincide(tx, actor, ct);
            throw new Validacion("folio_recibo", NoCoincideMensaje(actor));
        }
        // RF-CTA-13: conocer el folio de un recibo propio prueba la identidad de quien ya estaba en el padrón.
        var declaro = await tx.DeclaroSer(actor.UsuarioId, candidato.PropietarioId, ct);
        if (declaro is null && !await tx.EsMiPersona(candidato.PropietarioId, ct))
        {
            // Ya lo ve (es copropietario, o el dueño ya aceptó): no hay nada que pedir.
            var visto = await tx.MiPredio(candidato.PredioId, ct);
            if (visto is null && actor.Rol == Rol.Ciudadano)
            {
                // #959: sin revelar que el predio existe.
                await NoCoincide(tx, actor, ct);
                throw new Validacion("folio_recibo", NoCoincideMensaje(actor));
            }
            if (visto is null)
            {
                var (no, avisos) = await tx.PedirVinculo(propietario, folioRecibo.Trim(), ct);
                if (no is not null)
                {
                    throw new Conflicto(no);
                }
                foreach (var (correo, clave) in avisos)
                {
                    await tx.Encolar(Correos.PermisoDeVinculo(correo, clave, $"{urlPublica.TrimEnd('/')}/mis-predios"), null, ct);
                }
            }
            await tx.RegistrarIntentoVinculacion(actor.UsuarioId, true, ct);
            await tx.Confirmar(ct);
            return visto;
        }
        await tx.VincularPredio(actor.PersonaId, candidato, ct);
        if (declaro is var (declarado, padron))
        {
            if (!Nombres.Coinciden(declarado, padron))
            {
                throw new Conflicto("Tu nombre no coincide con el del padrón; pide al Gestor que valide tu identidad");
            }
            if (await tx.ProbarIdentidad(actor.UsuarioId, ct) is { } motivo)
            {
                throw new Conflicto(motivo);
            }
        }
        await tx.RegistrarIntentoVinculacion(actor.UsuarioId, true, ct);
        var predio = await tx.MiPredio(candidato.PredioId, ct) ?? throw new NoEncontrado("predio");
        await tx.Confirmar(ct);
        return predio;
    }

    /// <summary>#1066: el ciudadano no puede cambiar su CURP o RFC; solo se le pide revisar el folio.</summary>
    private static string NoCoincideMensaje(Actor actor) => actor.Rol == Rol.Ciudadano
        ? "No encontramos un predio con ese folio y tu CURP o RFC. Revisa el folio del último recibo"
        : "Los datos no coinciden con ningún predio. Revisa la CURP/RFC y el folio del último recibo";

    /// <summary>El intento fallido se confirma aunque la respuesta sea error: cuenta para el bloqueo.</summary>
    private static async Task NoCoincide<TTx>(TTx tx, Actor actor, CancellationToken ct)
        where TTx : ITransaccion, IRepoPredios
    {
        await tx.RegistrarIntentoVinculacion(actor.UsuarioId, false, ct);
        await tx.Confirmar(ct);
    }
}
