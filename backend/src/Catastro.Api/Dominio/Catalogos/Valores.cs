using System.Globalization;
using System.Text.Json.Nodes;
using Catastro.Api.Dominio.Ordenes;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Ordenes;
using Catastro.Core.Puertos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Catalogos;

public sealed record OpcionValor(long Id, string Nombre, string? Detalle);

/// <summary>RF-VAL-01: una calle dentro de su colonia, encontrada por su nombre para proponerle valor de suelo.</summary>
/// <param name="Tramo">Un tramo de la calle: es lo que se manda en la propuesta.</param>
/// <param name="ValorMin">El menor valor vigente por m² de sus tramos, en texto decimal (null si ninguno tiene).</param>
/// <param name="ValorMax">El mayor valor vigente por m² de sus tramos.</param>
/// <param name="Tramos">Cuántos tramos tiene la calle en esa colonia.</param>
/// <param name="Caja">[oeste, sur, este, norte] de la calle en esa colonia, para acercar el mapa.</param>
public sealed record CalleBuscada(
    long Tramo, long CalleId, long? ColoniaId, string Nombre, string? Colonia, string? ValorMin, string? ValorMax, int Tramos,
    IReadOnlyList<double> Caja);

/// <summary>De dónde elegir al proponer.</summary>
/// <param name="Tipologias">Con su valor vigente por m².</param>
/// <param name="Regiones">Con su zona actual.</param>
public sealed record CatalogoValores(
    IReadOnlyList<OpcionValor> Colonias,
    IReadOnlyList<OpcionValor> Tipologias,
    IReadOnlyList<OpcionValor> Regiones,
    IReadOnlyList<string> Servicios);

/// <param name="Tipo"><c>suelo</c>, <c>construccion</c>, <c>zona</c>, <c>servicio</c> o <c>manzana</c>.</param>
/// <param name="Objetivo">Id de la colonia (suelo y servicio), de la tipología (construcción) o de la región (zona y manzana).
/// En una manzana es opcional: sin él, la región se deduce del polígono (#696). En suelo por calle es opcional: se deduce de <paramref name="Tramo"/>.</param>
/// <param name="ValorM2">Valor por m² (suelo y construcción).</param>
/// <param name="TipoZona"><c>urbana</c>, <c>suburbana</c> o <c>rural</c> (zona).</param>
/// <param name="Servicio">Servicio de la colonia (servicio).</param>
/// <param name="Disponible">Si hay o no el servicio.</param>
/// <param name="Numero">Número de la manzana, de 1 a 999.</param>
/// <param name="Poligono">Vértices <c>[longitud, latitud]</c> de la manzana.</param>
/// <param name="Desde">Desde cuándo vale; hoy o después.</param>
/// <param name="Tramo">Solo suelo: id de un tramo de calle para proponer el valor únicamente para esa calle dentro de su colonia.</param>
public sealed record SolicitudValor(
    string Tipo,
    long? Objetivo,
    string? ValorM2,
    string? TipoZona,
    string? Servicio,
    bool? Disponible,
    int? Numero,
    double[][]? Poligono,
    DateOnly Desde,
    string Motivo,
    long? Tramo = null);

/// <param name="Afectados">Predios que cambian si se aprueba.</param>
/// <param name="Estado"><c>por_autorizar</c>, <c>aprobada</c>, <c>devuelta</c>, <c>rechazada</c> o <c>anulada</c>.</param>
/// <param name="MotivoDecision">Por qué se devolvió, rechazó o anuló.</param>
/// <param name="Mia">La propuso quien pregunta: no la puede decidir.</param>
/// <param name="Poligono">Manzana: su contorno <c>[lng, lat]</c>, para verla en el mapa antes de decidir (#490).</param>
/// <param name="Lote">Manzana propuesta desde una orden de alta: el lote que la originó.</param>
/// <param name="RegionId">Manzana: la región (id de las teselas) donde quedaría.</param>
/// <param name="Anulable">Valor de suelo o de construcción aprobado que aún no entra en vigor: el Director lo puede anular (#696).</param>
/// <param name="Actual">Por autorizar: lo que rige hoy para lo mismo («$1,200.00 por m²», «zona urbana», «44 de 53 tramos con el servicio»).</param>
/// <param name="PropuestaPor">Quién la propuso.</param>
/// <param name="Correccion">#1210: solo en una propuesta devuelta de quien pregunta (suelo, construcción, zona o servicio): lo que propuso, para corregirlo y proponerlo de nuevo.</param>
public sealed record PropuestaValor(
    long Id,
    string Tipo,
    string Descripcion,
    string Motivo,
    DateOnly Desde,
    int Afectados,
    string Estado,
    string? MotivoDecision,
    bool Mia,
    DateTimeOffset PropuestaEn,
    double[][]? Poligono = null,
    double[][]? Lote = null,
    long? RegionId = null,
    bool Anulable = false,
    string? Actual = null,
    string? PropuestaPor = null,
    CorreccionValor? Correccion = null);

/// <summary>#1210: lo que el Gestor propuso, tal como lo pide <see cref="SolicitudValor"/>, para llenar el formulario otra vez.</summary>
/// <param name="Objetivo">Colonia (suelo o servicio), tipología (construcción) o región (zona).</param>
/// <param name="Calle">Valor de suelo por calle: la calle dentro de su colonia, como la da la búsqueda.</param>
public sealed record CorreccionValor(long Objetivo, string? ValorM2, string? TipoZona, string? Servicio, bool? Disponible, CalleBuscada? Calle);

/// <param name="Decision"><c>aprueba</c>, <c>devuelve</c> o <c>rechaza</c>.</param>
public sealed record DecisionValor(string Decision, string? Motivo);

/// <param name="Motivo">Por qué se anula, en 5 a 2000 caracteres.</param>
public sealed record AnulacionValor(string Motivo);

/// <summary>RF-VAL-01: el Gestor propone zonas, manzanas, servicios y valores; el Director aprueba. Hasta entonces nada cambia.</summary>
public sealed class ValoresModulo : IModulo
{
    private const string Proponer = "valor:proponer:todos";
    private const string Autorizar = "valor:autorizar:todos";

    public static void Registrar(IServiceCollection servicios)
    {
        servicios.AddSingleton<ServicioValores>();
        servicios.AddSingleton<ServicioManzanas>();
        servicios.AddSingleton<Catastro.Api.Trabajos.IManejadorTrabajo, ManejadorRefrescarServicios>();
    }

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/valores").WithTags("administracion");
        g.MapGet("/catalogo", Catalogo).WithName("catalogo_valores")
            .WithSummary("Colonias, tipologías, regiones y servicios para proponer. Permiso `valor:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("/calles", BuscarCalles).WithName("calles_valor")
            .WithSummary("Calles cuyo nombre contiene el texto (sin importar acentos), una por colonia; hasta 20. Permiso `valor:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapGet("/regiones-manzana", RegionesManzana).WithName("regiones_manzana")
            .WithSummary("Regiones por distancia al punto y números de manzana disponibles. Permiso `valor:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/propuestas-manzana", ProponerManzana).WithName("proponer_manzana")
            .WithSummary("Propone una manzana sin orden de trabajo. Permiso `valor:proponer:todos`.")
            .WithDescription("El Director autoriza la manzana junto con la ampliación de hasta 1 km o la región nueva.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/propuestas", Listar).WithName("propuestas_valor")
            .WithSummary("Propuestas de zonas y valores, de la más reciente a la más vieja.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/propuestas", Crear).WithName("proponer_valor")
            .WithSummary("El Gestor propone un cambio y ve cuántos predios afecta. Permiso `valor:proponer:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/propuestas/{id:long}/decision", Decidir).WithName("decidir_valor")
            .WithSummary("El Director aprueba (se aplica), devuelve o rechaza. Permiso `valor:autorizar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/propuestas/{id:long}/anulacion", Anular).WithName("anular_valor")
            .WithSummary("El Director anula un valor de suelo o de construcción aprobado que aún no entra en vigor; el anterior sigue. Permiso `valor:autorizar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<CatalogoValores>> Catalogo(Sesion s, ServicioValores valores, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Ok(await valores.Catalogo(s.Ctx, ct));
    }

    private static async Task<Ok<IReadOnlyList<CalleBuscada>>> BuscarCalles([FromQuery(Name = "buscar")] string? buscar, Sesion s, ServicioValores valores, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Ok(await valores.BuscarCalles(s.Ctx, buscar, ct));
    }

    private static async Task<Ok<IReadOnlyList<RegionManzana>>> RegionesManzana(double lon, double lat, Sesion s, ServicioManzanas manzanas, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Ok(await manzanas.Regiones(s.Ctx, lon, lat, ct));
    }

    private static async Task<Created<PropuestaValor>> ProponerManzana(SolicitudManzana c, Sesion s, ServicioManzanas manzanas, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Created((string?)null, await manzanas.Proponer(s.Ctx, c, ct));
    }

    private static async Task<Ok<IReadOnlyList<PropuestaValor>>> Listar([FromQuery(Name = "estado")] string? estado, Sesion s, ServicioValores valores, CancellationToken ct)
    {
        s.Exigir(s.Tiene(Autorizar) ? Autorizar : Proponer);
        return TypedResults.Ok(await valores.Listar(s.Ctx, estado, ct));
    }

    private static async Task<Created<PropuestaValor>> Crear(SolicitudValor c, Sesion s, ServicioValores valores, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Created((string?)null, await valores.Proponer(s.Ctx, c, ct));
    }

    private static async Task<Ok<PropuestaValor>> Decidir(long id, DecisionValor c, Sesion s, ServicioValores valores, CancellationToken ct)
    {
        s.ExigirReciente(Autorizar);
        return TypedResults.Ok(await valores.Decidir(s.Ctx, id, c.Decision, c.Motivo, ct));
    }

    private static async Task<Ok<PropuestaValor>> Anular(long id, AnulacionValor c, Sesion s, ServicioValores valores, CancellationToken ct)
    {
        s.ExigirReciente(Autorizar);
        return TypedResults.Ok(await valores.Anular(s.Ctx, id, c.Motivo, ct));
    }
}

public sealed class ServicioValores(Pg pg, IReloj reloj)
{
    public static readonly IReadOnlyList<string> Servicios =
    [
        "energia_electrica", "alumbrado_publico", "agua_potable", "drenaje_sanitario", "pavimento",
        "banquetas_guarniciones", "recoleccion_residuos", "transporte_publico", "internet_telefonia",
    ];

    public async Task<CatalogoValores> Catalogo(Contexto ctx, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var c = await tx.CatalogoValores(Servicios, ct);
        await tx.Confirmar(ct);
        return c;
    }

    public async Task<IReadOnlyList<CalleBuscada>> BuscarCalles(Contexto ctx, string? buscar, CancellationToken ct)
    {
        var texto = (buscar ?? "").Trim();
        if (texto.Length is < 3 or > 100)
        {
            throw new Validacion("buscar", "Escribe de 3 a 100 letras del nombre de la calle");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var calles = await tx.BuscarCallesValor(texto, ct);
        await tx.Confirmar(ct);
        return calles;
    }

    public async Task<IReadOnlyList<PropuestaValor>> Listar(Contexto ctx, string? estado, CancellationToken ct)
    {
        if (estado is not (null or "por_autorizar" or "aprobada" or "devuelta" or "rechazada" or "anulada"))
        {
            throw new Validacion("estado", "Estado desconocido");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.PropuestasValor(estado, null, ct);
        await tx.Confirmar(ct);
        return l;
    }

    private static Dinero Valor(string? texto)
    {
        try
        {
            var v = Dinero.Parse(texto ?? "");
            return v == Dinero.Cero || v.ComoDecimal > 1_000_000m ? throw new Validacion("valor_m2", "Escribe un valor de 0.01 a 1,000,000.00") : v;
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("valor_m2", e);
        }
    }

    private static string Pesos(Dinero d) => "$" + d.ComoDecimal.ToString("N2", CultureInfo.InvariantCulture);

    internal static string MotivoPropuesta(string? texto)
    {
        var motivo = (texto ?? "").Trim();
        if (motivo.Length is < 5 or > 2000)
        {
            throw new Validacion("motivo", "Explica el motivo en 5 a 2000 caracteres");
        }
        return motivo;
    }

    public async Task<PropuestaValor> Proponer(Contexto ctx, SolicitudValor c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(c);
        var actor = ctx.ExigirRol(Rol.Gestor);
        var motivo = MotivoPropuesta(c.Motivo);
        if (c.Desde < reloj.Hoy())
        {
            throw new Validacion("desde", "Elige hoy o una fecha posterior");
        }
        // Los valores se fijan para el ejercicio que corre o el siguiente; una fecha como 31/12/9999 era un error de dedo.
        var tope = new DateOnly(reloj.Hoy().Year + 1, 12, 31);
        if (c.Desde > tope)
        {
            throw new Validacion("desde", $"Elige una fecha a más tardar el {tope:dd/MM/yyyy}");
        }
        if (c.Tramo is not null && c.Tipo != "suelo")
        {
            throw new Validacion("tramo", "Solo el valor de suelo se propone por calle");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        long objetivo;
        long? calleId = null;
        if (c.Tipo == "suelo" && c.Tramo is { } tramoId)
        {
            var tramo = await tx.TramoParaValor(tramoId, ct)
                ?? throw new Validacion("tramo", "El tramo de calle no existe");
            if (tramo.ColoniaId is not { } coloniaId)
            {
                throw new Validacion("tramo", "Ese tramo no pertenece a una colonia");
            }
            objetivo = coloniaId;
            calleId = tramo.CalleId;
        }
        else
        {
            // #696: la región de una manzana nueva sale de su polígono si no se eligió.
            objetivo = c.Objetivo
                ?? (c.Tipo == "manzana" && c.Poligono is { } trazo
                    ? await tx.RegionDePoligono(ServicioOrdenes.Poligono(trazo), ct) ?? throw new Validacion("poligono", "La manzana queda fuera de las regiones del municipio")
                    : throw new Validacion("objetivo", "Elige a qué se aplica"));
        }
        var nombre = await tx.NombreObjetivoValor(c.Tipo, objetivo, calleId, ct)
            ?? throw new Validacion(calleId is null ? "objetivo" : "tramo", "Elige a qué se aplica");
        JsonObject datos;
        string descripcion;
        switch (c.Tipo)
        {
            case "suelo":
                var suelo = Valor(c.ValorM2);
                datos = calleId is { } cid
                    ? new JsonObject { ["colonia_id"] = objetivo, ["calle_id"] = cid, ["alcance"] = "calle", ["valor_m2"] = suelo.ComoDecimal }
                    : new JsonObject { ["colonia_id"] = objetivo, ["valor_m2"] = suelo.ComoDecimal };
                descripcion = $"Suelo en {nombre}: {Pesos(suelo)} por m²";
                break;
            case "construccion":
                var construccion = Valor(c.ValorM2);
                datos = new JsonObject { ["tipologia_id"] = objetivo, ["valor_m2"] = construccion.ComoDecimal };
                descripcion = $"Construcción {nombre}: {Pesos(construccion)} por m²";
                break;
            case "zona":
                var zona = EnumBd.TryParse<TipoZona>(c.TipoZona ?? "", out var z) ? z : throw new Validacion("tipo_zona", "Elige urbana, suburbana o rural");
                datos = new JsonObject { ["region_id"] = objetivo, ["tipo_zona"] = EnumBd.Texto(zona) };
                descripcion = $"{nombre}: zona {EnumBd.Texto(zona)}";
                break;
            case "servicio":
                if (c.Servicio is null || !Servicios.Contains(c.Servicio))
                {
                    throw new Validacion("servicio", "Elige un servicio");
                }
                datos = new JsonObject { ["colonia_id"] = objetivo, ["servicio"] = c.Servicio, ["disponible"] = c.Disponible ?? true };
                // #654: con acentos, como en Estadísticas («con energía eléctrica», no «con energia electrica»).
                var servicio = EnumBd.TryParse<Catastro.Core.Estadisticas.Servicio>(c.Servicio, out var sv) ? Catastro.Core.Estadisticas.Servicios.Nombre(sv).ToLowerInvariant() : c.Servicio.Replace('_', ' ');
                descripcion = $"Servicio en {nombre}: {((c.Disponible ?? true) ? "con" : "sin")} {servicio}";
                break;
            case "manzana":
                (datos, descripcion) = await ServicioManzanas.DatosManzana(tx, objetivo, nombre, c.Numero, ServicioOrdenes.Poligono(c.Poligono ?? []), null, ct);
                break;
            default:
                throw new Validacion("tipo", "Elige suelo, construccion, zona, servicio o manzana");
        }
        // Zonas, servicios y manzanas valen desde que se aprueban: no hay con qué programarlas.
        var desde = c.Tipo is "suelo" or "construccion" ? c.Desde : reloj.Hoy();
        // #696: lo mismo que revisa decidir_propuesta al aprobar, ahora al proponer; antes daba 409 hasta aprobar.
        if (c.Tipo is "suelo" or "construccion" && await tx.UltimoInicioValor(c.Tipo, objetivo, calleId, ct) is { } ultimo && ultimo >= desde)
        {
            throw new Validacion("desde", ultimo > reloj.Hoy()
                ? $"Ya hay un valor aprobado desde el {ultimo:dd/MM/yyyy}; elige una fecha posterior o pide al Director que lo anule"
                : $"Ya hay un valor aprobado desde el {ultimo:dd/MM/yyyy}; elige una fecha posterior");
        }
        // Dos clics o dos personas proponiendo lo mismo dejaban dos propuestas idénticas por autorizar.
        if (await tx.PropuestaIgualPendiente(c.Tipo, datos.ToJsonString(), ct))
        {
            throw new Conflicto("Ya hay una propuesta igual esperando al Director");
        }
        var id = await tx.CrearPropuestaValor(c.Tipo, datos.ToJsonString(), descripcion, motivo, desde, actor.UsuarioId, ct);
        var p = (await tx.PropuestasValor(null, id, ct)).Single();
        await tx.Confirmar(ct);
        return p;
    }

    public async Task<PropuestaValor> Decidir(Contexto ctx, long id, string decision, string? motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirRol(Rol.Director);
        var estado = decision switch
        {
            "aprueba" => "aprobada",
            "devuelve" => "devuelta",
            "rechaza" => "rechazada",
            _ => throw new Validacion("decision", "Elige aprueba, devuelve o rechaza"),
        };
        var m = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
        if (estado != "aprobada" && (m?.Length ?? 0) < 5)
        {
            throw new Validacion("motivo", "Explica el motivo en al menos 5 caracteres");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.DecidirPropuestaValor(id, estado, m, ct))
        {
            case null:
                break;
            case "no_encontrado":
                throw new NoEncontrado("propuesta");
            case var otro:
                throw new Conflicto(otro);
        }
        var p = (await tx.PropuestasValor(null, id, ct)).Single();
        if (estado == "aprobada" && p.Tipo is "servicio" or "zona")
        {
            await tx.Encolar(new RefrescarServicios(), null, ct);
        }
        await tx.Confirmar(ct);
        return p;
    }

    /// <summary>#696: anula un valor de suelo o de construcción aprobado que aún no entra en vigor.</summary>
    public async Task<PropuestaValor> Anular(Contexto ctx, long id, string? motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirRol(Rol.Director);
        var m = MotivoPropuesta(motivo);
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.AnularPropuestaValor(id, m, ct))
        {
            case null:
                break;
            case "no_encontrado":
                throw new NoEncontrado("propuesta");
            case var otro:
                throw new Conflicto(otro);
        }
        var p = (await tx.PropuestasValor(null, id, ct)).Single();
        await tx.Confirmar(ct);
        return p;
    }
}

/// <summary>Trabajo <c>refrescar_servicios</c>: las estadísticas leen los servicios y la zona de vistas materializadas.</summary>
public sealed class ManejadorRefrescarServicios(PgSistema sistema) : Catastro.Api.Trabajos.IManejadorTrabajo
{
    public string Tipo => "refrescar_servicios";

    public async Task Ejecutar(Trabajo trabajo, CancellationToken ct)
    {
        await using var tx = await sistema.Iniciar(Contexto.Sistema(), ct);
        await tx.RefrescarServicios(ct);
        await tx.Confirmar(ct);
    }
}
