using System.Text.Json;
using Catastro.Api.Infra;
using Catastro.Api.Infra.Postgres;
using Catastro.Api.Sesiones;
using Catastro.Core;
using Catastro.Core.Puertos;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Catastro.Api.Dominio.Tramites;

/// <param name="Id">La que ya existe; <c>null</c> = nueva.</param>
public sealed record ConstruccionCaptura(long? Id, short TipologiaId, string Estado, string Terminacion, short Anio, decimal AreaM2, short Niveles);

/// <param name="Uso">Destino: <c>habitacional</c>, <c>comercial</c>, <c>industrial</c> o <c>indefinido</c>.</param>
/// <param name="EstadoFisico">Solo en urbano y suburbano: <c>baldio</c>, <c>construido</c>, <c>en_construccion</c> o <c>precaria</c>.</param>
/// <param name="TipoSuelo">Solo en rural: <c>temporal</c>, <c>riego</c>, <c>humedad</c>, <c>arido</c> o <c>pantanoso</c>.</param>
/// <param name="Coeficientes">Méritos y deméritos del terreno.</param>
public sealed record DatosCaptura(string Uso, string? EstadoFisico, string? TipoSuelo, IReadOnlyList<short> Coeficientes, IReadOnlyList<ConstruccionCaptura> Construcciones);

public sealed record CoeficienteCaptura(short Id, string Nombre, decimal Factor);

/// <param name="ValorM2"><c>null</c> = sin valor vigente; el avalúo sale provisional.</param>
public sealed record TipologiaCaptura(short Id, string Nombre, Dinero? ValorM2);

/// <summary>Avalúo con lo capturado.</summary>
public sealed record AvaluoCaptura(Dinero Terreno, Dinero Construcciones, Dinero Total, bool Provisional);

/// <param name="Capturada">Ya se guardó una captura; si no, son los datos que hoy tiene el predio.</param>
/// <param name="Editable">El trámite todavía admite captura.</param>
/// <param name="Conservaciones">Estados de conservación con su nombre; al final, los valores capturados que no están en la lista.</param>
/// <param name="Terminaciones">Terminaciones de obra con su nombre; al final, las capturadas que no están en la lista.</param>
/// <param name="Enviable">El Gestor ya puede enviarla a firma (BPMN G7): con captura, y pagada o exenta con el expediente aprobado.</param>
public sealed record CapturaCedula(
    bool Capturada,
    bool Editable,
    bool Enviable,
    string TipoPredio,
    DatosCaptura Datos,
    AvaluoCaptura Avaluo,
    IReadOnlyList<CoeficienteCaptura> Coeficientes,
    IReadOnlyList<TipologiaCaptura> Tipologias,
    IReadOnlyList<OpcionCaptura> Conservaciones,
    IReadOnlyList<OpcionCaptura> Terminaciones);

/// <summary>RF-TRA-11: el Gestor captura la cédula; se aplica al predio cuando el Director firma.</summary>
public sealed class CapturaModulo : IModulo
{
    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioCaptura>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites/{folio}/captura").WithTags("tramites");
        g.MapGet("", Consultar).WithName("captura_cedula")
            .WithSummary("Destino, suelo, méritos, construcciones y avalúo de la cédula.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404);
        g.MapPut("", Guardar).WithName("guardar_captura")
            .WithSummary("El Gestor guarda la captura. Permiso `cedula:editar:todos`.")
            .ProducesProblem(401).ProducesProblem(403).ProducesProblem(404).ProducesProblem(409).ProducesProblem(422);
    }

    private static async Task<Ok<CapturaCedula>> Consultar(string folio, Sesion s, ServicioCaptura captura, CancellationToken ct)
    {
        s.Exigir(s.Tiene("cedula:firmar:todos") ? "cedula:firmar:todos" : "cedula:editar:todos");
        return TypedResults.Ok(await captura.Consultar(s.Ctx, folio, ct));
    }

    private static async Task<Ok<CapturaCedula>> Guardar(string folio, DatosCaptura c, Sesion s, ServicioCaptura captura, CancellationToken ct)
    {
        s.Exigir("cedula:editar:todos");
        return TypedResults.Ok(await captura.Guardar(s.Ctx, folio, c, ct));
    }
}

public sealed class ServicioCaptura(Pg pg, IReloj reloj)
{
    private static readonly string[] Usos = ["habitacional", "comercial", "industrial", "indefinido"];
    private static readonly string[] Fisicos = ["baldio", "construido", "en_construccion", "precaria"];
    private static readonly string[] Suelos = ["temporal", "riego", "humedad", "arido", "pantanoso"];

    private static async Task<Tramite> Cedula(PgTx tx, string folio, CancellationToken ct) =>
        await tx.TramiteParaActualizar(folio, ct) is { Tipo: TipoTramite.Cedula } t ? t : throw new NoEncontrado("cédula");

    /// <summary>Con el Gestor (BPMN G7): ya enviada a firma no se toca; si el Director la devuelve, se vuelve a editar.</summary>
    private static bool Editable(EstadoTramite e) => e is EstadoTramite.EnRevision or EstadoTramite.PorPagar or EstadoTramite.Pagado;

    private static async Task<CapturaCedula> Vista(PgTx tx, Tramite t, int anioAvaluo, CancellationToken ct)
    {
        var (tipo, actual) = await tx.PredioParaCaptura(t.Id, ct) ?? throw new NoEncontrado("predio del trámite");
        var guardada = await tx.CapturaCedula(t.Id, ct);
        var datos = guardada is null ? actual : JsonSerializer.Deserialize<DatosCaptura>(guardada, Json.Opciones)!;
        var (coeficientes, tipologias) = await tx.CatalogoCaptura(ct);
        var emision = await tx.DatosEmision(t.Id, ct) ?? throw new NoEncontrado("predio del trámite");
        var v = Valuar.Calcular(
            emision.SuperficieM2,
            emision.ValorSueloM2,
            emision.ValorAutorizado,
            datos.Coeficientes.Select(id => coeficientes.FirstOrDefault(c => c.Id == id)?.Factor ?? 1m),
            [.. datos.Construcciones.Select(c => new Construccion("", c.Estado, c.Terminacion, c.Anio, c.AreaM2, tipologias.FirstOrDefault(x => x.Id == c.TipologiaId)?.ValorM2))],
            anioAvaluo);
        return new CapturaCedula(
            guardada is not null, Editable(t.Estado), await ServicioTramites.PorQueNoSeEnvia(tx, t, ct) is null, tipo, datos, new AvaluoCaptura(v.Terreno, v.Construcciones, v.Total, v.Provisional), coeficientes, tipologias,
            EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Conservaciones, datos.Construcciones.Select(c => c.Estado)),
            EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Terminaciones, datos.Construcciones.Select(c => c.Terminacion)));
    }

    public async Task<CapturaCedula> Consultar(Contexto ctx, string folio, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var v = await Vista(tx, await Cedula(tx, folio, ct), reloj.Hoy().Year, ct);
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>Lo que la base exige también, con mensajes por campo.</summary>
    private void Validar(DatosCaptura d, string tipoPredio, IReadOnlyList<CoeficienteCaptura> coeficientes, IReadOnlyList<TipologiaCaptura> tipologias)
    {
        if (!Usos.Contains(d.Uso))
        {
            throw new Validacion("uso", "Elige el destino");
        }
        var rural = tipoPredio == "rural";
        if (d.EstadoFisico is not null && (rural || !Fisicos.Contains(d.EstadoFisico)))
        {
            throw new Validacion("estado_fisico", rural ? "El predio rural no lleva estado físico" : "Elige el estado físico");
        }
        if (d.TipoSuelo is not null && (!rural || !Suelos.Contains(d.TipoSuelo)))
        {
            throw new Validacion("tipo_suelo", rural ? "Elige el tipo de suelo" : "Solo el predio rural lleva tipo de suelo");
        }
        if (d.Coeficientes.Distinct().Count() != d.Coeficientes.Count || d.Coeficientes.Any(id => coeficientes.All(c => c.Id != id)))
        {
            throw new Validacion("coeficientes", "Hay un mérito o demérito repetido o que no existe");
        }
        if (d.Construcciones.Count > 50)
        {
            throw new Validacion("construcciones", "A lo más 50 construcciones");
        }
        var anio = reloj.Hoy().Year;
        foreach (var c in d.Construcciones)
        {
            if (tipologias.All(t => t.Id != c.TipologiaId))
            {
                throw new Validacion("construcciones", "Elige la tipología de cada construcción");
            }
            if (string.IsNullOrWhiteSpace(c.Estado) || c.Estado.Length > 60 || string.IsNullOrWhiteSpace(c.Terminacion) || c.Terminacion.Length > 60)
            {
                throw new Validacion("construcciones", "Escribe el estado y la terminación de cada construcción");
            }
            if (c.Anio < 1800 || c.Anio > anio)
            {
                throw new Validacion("construcciones", $"El año va de 1800 a {anio}");
            }
            if (c.AreaM2 is <= 0 or > 1_000_000 || decimal.Round(c.AreaM2, 2) != c.AreaM2 || c.Niveles is < 1 or > 100)
            {
                throw new Validacion("construcciones", "Revisa el área (dos decimales) y los niveles de cada construcción");
            }
        }
    }

    public async Task<CapturaCedula> Guardar(Contexto ctx, string folio, DatosCaptura d, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(d);
        var actor = ctx.ExigirRol(Rol.Gestor);
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Cedula(tx, folio, ct);
        if (!Editable(t.Estado))
        {
            throw new Conflicto($"El trámite está en «{t.Estado.Texto()}»; ya no se captura");
        }
        await ServicioCasos.Llevar(tx, t, actor, ct);
        var (tipo, _) = await tx.PredioParaCaptura(t.Id, ct) ?? throw new NoEncontrado("predio del trámite");
        var limpio = d with { Coeficientes = d.Coeficientes ?? [], Construcciones = d.Construcciones ?? [] };
        var (coeficientes, tipologias) = await tx.CatalogoCaptura(ct);
        Validar(limpio, tipo, coeficientes, tipologias);
        await tx.GuardarCaptura(t.Id, JsonSerializer.Serialize(limpio, Json.Opciones), actor.UsuarioId, ct);
        var v = await Vista(tx, t, reloj.Hoy().Year, ct);
        await tx.Confirmar(ct);
        return v;
    }
}
