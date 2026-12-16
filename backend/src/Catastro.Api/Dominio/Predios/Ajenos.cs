using Catastro.Api.Dominio.Ordenes;
using Catastro.Api.Dominio.Tramites;
using Catastro.Api.Infra.Postgres;
using Catastro.Core;
using Catastro.Core.Cuentas;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;
using Sesion = Catastro.Api.Sesiones.Sesion;

namespace Catastro.Api.Dominio.Predios;

/// <param name="Quien">Quién lo pidió (solo lo ve el dueño).</param>
/// <param name="Estado"><c>pendiente</c>, <c>aceptado</c>, <c>rechazado</c> o <c>retirado</c>.</param>
public sealed record Seguimiento(long Id, string Clave, string? Quien, string Motivo, string Estado, DateTimeOffset CreadoEn);

/// <param name="Clave">Clave catastral de 22 dígitos.</param>
/// <param name="Motivo">Para qué; lo ve el dueño.</param>
public sealed record SolicitudSeguimiento(string Clave, string Motivo);

/// <param name="Decision"><c>acepta</c>, <c>rechaza</c> o <c>retira</c>.</param>
public sealed record DecisionSeguimiento(string Decision);

/// <summary>Titular que no es quien pide: persona física (CURP) o moral (RFC y representante).</summary>
public sealed record TitularAlta(string? RazonSocial, string? Nombre, string? PrimerApellido, string? SegundoApellido, string? Curp, string? Rfc);

/// <param name="TipoRegistro">Solo del Gestor: <c>dominio_publico_municipal</c>, <c>ejido</c> o <c>institucion</c>.</param>
public sealed record SolicitudAltaDeOtro(string TipoPredio, string SuperficieM2, long? ColoniaId, string Domicilio, TitularAlta Titular, string? TipoRegistro);

/// <summary>RF-MOR-03..05 y RF-MOV-10: seguir predios ajenos, altas a nombre de otro y bienes exentos.</summary>
public sealed class AjenosModulo : IModulo
{
    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioAjenos>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("").WithTags("predios");
        g.MapPost("/seguimientos", Pedir).WithName("pedir_seguimiento")
            .WithSummary("RF-MOR-03: pide seguir un predio ajeno. Responde lo mismo exista o no; el dueño decide.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(409).ProducesProblem(422);
        g.MapGet("/seguimientos", Mios).WithName("mis_seguimientos")
            .WithSummary("Solicitudes para seguir predios ajenos.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapGet("/predios/mios/seguimientos", DeMisPredios).WithName("seguimientos_de_mis_predios")
            .WithSummary("Quién pide seguir tus predios y a quién ya dejaste.")
            .ProducesProblem(401).ProducesProblem(403);
        g.MapPost("/seguimientos/{id:long}/decision", Decidir).WithName("decidir_seguimiento")
            .WithSummary("El dueño acepta, rechaza o retira el permiso.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
        g.MapPost("/tramites/alta-de-otro", AltaDeOtro).WithName("solicitar_alta_de_otro")
            .WithSummary("RF-MOR-04: una notaría o persona moral pide el alta a nombre de otra persona, con instrumento o carta poder.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
        g.MapPost("/tramites/alta-exenta", AltaExenta).WithName("abrir_alta_exenta")
            .WithSummary("RF-MOV-10: el Gestor abre el alta de un bien municipal, ejido o institución. Sin cobro; la autoriza el Director.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(422);
    }

    private static async Task<Accepted> Pedir(SolicitudSeguimiento c, Sesion s, ServicioAjenos ajenos, CancellationToken ct)
    {
        s.Exigir("predio:ver:propios");
        await ajenos.Pedir(s.Ctx, c.Clave, c.Motivo, ct);
        return TypedResults.Accepted((string?)null);
    }

    private static async Task<Ok<IReadOnlyList<Seguimiento>>> Mios(Sesion s, ServicioAjenos ajenos, CancellationToken ct)
    {
        s.Exigir("predio:ver:propios");
        return TypedResults.Ok(await ajenos.Mios(s.Ctx, ct));
    }

    private static async Task<Ok<IReadOnlyList<Seguimiento>>> DeMisPredios(Sesion s, ServicioAjenos ajenos, CancellationToken ct)
    {
        s.Exigir("predio:ver:propios");
        return TypedResults.Ok(await ajenos.DeMisPredios(s.Ctx, ct));
    }

    private static async Task<NoContent> Decidir(long id, DecisionSeguimiento c, Sesion s, ServicioAjenos ajenos, CancellationToken ct)
    {
        s.Exigir("predio:ver:propios");
        await ajenos.Decidir(s.Ctx, id, c.Decision, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Created<DetalleTramiteDto>> AltaDeOtro(SolicitudAltaDeOtro c, Sesion s, ServicioAjenos ajenos, CancellationToken ct)
    {
        s.Exigir("tramite:solicitar:propios");
        return TypedResults.Created((string?)null, DetalleTramiteDto.De(await ajenos.AltaDeOtro(s.Ctx, c, ct)));
    }

    private static async Task<Created<DetalleTramiteDto>> AltaExenta(SolicitudAltaDeOtro c, Sesion s, ServicioAjenos ajenos, CancellationToken ct)
    {
        s.Exigir("movimiento:abrir:exento");
        return TypedResults.Created((string?)null, DetalleTramiteDto.De(await ajenos.AltaExenta(s.Ctx, c, ct)));
    }
}

public sealed class ServicioAjenos(Pg pg, IReloj reloj)
{
    private static string Motivo(string? texto)
    {
        var m = (texto ?? "").Trim();
        return m.Length is < 10 or > 500 ? throw new Validacion("motivo", "Explica para qué en 10 a 500 caracteres") : m;
    }

    public async Task Pedir(Contexto ctx, string clave, string motivo, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ctx.ExigirRol(Rol.Moral);
        var m = Motivo(motivo);
        ClaveCatastral c;
        try
        {
            c = ClaveCatastral.Nueva(new string([.. (clave ?? "").Where(x => !char.IsWhiteSpace(x))]));
        }
        catch (ErrorValor e)
        {
            throw Validacion.En("clave", e);
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        if (await tx.PedirSeguimiento(c.Valor, m, ct) is { } no)
        {
            throw new Conflicto(no);
        }
        await tx.Confirmar(ct);
    }

    public async Task<IReadOnlyList<Seguimiento>> Mios(Contexto ctx, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.MisSeguimientos(ct);
        await tx.Confirmar(ct);
        return l;
    }

    public async Task<IReadOnlyList<Seguimiento>> DeMisPredios(Contexto ctx, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var l = await tx.SeguimientosDeMisPredios(ct);
        await tx.Confirmar(ct);
        return l;
    }

    public async Task Decidir(Contexto ctx, long id, string decision, CancellationToken ct)
    {
        var estado = decision switch
        {
            "acepta" => "aceptado",
            "rechaza" => "rechazado",
            "retira" => "retirado",
            _ => throw new Validacion("decision", "Elige acepta, rechaza o retira"),
        };
        await using var tx = await pg.Iniciar(ctx, ct);
        switch (await tx.DecidirSeguimiento(id, estado, ct))
        {
            case null:
                break;
            case "no_encontrado":
                throw new NoEncontrado("solicitud");
            case var otro:
                throw new Conflicto(otro);
        }
        await tx.Confirmar(ct);
    }

    /// <summary>Todos los errores del titular salen juntos, con su campo.</summary>
    private static (NuevaPersonaFisica? Fisica, NuevaPersonaMoral? Moral) Persona(TitularAlta? t)
    {
        t ??= new TitularAlta(null, null, null, null, null, null);
        var errores = new SortedDictionary<string, string>(StringComparer.Ordinal);
        T? Campo<T>(string nombre, Func<T> f) where T : class
        {
            try
            {
                return f();
            }
            catch (ErrorValor e)
            {
                errores[nombre] = e.Message;
                return null;
            }
        }
        var moral = !string.IsNullOrWhiteSpace(t.RazonSocial);
        var curp = Campo("curp", () => Curp.Nueva(t.Curp ?? ""));
        var rfc = string.IsNullOrWhiteSpace(t.Rfc) ? null : Campo("rfc", () => Rfc.Nuevo(t.Rfc));
        if (moral && rfc is null && !errores.ContainsKey("rfc"))
        {
            errores["rfc"] = "El RFC es obligatorio";
        }
        if (errores.Count > 0)
        {
            throw new ValidacionCampos(errores);
        }
        var fisica = NuevaPersonaFisica.Nueva(t.Nombre ?? "", t.PrimerApellido ?? "", t.SegundoApellido, curp!, moral ? null : rfc);
        return moral ? (null, NuevaPersonaMoral.Nueva(t.RazonSocial!, rfc!, fisica)) : (fisica, null);
    }

    private async Task<DetalleTramite> Crear(PgTx tx, Actor actor, SolicitudAltaDeOtro c, CancellationToken ct)
    {
        var datos = new SolicitudAlta(c.TipoPredio, c.SuperficieM2, c.ColoniaId, c.Domicilio).Datos();
        ServicioOrdenes.ValidarAlta(datos);
        // Solo el alta propia del ciudadano puede ir sin superficie (#1139).
        var superficie = datos.SuperficieM2 ?? throw new Validacion("superficie_m2", "Escribe la superficie de la escritura en m²");
        var (fisica, moral) = Persona(c.Titular);
        var titular = await tx.CrearPersonaProvisional(fisica, moral, ct);
        var predio = await tx.CrearPredioEnTramite(datos.TipoPredio, Math.Round(superficie, 2), datos.Colonia, datos.Domicilio.Trim(), datos.Punto, datos.Terreno, null, null, null, ct);
        var hoy = reloj.Hoy();
        var inhabiles = await tx.DiasInhabiles(hoy, hoy.AddDays(45), ct);
        var (_, folio) = await tx.CrearTramite(
            new NuevoTramite(TipoTramite.Alta, actor.UsuarioId, titular, [predio], DiasHabiles.Sumar(hoy, DiasHabiles.PlazoTramite, inhabiles)), ct);
        return await tx.DetalleTramite(folio, ct) ?? throw new NoEncontrado("trámite");
    }

    public async Task<DetalleTramite> AltaDeOtro(Contexto ctx, SolicitudAltaDeOtro c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(c);
        var actor = ctx.ExigirRol(Rol.Moral);
        await using var tx = await pg.Iniciar(ctx, ct);
        var d = await Crear(tx, actor, c, ct);
        await tx.Confirmar(ct);
        return d;
    }

    public async Task<DetalleTramite> AltaExenta(Contexto ctx, SolicitudAltaDeOtro c, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(c);
        var actor = ctx.ExigirRol(Rol.Gestor);
        if (c.TipoRegistro is not ("dominio_publico_municipal" or "ejido" or "institucion"))
        {
            throw new Validacion("tipo_registro", "Elige bien municipal, ejido o institución");
        }
        await using var tx = await pg.Iniciar(ctx, ct);
        var d = await Crear(tx, actor, c, ct);
        await tx.MarcarDeOficio(d.Resumen.Folio, c.TipoRegistro, ct);
        // Pide solo el documento que lo acredita.
        d = await tx.DetalleTramite(d.Resumen.Folio, ct) ?? throw new NoEncontrado("trámite");
        await tx.Confirmar(ct);
        return d;
    }
}
