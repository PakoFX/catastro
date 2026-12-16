using System.Globalization;
using System.Security.Cryptography;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Puertos;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Predios;

/// <summary>
/// Predios, vinculación y mapa (RF-VIN, RF-MAP). Quién ve qué lo decide RLS en la base (<c>cartografia.predio</c>);
/// aquí solo se exige el permiso de la ruta. Un predio ajeno responde 404, no 403, para no revelar que existe.
/// Portado de dominio/predios/mod.rs.
/// </summary>
public sealed class PrediosModulo : IModulo
{
    private static readonly string[] VerPredios = ["predio:ver:todos", "predio:ver:instrumento", "predio:ver:propios"];
    private static readonly string[] VerMios = ["predio:ver:propios", "predio:ver:instrumento"];
    private const string GeoJson = "application/geo+json";
    private const string Mvt = "application/vnd.mapbox-vector-tile";

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var predios = api.MapGroup("/predios");
        var mapa = api.MapGroup("").WithTags("mapa");

        predios.MapGet("/mios", MisPredios).WithName("mis_predios").WithTags("predios")
            .WithSummary("Predios propios o vinculados (ciudadano) o del instrumento (notaría).")
            .WithDescription("Permiso: `predio:ver:propios` o `predio:ver:instrumento`.")
            .ProducesProblem(401).ProducesProblem(403);
        predios.MapGet("/mios/geometria", MisGeometrias).WithName("mis_geometrias").WithTags("mapa")
            .WithSummary("Geometrías de mis predios en una sola respuesta (ERS §10.1). Los modelos 3D se sirven en teselas MVT.")
            .Produces<ColeccionPredios>(200, GeoJson).ProducesProblem(401).ProducesProblem(403);
        predios.MapGet("", Buscar).WithName("buscar").WithTags("predios")
            .WithSummary("Búsqueda del personal por clave (prefijo), titular, calle o colonia (RF-MAP-04).")
            .WithDescription("Filtros opcionales por zona, uso y tipo de registro. Permiso: `predio:ver:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        predios.MapGet("/{uuid}", Ficha).WithName("ficha").WithTags("predios")
            .WithSummary("Ficha del predio. Un predio que el actor no puede ver responde 404.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        predios.MapGet("/{uuid}/historial", Historial).WithName("historial_predio").WithTags("predios")
            .WithSummary("RF-MOV-12: dueños anteriores y movimientos del predio. Lo ve quien ve el predio.")
            .WithDescription("El personal (`predio:ver:todos`) lo ve completo. El ciudadano ve abreviado el nombre de los demás "
                + "dueños, el folio solo de sus trámites y, de los movimientos ajenos, solo los emitidos.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        predios.MapGet("/{uuid}/geometria", Geometria).WithName("geometria").WithTags("mapa")
            .WithSummary("Geometría GeoJSON de un predio (para acercar y resaltar).")
            .Produces<GeoPredio>(200, GeoJson).ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        predios.MapGet("/vincular/sugerencias", Sugerencias).WithName("sugerencias_vinculacion").WithTags("predios")
            .WithSummary("Predios a la CURP o RFC de la cuenta que aún no ve (RF-VIN-05). Datos mínimos, sin acceso.")
            .WithDescription("Se vinculan con el folio del último recibo predial. Permiso: `predio:vincular:propios`.")
            .ProducesProblem(401).ProducesProblem(403);
        predios.MapPost("/vincular", Vincular).WithName("vincular").WithTags("predios")
            .WithSummary("Vincula un predio con la CURP o RFC del propietario y el folio del último recibo predial (RF-VIN-01/02).")
            .WithDescription("Con los datos de otra persona responde 202 y le pide permiso al dueño. 5 intentos fallidos en una hora bloquean. Permiso: `predio:vincular:propios`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422).ProducesProblem(429);
        mapa.MapGet("/tiles/predios/{z}/{x}/{y}", TeselaPredios).WithName("tesela")
            .WithSummary("Tesela vectorial (MVT) de predios, filtrada por RLS según el rol.")
            .WithDescription("Plano incluye la capa `cuerpos` desde z13. "
                + "Incluye `id` (uuid), `categoria`, `base` y `alto` en metros. "
                + "Área geométrica mínima de 400 m² en z13 y 175 m² en z14. "
                + "Desde z15, capa `predios` con `id` (uuid), `clave_catastral`, `uso`, `estado`, `categoria`, `niveles` y `variante`, sin datos personales. "
                + "En z13, z14 y z15 se priorizan por área hasta 3000, 2000 y 750 lotes, respectivamente. "
                + "El extent MVT es 512 en z13 y z14, 1024 en z15 y 4096 desde z16. "
                + "Satelital incluye desde z13 la capa `partes` con `id`, `categoria`, `parte`, `base` y `alto` en metros, `material` y `variante` (RF-MAP-07, migración 0053). De z13 a z15 lleva las piezas precalculadas de los conjuntos y un cuerpo por lote dentro de su retiro. "
                + "El nivel medio incluye franjas de ventanas en torres y el frente principal, pretil y tinaco de casas cuando caben. "
                + "En z16 y z17, los lotes fuera del cupo de detalle en vivo reciben un cuerpo dentro de `partes`. "
                + "Desde z18 se añaden detalles secundarios. Si se omite `fondo` se incluyen ambas capas conforme al zoom. Los baldíos carecen de piezas. "
                + "Vacía debajo de z13 (ERS §10.1). La ruta acepta `{y}.mvt`.")
            .Produces<byte[]>(200, Mvt).Produces(304).ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        mapa.MapGet("/colonias", Colonias).WithName("colonias")
            .WithSummary("Colonias con su caja envolvente, para el buscador y para acercar el mapa. Público.");
        mapa.MapGet("/colonias/en-punto", ColoniaEnPunto).WithName("colonia_en_punto")
            .WithSummary("RF-MOV-01: la colonia de un punto (la que lo contiene o la que pasa a 50 m o menos), para llenarla sola al marcar el terreno. 404 si no cae en ninguna; 422 si está fuera del municipio. Público.")
            .ProducesProblem(404).ProducesProblem(422);
        mapa.MapGet("/manzanas/en-punto", ManzanaEnPunto).WithName("manzana_en_punto")
            .WithSummary("La manzana de un punto (la que lo contiene o la que queda a 15 m o menos), para llenarla sola al marcar el terreno en el alta. Público.")
            .ProducesProblem(404).ProducesProblem(422);
        mapa.MapGet("/calles/cercanas", CallesCercanas).WithName("calles_cercanas")
            .WithSummary("#506: calles del catálogo a 400 m o menos de un punto, de la más cercana a la más lejana. Público.")
            .ProducesProblem(422);
    }

    /// <summary>Exige el primero de los permisos que tenga la sesión (con TOTP si es personal).</summary>
    private static void ExigirAlguno(Sesion s, string[] permisos) => s.Exigir(permisos.FirstOrDefault(s.Tiene) ?? permisos[0]);

    /// <summary>Un uuid mal formado es 404, como el rechazo del <c>Path</c> en Rust.</summary>
    private static Guid Uuid(string texto) => Guid.TryParse(texto, out var u) ? u : throw new NoEncontrado("predio");

    private static async Task<Ok<MiPredio[]>> MisPredios(Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, VerMios);
        var mios = await ServicioPredios.Mios(pg, s.Ctx, ct);
        return TypedResults.Ok(mios.Select(MiPredio.De).ToArray());
    }

    private static async Task<IResult> MisGeometrias(Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, VerMios);
        var geos = await ServicioPredios.Geometrias(pg, s.Ctx, null, ct);
        return Results.Json(ColeccionPredios.Nueva([.. geos.Select(GeoPredio.De)]), contentType: GeoJson);
    }

    private static async Task<Ok<PaginaPredios>> Buscar([AsParameters] ConsultaPredios c, Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("predio:ver:todos");
        var p = await ServicioPredios.Buscar(pg, s.Ctx, c.Filtro(), ct);
        return TypedResults.Ok(new PaginaPredios([.. p.Elementos.Select(PredioBuscado.De)], p.Total));
    }

    private static async Task<Ok<FichaPredioDto>> Ficha(string uuid, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, VerPredios);
        return TypedResults.Ok(FichaPredioDto.De(await ServicioPredios.Ficha(pg, s.Ctx, Uuid(uuid), ct)));
    }

    private static async Task<Ok<HistorialPredio>> Historial(string uuid, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, VerPredios);
        return TypedResults.Ok(await ServicioHistorial.Consultar(pg, s.Ctx, Uuid(uuid), s.Tiene("predio:ver:todos"), ct));
    }

    private static async Task<IResult> Geometria(string uuid, Sesion s, Pg pg, CancellationToken ct)
    {
        ExigirAlguno(s, VerPredios);
        var geos = await ServicioPredios.Geometrias(pg, s.Ctx, Uuid(uuid), ct);
        return Results.Json(GeoPredio.De(geos[^1]), contentType: GeoJson);
    }

    private static async Task<Ok<SugerenciasVinculacion>> Sugerencias(Sesion s, Pg pg, CancellationToken ct)
    {
        s.Exigir("predio:vincular:propios");
        var (identificador, predios) = await ServicioPredios.Sugerencias(pg, s.Ctx, ct);
        return TypedResults.Ok(new SugerenciasVinculacion(identificador, [.. predios.Select(PredioSugeridoDto.De)]));
    }

    private static async Task<Results<Ok<MiPredio>, Accepted>> Vincular(SolicitudVinculacion solicitud, Sesion s, Pg pg, IReloj reloj, Configuracion config, CancellationToken ct)
    {
        s.Exigir("predio:vincular:propios");
        var (propietario, folio) = solicitud.Validar();
        return await ServicioPredios.Vincular(pg, reloj, config.UrlPublica, s.Ctx, propietario, folio, ct) is { } predio
            ? TypedResults.Ok(MiPredio.De(predio))
            : TypedResults.Accepted((string?)null);
    }

    /// <param name="ifNoneMatch">ETag de una respuesta anterior.</param>
    private static async Task<IResult> TeselaPredios(
        string z,
        string x,
        string y,
        [FromQuery] string? fondo,
        [FromHeader(Name = "If-None-Match")] string? ifNoneMatch,
        Sesion s,
        Pg pg,
        CacheTeselas cache,
        HttpResponse res,
        CancellationToken ct)
    {
        ExigirAlguno(s, VerPredios);
        // Como el `Path<(u8, u32, String)>` de Rust: z o x que no son números de su tipo, 422 en `z`.
        if (!byte.TryParse(z, NumberStyles.None, CultureInfo.InvariantCulture, out var zoom)
            || !uint.TryParse(x, NumberStyles.None, CultureInfo.InvariantCulture, out var columna))
        {
            throw new Validacion("z", "La tesela no existe");
        }
        var fila = y.EndsWith(".mvt", StringComparison.Ordinal) ? y[..^4] : y;
        if (!uint.TryParse(fila, NumberStyles.None, CultureInfo.InvariantCulture, out var renglon))
        {
            throw new Validacion("y", "La tesela no existe");
        }
        if (fondo is not (null or "plano" or "satelital"))
        {
            throw new Validacion("fondo", "Elige plano o satelital");
        }
        var t = Tesela.Nueva(zoom, columna, renglon);

        // Gestor y Director ven la misma tesela: se arma una vez por versión del mapa (#260).
        var compartida = CacheTeselas.Compartida(s.Ctx);
        CacheTeselas.Entrada? entrada = null;
        if (!compartida || !cache.Buscar(await ServicioPredios.VersionMapa(pg, s.Ctx, ct), t, fondo, out entrada))
        {
            var tesela = await ServicioPredios.Tesela(pg, s.Ctx, t, fondo, ct);
            // El ETag sale del contenido: cada rol/usuario ve otra tesela, por eso `private` y `Vary: Cookie`.
            entrada = new(tesela.Mvt, $"\"{Convert.ToHexStringLower(SHA256.HashData(tesela.Mvt).AsSpan(0, 12))}\"");
            if (compartida)
            {
                cache.Guardar(tesela.Version, t, fondo, entrada);
            }
        }

        res.Headers.CacheControl = "private, max-age=60";
        res.Headers.Vary = "Cookie";
        res.Headers.ETag = entrada!.Etag;
        if (ifNoneMatch is not null && ifNoneMatch.Split(',').Any(e => e.Trim() == entrada.Etag))
        {
            return Results.StatusCode(304);
        }
        return Results.Bytes(entrada.Mvt, Mvt);
    }

    private static async Task<Ok<CalleCercana[]>> CallesCercanas(double lng, double lat, Anonimo a, Pg pg, CancellationToken ct)
    {
        // Coatzacoalcos y alrededores: fuera de esta caja no hay calles en el catálogo.
        if (lng is < -95.5 or > -93.5 || lat is < 17 or > 19)
        {
            throw new Validacion("lng", "El punto está fuera del municipio");
        }
        await using var tx = await pg.Iniciar(a.Ctx, ct);
        var calles = await tx.CallesCercanas(lng, lat, ct);
        await tx.Confirmar(ct);
        return TypedResults.Ok(calles.ToArray());
    }

    private static async Task<Ok<ColoniaMapa>> ColoniaEnPunto(double lng, double lat, Anonimo a, Pg pg, CancellationToken ct)
    {
        if (!double.IsFinite(lng) || !double.IsFinite(lat) || lng is < -95.5 or > -93.5 || lat is < 17 or > 19)
        {
            throw new Validacion("lng", "El punto está fuera del municipio");
        }
        await using var tx = await pg.Iniciar(a.Ctx, ct);
        // #1139: 422 fuera del municipio (no se puede pedir el alta) y 404 dentro pero sin colonia (sí se puede).
        if (!await tx.EnMunicipio(lng, lat, ct))
        {
            throw new Validacion("lng", Ordenes.ServicioOrdenes.FueraDelMunicipio);
        }
        var c = await tx.ColoniaDelPunto(lng, lat, null, ct) ?? throw new NoEncontrado("colonia");
        await tx.Confirmar(ct);
        return TypedResults.Ok(ColoniaMapa.De(c));
    }

    private static async Task<Ok<ManzanaEnPunto>> ManzanaEnPunto(double lng, double lat, Anonimo a, Pg pg, CancellationToken ct)
    {
        if (!double.IsFinite(lng) || !double.IsFinite(lat) || lng is < -95.5 or > -93.5 || lat is < 17 or > 19)
        {
            throw new Validacion("lng", "El punto está fuera del municipio");
        }
        await using var tx = await pg.Iniciar(a.Ctx, ct);
        var numero = await tx.ManzanaDelPunto(lng, lat, ct) ?? throw new NoEncontrado("manzana");
        await tx.Confirmar(ct);
        return TypedResults.Ok(new ManzanaEnPunto(numero));
    }

    private static async Task<Ok<ColoniaMapa[]>> Colonias(Anonimo a, Pg pg, HttpResponse res, CancellationToken ct)
    {
        var cs = await ServicioPredios.Colonias(pg, a.Ctx, ct);
        res.Headers.CacheControl = "public, max-age=3600";
        return TypedResults.Ok(cs.Select(ColoniaMapa.De).ToArray());
    }
}
