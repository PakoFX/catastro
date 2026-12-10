using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Sesion = Catastro.Api.Sesiones.Sesion;

namespace Catastro.Api.Dominio.Predios;

/// <param name="TipoRegistro"><c>privado</c>, <c>dominio_publico_municipal</c>, <c>ejido</c> o <c>institucion</c>.</param>
/// <param name="Motivo">Por qué cambia; lo lee el Director.</param>
public sealed record SolicitudClasificacion(string TipoRegistro, string Motivo);

/// <param name="Anterior">Clasificación que tenía el predio al proponerse.</param>
/// <param name="Estado"><c>por_autorizar</c>, <c>aprobada</c> o <c>rechazada</c>.</param>
/// <param name="Mia">La propuso quien pregunta: no la puede decidir.</param>
public sealed record PropuestaClasificacion(
    long Id,
    Guid Predio,
    string? Clave,
    string Anterior,
    string Nueva,
    string Motivo,
    string Estado,
    string? MotivoDecision,
    bool Mia,
    DateTimeOffset PropuestaEn);

/// <param name="Decision"><c>aprueba</c> o <c>rechaza</c>.</param>
/// <param name="Motivo">Obligatorio al rechazar.</param>
public sealed record DecisionClasificacion(string Decision, string? Motivo);

/// <summary>RF-MOV-06 (EVE-11): el Gestor propone cambiar la clasificación de un predio; solo el Director la autoriza.</summary>
public sealed class ClasificacionModulo : IModulo
{
    private const string Proponer = "movimiento:abrir:exento";
    private const string Autorizar = "movimiento:autorizar:exento";

    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioClasificacion>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/predios").WithTags("predios");
        g.MapPost("/{uuid}/clasificacion", Crear).WithName("proponer_clasificacion")
            .WithSummary("RF-MOV-06: el Gestor propone cambiar la clasificación del predio. No cambia hasta que el Director la autoriza.")
            .WithDescription("Permiso `movimiento:abrir:exento`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/clasificaciones", Listar).WithName("propuestas_clasificacion")
            .WithSummary("Propuestas de cambio de clasificación, de la más reciente a la más vieja.")
            .WithDescription("Permiso `movimiento:autorizar:exento` o `movimiento:abrir:exento`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/clasificaciones/{id:long}/decision", Decidir).WithName("decidir_clasificacion")
            .WithSummary("El Director aprueba (el predio cambia) o rechaza con motivo. Pide segundo factor reciente.")
            .WithDescription("Permiso `movimiento:autorizar:exento`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Created<PropuestaClasificacion>> Crear(string uuid, SolicitudClasificacion c, Sesion s, ServicioClasificacion clasificacion, CancellationToken ct)
    {
        s.Exigir(Proponer);
        return TypedResults.Created((string?)null, await clasificacion.Proponer(s.Ctx, uuid, c, ct));
    }

    private static async Task<Ok<IReadOnlyList<PropuestaClasificacion>>> Listar([FromQuery(Name = "estado")] string? estado, Sesion s, ServicioClasificacion clasificacion, CancellationToken ct)
    {
        s.Exigir(s.Tiene(Autorizar) ? Autorizar : Proponer);
        return TypedResults.Ok(await clasificacion.Listar(s.Ctx, estado, ct));
    }

    private static async Task<Ok<PropuestaClasificacion>> Decidir(long id, DecisionClasificacion c, Sesion s, ServicioClasificacion clasificacion, CancellationToken ct)
    {
        s.ExigirReciente(Autorizar);
        return TypedResults.Ok(await clasificacion.Decidir(s.Ctx, id, c, ct));
    }
}

public sealed class ServicioClasificacion(Pg pg)
{
    private static readonly string[] Tipos = ["privado", "dominio_publico_municipal", "ejido", "institucion"];

    public async Task<PropuestaClasificacion> Proponer(Contexto ctx, string uuid, SolicitudClasificacion c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(c);
        ctx.ExigirRol(Rol.Gestor);
        var predio = Guid.TryParse(uuid, out var u) ? u : throw new NoEncontrado("predio");
        if (!Tipos.Contains(c.TipoRegistro))
        {
            throw new Validacion("tipo_registro", "Elige una clasificación");
        }
        var motivo = (c.Motivo ?? "").Trim();
        if (motivo.Length is < 5 or > 2000)
        {
            throw new Validacion("motivo", "Explica el motivo en 5 a 2000 caracteres");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var actual = await tx.ClasificacionActual(predio, ct) ?? throw new NoEncontrado("predio");
        if (actual == c.TipoRegistro)
        {
            throw new Validacion("tipo_registro", "El predio ya tiene esa clasificación");
        }
        var id = await tx.ProponerClasificacion(predio, c.TipoRegistro, motivo, ct)
            ?? throw new Conflicto("El predio ya tiene una propuesta de clasificación por autorizar");
        var p = (await tx.PropuestasClasificacion(null, id, ct))[0];
        await tx.Confirmar(ct);
        return p;
    }

    public async Task<IReadOnlyList<PropuestaClasificacion>> Listar(Contexto ctx, string? estado, CancellationToken ct)
    {
        if (estado is not (null or "por_autorizar" or "aprobada" or "rechazada"))
        {
            throw new Validacion("estado", "Estado desconocido");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.PropuestasClasificacion(estado, null, ct);
        await tx.Confirmar(ct);
        return l;
    }

    public async Task<PropuestaClasificacion> Decidir(Contexto ctx, long id, DecisionClasificacion c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(c);
        ctx.ExigirRol(Rol.Director);
        var aprueba = c.Decision switch
        {
            "aprueba" => true,
            "rechaza" => false,
            _ => throw new Validacion("decision", "Elige aprobar o rechazar"),
        };
        var motivo = c.Motivo?.Trim();
        if (!aprueba && motivo is not { Length: >= 5 and <= 2000 })
        {
            throw new Validacion("motivo", "Explica el rechazo en 5 a 2000 caracteres");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.DecidirClasificacion(id, aprueba, motivo, ct))
        {
            case "no_encontrada":
                throw new NoEncontrado("propuesta");
            case { } no:
                throw new Conflicto(no);
        }
        var p = (await tx.PropuestasClasificacion(null, id, ct))[0];
        await tx.Confirmar(ct);
        return p;
    }
}
