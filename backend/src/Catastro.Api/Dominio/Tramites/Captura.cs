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
/// <param name="Editable">El trámite todavía admite captura y el caso no lo lleva otro Gestor.</param>
/// <param name="Conservaciones">Estados de conservación con su nombre; al final, los valores capturados que no están en la lista.</param>
/// <param name="Terminaciones">Terminaciones de obra con su nombre; al final, las capturadas que no están en la lista.</param>
/// <param name="Enviable">El Gestor ya puede enviarla a firma (BPMN G7): con captura, y pagada o exenta con el expediente aprobado. En el alta, siempre <c>false</c>: va con el trazo.</param>
/// <param name="Declarado">MIG-12 (#311): en el alta, lo que el ciudadano declaró que hay en el terreno (<c>baldio</c>, <c>casa_1</c>…); <c>null</c> en la cédula o si no declaró nada.</param>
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
    IReadOnlyList<OpcionCaptura> Terminaciones,
    string? Declarado);

/// <summary>
/// RF-TRA-11: el Gestor captura la cédula; se aplica al predio cuando el Director firma.
/// MIG-12 (#311): también el alta, en la visita y antes de enviar el trazo; se aplica al predio nuevo cuando el Director autoriza la orden.
/// </summary>
public sealed class CapturaModulo : IModulo
{
    public static void Registrar(IServiceCollection servicios) => servicios.AddSingleton<ServicioCaptura>();

    public static void Mapear(RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var g = api.MapGroup("/tramites/{folio}/captura").WithTags("tramites");
        g.MapGet("", Consultar).WithName("captura_cedula")
            .WithSummary("Destino, suelo, méritos, construcciones y avalúo de la cédula o del alta.")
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

    private static async Task<Tramite> Capturable(PgTx tx, string folio, CancellationToken ct) =>
        await tx.TramiteParaActualizar(folio, ct) is { Tipo: TipoTramite.Cedula or TipoTramite.Alta } t ? t : throw new NoEncontrado("cédula o alta");

    /// <summary>
    /// Con el Gestor (BPMN G7): ya enviada a firma no se toca; si el Director la devuelve, se vuelve a editar.
    /// En el alta (MIG-12) se captura en la visita: con el trámite pagado y la orden abierta o en trazo (la
    /// exenta que no es de oficio, en «por autorizar»). Antes del pago no hay visita; con el plano en manos del Director, ya no.
    /// </summary>
    private static async Task<bool> Editable(PgTx tx, Tramite t, CancellationToken ct) =>
        t.Tipo == TipoTramite.Alta
            ? t.Estado is EstadoTramite.Pagado or EstadoTramite.PorAutorizar
                && await tx.EstadoOrden(t.Id, ct) is "abierta" or "en_trazo"
            : t.Estado is EstadoTramite.EnRevision or EstadoTramite.PorPagar or EstadoTramite.Pagado;

    /// <summary>
    /// MIG-12 (#311): la primera vez, lo que declaró el ciudadano sirve de punto de partida. Solo el destino y el estado físico:
    /// las construcciones (tipología, m², año) las mide el Gestor.
    /// </summary>
    public static DatosCaptura DesdeDeclarado(DatosCaptura actual, string? terreno, string tipoPredio)
    {
        ArgumentNullException.ThrowIfNull(actual);
        (string Uso, string? Fisico)? d = terreno switch
        {
            "baldio" => ("indefinido", "baldio"),
            "casa_1" or "casa_2" or "casa_3" or "casa_con_local" => ("habitacional", "construido"),
            "local" => ("comercial", "construido"),
            "bodega_taller" => ("industrial", "construido"),
            "en_construccion" => ("indefinido", "en_construccion"),
            _ => null,
        };
        return d is { } x ? actual with { Uso = x.Uso, EstadoFisico = tipoPredio == "rural" ? null : x.Fisico } : actual;
    }

    /// <summary>
    /// MIG-12 (#311): por qué el trazo de un alta todavía no puede ir al Director, o <c>null</c>. Solo vale lo que captura el
    /// Gestor (decisión de Pako, 2026-12-09), y con el destino confirmado.
    /// </summary>
    public static async Task<string?> MotivoSinCaptura(PgTx tx, TramiteId tramite, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(tx);
        if (await tx.CapturaCedula(tramite, ct) is not { } json)
        {
            return "Falta capturar el uso y las construcciones del predio (en el caso del trámite)";
        }
        return JsonSerializer.Deserialize<DatosCaptura>(json, Json.Opciones)!.Uso == "indefinido"
            ? "Confirma el destino del predio en la captura: no puede quedar «Indefinido»"
            : null;
    }

    private static async Task<CapturaCedula> Vista(PgTx tx, Tramite t, int anioAvaluo, CancellationToken ct)
    {
        var (tipo, actual) = await tx.PredioParaCaptura(t.Id, ct) ?? throw new NoEncontrado("predio del trámite");
        var guardada = await tx.CapturaCedula(t.Id, ct);
        var alta = t.Tipo == TipoTramite.Alta;
        var declarado = alta ? await tx.TerrenoDeclarado(t.Id, ct) : null;
        var datos = guardada is not null ? JsonSerializer.Deserialize<DatosCaptura>(guardada, Json.Opciones)!
            : alta ? DesdeDeclarado(actual, declarado, tipo) : actual;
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
            guardada is not null, await Editable(tx, t, ct), !alta && await ServicioTramites.PorQueNoSeEnvia(tx, t, ct) is null, tipo, datos, new AvaluoCaptura(v.Terreno, v.Construcciones, v.Total, v.Provisional), coeficientes, tipologias,
            EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Conservaciones, datos.Construcciones.Select(c => c.Estado)),
            EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Terminaciones, datos.Construcciones.Select(c => c.Terminacion)),
            declarado);
    }

    public async Task<CapturaCedula> Consultar(Contexto ctx, string folio, CancellationToken ct)
    {
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Capturable(tx, folio, ct);
        var v = await Vista(tx, t, reloj.Hoy().Year, ct);
        // RF-CAS-01 (MIG-20, #534): si el caso lo lleva otro Gestor, quien consulta solo la ve; guardar daría 409.
        if (v.Editable && await tx.CasoAsignado(t.Id, ct) is { } lleva && lleva != ctx.Actor?.UsuarioId)
        {
            v = v with { Editable = false };
        }
        await tx.Confirmar(ct);
        return v;
    }

    /// <summary>
    /// Lo que la base exige también, con mensajes por campo. El estado y la terminación salen de
    /// <see cref="EtiquetasCaptura"/> o de lo que ya tenían el predio o la captura (datos viejos), que son las opciones que
    /// ve el Gestor (#627).
    /// </summary>
    private void Validar(
        DatosCaptura d, string tipoPredio, decimal superficieM2, IReadOnlyList<CoeficienteCaptura> coeficientes, IReadOnlyList<TipologiaCaptura> tipologias, IReadOnlyList<ConstruccionCaptura> previas)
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
        var estados = EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Conservaciones, previas.Select(c => c.Estado));
        var terminaciones = EtiquetasCaptura.ConCapturados(EtiquetasCaptura.Terminaciones, previas.Select(c => c.Terminacion));
        static bool Entre(IReadOnlyList<OpcionCaptura> opciones, string? valor) =>
            valor is not null && opciones.Any(o => string.Equals(o.Clave, valor, StringComparison.OrdinalIgnoreCase));
        foreach (var c in d.Construcciones)
        {
            if (c is null)
            {
                throw new Validacion("construcciones", "Hay una construcción vacía");
            }
            if (tipologias.All(t => t.Id != c.TipologiaId))
            {
                throw new Validacion("construcciones", "Elige la tipología de cada construcción");
            }
            if (!Entre(estados, c.Estado) || !Entre(terminaciones, c.Terminacion))
            {
                throw new Validacion("construcciones", "Elige el estado y la terminación de cada construcción de la lista");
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
        if (PlantaConstruida.PorQueNoCabe(superficieM2, d.Construcciones.Select(c => (c.AreaM2, c.Niveles))) is { } motivo)
        {
            throw new Validacion("construcciones", motivo);
        }
    }

    public async Task<CapturaCedula> Guardar(Contexto ctx, string folio, DatosCaptura d, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(d);
        var actor = ctx.ExigirRol(Rol.Gestor);
        await using var tx = await pg.Iniciar(ctx, ct);
        var t = await Capturable(tx, folio, ct);
        if (!await Editable(tx, t, ct))
        {
            throw new Conflicto(t.Tipo == TipoTramite.Alta && t.Estado == EstadoTramite.PorAutorizar
                ? "El trazo ya está con el Director; ya no se captura"
                : $"El trámite está en «{t.Estado.Texto()}»; ya no se captura");
        }
        // RF-MOV-10: el bien exento lo captura quien lo abrió; lo revisa el Director.
        if (t.SolicitanteId != actor.UsuarioId || !await tx.EsDeOficio(t.Id, ct))
        {
            await ServicioCasos.Llevar(tx, t, actor, ct);
        }
        var (tipo, actual) = await tx.PredioParaCaptura(t.Id, ct) ?? throw new NoEncontrado("predio del trámite");
        var limpio = d with { Coeficientes = d.Coeficientes ?? [], Construcciones = d.Construcciones ?? [] };
        var (coeficientes, tipologias) = await tx.CatalogoCaptura(ct);
        var guardada = await tx.CapturaCedula(t.Id, ct) is { } json ? JsonSerializer.Deserialize<DatosCaptura>(json, Json.Opciones)!.Construcciones : [];
        var superficie = (await tx.DatosEmision(t.Id, ct))?.SuperficieM2 ?? 0m;
        Validar(limpio, tipo, superficie, coeficientes, tipologias, [.. actual.Construcciones, .. guardada]);
        await tx.GuardarCaptura(t.Id, JsonSerializer.Serialize(limpio, Json.Opciones), actor.UsuarioId, ct);
        var v = await Vista(tx, t, reloj.Hoy().Year, ct);
        await tx.Confirmar(ct);
        return v;
    }
}
