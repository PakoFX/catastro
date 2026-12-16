using System.Globalization;
using Catastro.Core.Estadisticas;
using Catastro.Core.Tramites;

namespace Catastro.Core.Ordenes;

// Órdenes de trabajo del editor cartográfico (RF-EDI-01..04, ERS §7.3): quién traza, quién autoriza y en
// qué estado. Separación de funciones también en `CHECK` (0001). Portado de crates/core/src/ordenes.rs.
// Abrir la OT no vive aquí: es IRepoAperturaMovimientos (Core/Tramites), que la revisión del expediente ya usa.

/// <summary>Estado de la orden de trabajo (<c>catalogo.estado_ot</c>).</summary>
public enum EstadoOt
{
    Abierta,
    EnTrazo,
    PorAutorizar,

    /// <summary>RF-CAS-04 (#236): el Director la devolvió al Gestor para corregir (baja y cambio de propietario).</summary>
    Devuelta,
    Cerrada,
    Cancelada,
}

/// <summary>Lo que le pasa a una OT.</summary>
public abstract record EventoOt
{
    /// <summary>El editor guarda un borrador; la primera vez la OT queda a su nombre.</summary>
    public sealed record Trazar : EventoOt;

    /// <summary>El editor tira su borrador.</summary>
    public sealed record Descartar : EventoOt;

    public sealed record EnviarAAutorizacion : EventoOt;

    /// <summary>El Director devuelve el trazo al editor con motivo.</summary>
    public sealed record Regresar(string Motivo) : EventoOt;

    /// <summary>El Director aplica el trazo; la OT se cierra.</summary>
    public sealed record Autorizar : EventoOt;

    /// <summary>El Director la cancela con motivo: rechazo definitivo (RF-CAS-04) o controversia a favor del propietario.</summary>
    public sealed record Cancelar(string Motivo) : EventoOt;

    /// <summary>
    /// RF-CAS-04 (#236): el Director devuelve al Gestor, con motivo, un movimiento sin trazo (baja o cambio de
    /// propietario) para que pida al solicitante lo que haga falta.
    /// </summary>
    public sealed record Devolver(string Motivo) : EventoOt;

    /// <summary>El Gestor reenvía la orden devuelta: la misma orden vuelve a «por autorizar».</summary>
    public sealed record Reenviar : EventoOt;

    public string Nombre => this switch
    {
        Trazar => "trazar",
        Descartar => "descartar",
        EnviarAAutorizacion => "enviar a autorización",
        Regresar => "regresar",
        Autorizar => "autorizar",
        Devolver => "devolver",
        Reenviar => "reenviar",
        _ => "cancelar",
    };
}

public sealed class OrdenTrabajo
{
    public required long Id { get; init; }
    public required TramiteId TramiteId { get; init; }
    public required TipoTramite Tipo { get; init; }
    public required EstadoOt Estado { get; set; }
    public required UsuarioId AbiertaPor { get; init; }
    public UsuarioId? ResponsableId { get; init; }
    public UsuarioId? EditorId { get; set; }
    public UsuarioId? AutorizadaPor { get; set; }
    public string? Observaciones { get; set; }

    /// <summary>Valida rol, separación de funciones y estado; muta la orden.</summary>
    public void Aplicar(EventoOt evento, Actor actor, bool hayBorrador)
    {
        ArgumentNullException.ThrowIfNull(evento);
        ArgumentNullException.ThrowIfNull(actor);
        var rol = evento is EventoOt.Regresar or EventoOt.Autorizar or EventoOt.Cancelar or EventoOt.Devolver ? Rol.Director : Rol.Gestor;
        if (actor.Rol != rol)
        {
            throw new Prohibido("este paso de la orden de trabajo no te corresponde");
        }
        if (rol == Rol.Gestor && (ResponsableId ?? EditorId) is { } e && e != actor.UsuarioId)
        {
            throw new Prohibido("la orden de trabajo la traza otro gestor");
        }
        Estado = (Estado, evento) switch
        {
            (EstadoOt.Abierta or EstadoOt.EnTrazo, EventoOt.Trazar) => Trazar(actor),
            (EstadoOt.EnTrazo, EventoOt.Descartar) => EstadoOt.Abierta,
            (EstadoOt.EnTrazo, EventoOt.EnviarAAutorizacion) when hayBorrador => EstadoOt.PorAutorizar,
            (EstadoOt.EnTrazo, EventoOt.EnviarAAutorizacion) => throw new Conflicto("Traza el predio antes de enviarlo"),
            (EstadoOt.PorAutorizar, EventoOt.Regresar) when SeDevuelveAlGestor(Tipo) => throw new Conflicto("Este movimiento no tiene trazo: devuélvelo al Gestor"),
            (EstadoOt.PorAutorizar, EventoOt.Regresar r) => ConMotivo(r.Motivo, EstadoOt.EnTrazo),
            (EstadoOt.PorAutorizar, EventoOt.Devolver d) when SeDevuelveAlGestor(Tipo) => ConMotivo(d.Motivo, EstadoOt.Devuelta),
            (EstadoOt.PorAutorizar, EventoOt.Devolver) => throw new Conflicto("Este movimiento se regresa al trazo"),
            (EstadoOt.Devuelta, EventoOt.Reenviar) => EstadoOt.PorAutorizar,
            (EstadoOt.Abierta or EstadoOt.EnTrazo or EstadoOt.PorAutorizar, EventoOt.Cancelar c) => ConMotivo(c.Motivo, EstadoOt.Cancelada),
            (EstadoOt.PorAutorizar, EventoOt.Autorizar) => Autorizar(actor),
            _ => throw new TransicionInvalida("orden de trabajo", EnumBd.Texto(Estado), evento.Nombre),
        };
    }

    /// <summary>
    /// RF-CAS-04 (#236): baja y cambio de propietario no se trazan; el Director los devuelve al Gestor. Alta, fusión
    /// y subdivisión regresan al trazo; el cambio de zona está retirado (RF-RET-01).
    /// </summary>
    public static bool SeDevuelveAlGestor(TipoTramite tipo) => tipo is TipoTramite.Baja or TipoTramite.CambioPropietario;

    private EstadoOt Trazar(Actor actor)
    {
        EditorId = actor.UsuarioId;
        return EstadoOt.EnTrazo;
    }

    /// <summary>
    /// RF-CAS-04 (#236): si el trámite vence mientras la orden está devuelta al Gestor, la orden se cancela con el motivo
    /// del vencimiento. Lo hace el sistema; no hay Director que decida.
    /// </summary>
    public void CancelarPorVencimiento(string motivo)
    {
        if (Estado != EstadoOt.Devuelta)
        {
            throw new TransicionInvalida("orden de trabajo", EnumBd.Texto(Estado), "vencer");
        }
        Estado = ConMotivo(motivo, EstadoOt.Cancelada);
    }

    /// <summary>
    /// #490 (RF-MOV-08): el alta venció sin pagar la diferencia; su orden, enviada a autorizar, se cancela con ese motivo.
    /// Lo hace el sistema.
    /// </summary>
    public void CancelarPorFaltaDePago(string motivo)
    {
        if (Estado != EstadoOt.PorAutorizar)
        {
            throw new TransicionInvalida("orden de trabajo", EnumBd.Texto(Estado), "vencer por falta de pago");
        }
        Estado = ConMotivo(motivo, EstadoOt.Cancelada);
    }

    /// <summary>RF-MOV-10 (#692): el Gestor canceló el alta de un bien exento antes de enviar el trazo.</summary>
    public void CancelarPorSolicitante(string motivo)
    {
        if (Estado is not (EstadoOt.Abierta or EstadoOt.EnTrazo))
        {
            throw new TransicionInvalida("orden de trabajo", EnumBd.Texto(Estado), "cancelar");
        }
        Estado = ConMotivo(motivo, EstadoOt.Cancelada);
    }

    private EstadoOt ConMotivo(string motivo, EstadoOt a)
    {
        var m = motivo.Trim();
        if (m.Length == 0)
        {
            throw new Validacion("motivo", "El motivo es obligatorio");
        }
        Observaciones = m;
        return a;
    }

    private EstadoOt Autorizar(Actor actor)
    {
        // RF-EDI-04 / §4.2: ni quien trazó ni quien abrió la OT la autorizan.
        if (actor.UsuarioId == EditorId || actor.UsuarioId == AbiertaPor)
        {
            throw new SeparacionFunciones("quien traza o abre la orden no la autoriza");
        }
        AutorizadaPor = actor.UsuarioId;
        return EstadoOt.Cerrada;
    }
}

/// <summary>Resultado de validar un trazo contra el municipio, las manzanas y los predios vivos.</summary>
/// <param name="Valida"><c>false</c> = el polígono se cruza consigo mismo (lo demás no se evalúa).</param>
/// <param name="AreaM2">Área en UTM 15N (RF-EDI-02).</param>
/// <param name="Manzana">Número de la manzana que lo contiene, si alguna.</param>
/// <param name="Traslape">Clave (o «en trámite N») del primer predio con el que se traslapa.</param>
/// <param name="SectorRural">Número disponible al validar un alta rural sin manzana.</param>
public sealed record ValidacionTrazo(bool Valida, decimal AreaM2, bool DentroMunicipio, string? Manzana, string? Traslape, string? SectorRural = null)
{
    /// <summary>RF-EDI-03: dentro del municipio, sin traslape y con manzana o sector rural previsto.</summary>
    public bool EsValido => Valida && DentroMunicipio && (Manzana is not null || SectorRural is not null) && Traslape is null;

    /// <summary>El primer problema, para el 422 al guardar.</summary>
    public string? Problema() =>
        !Valida ? "El polígono se cruza consigo mismo"
        : !DentroMunicipio ? "El trazo queda fuera del límite municipal"
        : Manzana is null && SectorRural is null ? "El trazo no cae dentro de una manzana"
        : Traslape is { } p ? $"El trazo se encima con el predio {p}"
        : null;
}

/// <summary>Renglón de la lista de órdenes.</summary>
public sealed record ResumenOt(
    long Id,
    EstadoOt Estado,
    string Tipo,
    string TramiteFolio,
    string Titular,
    string? Colonia,
    DateTimeOffset AbiertaEn,
    string? Editor);

/// <summary>
/// Papel del predio en la OT: el que ya existe y cambia o se da de baja (origen), o el que queda (resultado).
/// Alta: un resultado; fusión: el lote menor es el resultado y los demás origen; subdivisión: la madre es
/// origen y los lotes nacen al autorizar.
/// </summary>
public enum RolOt
{
    Origen,
    Resultado,
}

/// <param name="SuperficieM2">Calculada (UTM 15N) si ya tiene geometría; la de la escritura si no; null si no se declaró (#1139).</param>
/// <param name="Contorno">Geometría vigente: anillos <c>[lng, lat]</c> sin vértice de cierre, uno por parte.</param>
/// <param name="Lotes">Borrador del editor: un polígono por lote.</param>
public sealed record PredioOt(
    PredioId PredioId,
    Guid Uuid,
    RolOt Rol,
    string? Clave,
    string Estado,
    decimal? SuperficieM2,
    IReadOnlyList<double[][]> Contorno,
    IReadOnlyList<double[][]> Lotes);

/// <summary>Manzana más cercana al punto declarado; <paramref name="Id"/> es el de las teselas del mapa.</summary>
public sealed record ManzanaCercana(long Id, string Numero, int DistanciaM);

/// <summary>#490: propuesta de manzana de la orden que espera la decisión del Director; mientras exista no se propone otra.</summary>
public sealed record PropuestaManzanaOt(long Id, string Descripcion, DateTimeOffset PropuestaEn);

/// <summary>
/// #490: región donde puede ir la manzana que propone el Gestor. <paramref name="DistanciaM"/> es 0 si el punto cae dentro;
/// <paramref name="SiguienteNumero"/> es el que sigue al más alto de la región (contando las propuestas pendientes), o el
/// primero libre si ya se llegó a 999; <c>null</c> si no queda ninguno. <paramref name="Ocupados"/> son los números que
/// ya tienen una manzana o una propuesta pendiente, para ofrecer a mano solo los libres.
/// </summary>
public sealed record RegionManzana(long Id, string Nombre, int DistanciaM, int? SiguienteNumero, IReadOnlyList<int> Ocupados);

public sealed record CambioZona(TipoZona? Actual, TipoZona Propuesta, string Motivo);

/// <summary>#506: la calle y las «entre calles» que declaró quien pidió el alta, del catálogo del mapa.</summary>
/// <param name="Calle">Null si la escribió como referencia (va en el domicilio).</param>
/// <param name="CalleDelTrazo">La calle del tramo más cercano al lote trazado; la que tendrá el predio al activarse.</param>
/// <param name="Coincide">Si la calle declarada es la del trazo; null sin calle declarada o sin trazo.</param>
public sealed record CalleDeclarada(string? Calle, IReadOnlyList<string> EntreCalles, string? CalleDelTrazo, bool? Coincide);

/// <param name="Identificador">CURP o, si no tiene, RFC.</param>
/// <param name="Porcentaje">Parte del predio que tiene hoy; <c>null</c> en quien transmite y quien recibe.</param>
public sealed record PersonaCambio(string Nombre, string? Identificador, decimal? Porcentaje = null);

/// <summary>#1063 (RF-MOV-11): qué pide un cambio de propietario y quiénes son los dueños vigentes.</summary>
/// <param name="Motivo">Null en trámites anteriores a que se pidiera.</param>
/// <param name="Porcentaje">Parte del predio que recibe el titular del trámite.</param>
/// <param name="Transmite">Null si el solicitante no lo indicó o sus datos no son los de un dueño vigente.</param>
public sealed record CambioOt(MotivoCambio? Motivo, decimal Porcentaje, PersonaCambio Recibe, PersonaCambio? Transmite, IReadOnlyList<PersonaCambio> Duenos);

/// <summary>Lo que el editor necesita para trazar.</summary>
/// <param name="CajaColonia">[oeste, sur, este, norte] de la colonia declarada, para acercar el mapa.</param>
/// <param name="Oposicion">Cambio de propietario: plazo y oposición (RF-MOV-02).</param>
/// <param name="Zona">Cambio de zona: la vigente del predio y la propuesta.</param>
/// <param name="Cercana">Alta sin manzana: la más cercana al punto del ciudadano, para empezar a trazar.</param>
/// <param name="PropuestaManzana">Propuesta de manzana pendiente de la orden (#490).</param>
/// <param name="CalleDeclarada">Alta: la calle que declaró el solicitante (#506).</param>
public sealed record DetalleOt(
    ResumenOt Resumen,
    TipoTramite TipoTramite,
    UsuarioId AbiertaPor,
    UsuarioId? EditorId,
    string? Observaciones,
    IReadOnlyList<PredioOt> Predios,
    string? Domicilio,
    double[]? CajaColonia,
    Oposicion? Oposicion,
    CambioZona? Zona,
    double[]? Punto = null,
    string? Terreno = null,
    ManzanaCercana? Cercana = null,
    PropuestaManzanaOt? PropuestaManzana = null,
    CalleDeclarada? CalleDeclarada = null)
{
    /// <summary>Cambio de propietario: lo que el Director necesita para decidir (#1063).</summary>
    public CambioOt? Cambio { get; init; }

    /// <summary>Renglón que guarda el trazo: la madre en una subdivisión, el resultado en lo demás.</summary>
    public PredioOt? Trazo()
    {
        var rol = TipoTramite == TipoTramite.Subdivision ? RolOt.Origen : RolOt.Resultado;
        return Predios.FirstOrDefault(p => p.Rol == rol);
    }

    public IReadOnlyList<double[][]> Lotes() => Trazo()?.Lotes ?? [];

    /// <summary>
    /// Huella del borrador guardado. El editor la manda al guardar: si en la base ya hay otro trazo (otra pestaña, otra
    /// persona), el guardado se rechaza en vez de pisarlo sin aviso.
    /// </summary>
    public string VersionBorrador() =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(Lotes())))[..16];

    /// <summary>Los predios de la propia OT no cuentan como traslape (la madre, los que se fusionan).</summary>
    public IReadOnlyList<PredioId> Excluir() => [.. Predios.Select(p => p.PredioId)];

    /// <summary>Referencia de la escritura (alta) o la madre (subdivisión). En la fusión se obtiene de la unión en PostGIS.</summary>
    public decimal? SuperficieReferencia()
    {
        var medidas = Predios.Where(p => TipoTramite != TipoTramite.Subdivision || p.Rol == RolOt.Origen).Select(p => p.SuperficieM2).ToArray();
        return Array.Exists(medidas, m => m is null) ? null : medidas.Sum();
    }
}

/// <summary>La visita más reciente de un trámite (RF-CAS-03).</summary>
public enum EstadoVisita
{
    SinVisita,
    Pendiente,
    Improcedente,
    Procedente,
}

/// <summary>Fusión: lo que el trazo deja fuera de la unión de los predios y lo que agrega fuera de ella, en m².</summary>
public sealed record DiferenciaUnion(decimal FaltaM2, decimal SobraM2);

/// <summary>Validación del trazo completo de la OT (uno o varios lotes).</summary>
/// <param name="DentroOrigen">Subdivisión: los lotes quedan dentro de la madre.</param>
/// <param name="Cuadra">Subdivisión (RF-MOV-04): la suma de los lotes es la superficie de la madre.</param>
public sealed record ValidacionOt(
    IReadOnlyList<ValidacionTrazo> Lotes,
    decimal AreaM2,
    decimal? ReferenciaM2,
    bool? DentroOrigen,
    bool? Cuadra,
    string? Problema)
{
    public bool EsValida => Problema is null;
}

public static class ReglasOrdenes
{
    /// <summary>
    /// RF-MOV-08 (EVE-4): el plano del alta solo va a autorización si la visita más reciente fue procedente
    /// (<c>null</c> = puede enviarse).
    /// </summary>
    public static string? MotivoVisita(EstadoVisita visita) => visita switch
    {
        EstadoVisita.SinVisita => "Falta la visita al predio: prográmala y registra su resultado antes de enviar el plano",
        EstadoVisita.Pendiente => "La visita al predio aún no tiene resultado",
        EstadoVisita.Improcedente => "La visita al predio resultó improcedente: programa otra o rechaza el trámite",
        _ => null,
    };

    /// <summary>#1054: el plano del alta se traza con lo visto en campo, después de una visita procedente (<c>null</c> = puede trazarse).</summary>
    public static string? MotivoParaTrazar(EstadoVisita visita) => visita switch
    {
        EstadoVisita.SinVisita => "Primero programa la visita al predio y registra su resultado; después podrás trazar",
        EstadoVisita.Pendiente => "Primero registra el resultado de la visita al predio; después podrás trazar",
        EstadoVisita.Improcedente => "La visita al predio resultó improcedente: programa otra; cuando proceda podrás trazar",
        _ => null,
    };

    /// <summary>Tolerancia para cuadrar superficies: 0.5 % de la referencia, y al menos 1 m².</summary>
    public static decimal Tolerancia(decimal referenciaM2) => Math.Max(referenciaM2 * 0.005m, 1m);

    /// <summary>
    /// Reglas de conjunto sobre la validación de cada lote. <paramref name="encimados"/>: algún par de lotes
    /// comparte interior. ponytail (Rust): tolerancia fija de 1 m² o 0.5 % para cuadrar la subdivisión.
    /// <paramref name="union"/>: en la fusión (RF-MOV-03, EVE-3), cuánto se aparta el trazo de la unión de los predios.
    /// <paramref name="huecoM2"/>: en la subdivisión (#1067), lo que la unión de los lotes deja sin cubrir de la madre.
    /// </summary>
    public static ValidacionOt Evaluar(TipoTramite tipo, IReadOnlyList<ValidacionTrazo> lotes, bool encimados, bool? dentroOrigen, decimal? referencia, DiferenciaUnion? union = null, decimal? huecoM2 = null)
    {
        ArgumentNullException.ThrowIfNull(lotes);
        var area = lotes.Sum(l => l.AreaM2);
        var subdivision = tipo == TipoTramite.Subdivision;
        // Solo un alta puede no tener referencia, y ahí no se compara nada contra ella.
        var referenciaM2 = referencia ?? 0m;
        var tolerancia = Tolerancia(referenciaM2);
        bool? cuadra = subdivision ? Math.Abs(area - referenciaM2) <= tolerancia : null;
        var fusion = tipo == TipoTramite.Fusion ? union : null;
        var varios = lotes.Count > 1;
        var primero = lotes.Select((l, i) => (I: i, P: l.Problema())).FirstOrDefault(x => x.P is not null);
        var problema =
            lotes.Count == 0 ? "Traza el predio"
            : subdivision && lotes.Count < 2 ? "La subdivisión necesita al menos dos lotes"
            : !subdivision && varios ? "Traza un solo polígono"
            : primero.P is { } p ? (varios ? $"Lote {primero.I + 1}: {p}" : p)
            : encimados ? "Los lotes se enciman entre sí"
            : dentroOrigen == false ? "Los lotes salen del predio madre"
            : subdivision && huecoM2 > tolerancia ? string.Create(
                CultureInfo.InvariantCulture,
                $"Los lotes dejan sin cubrir {Math.Round(huecoM2.Value, 2):0.##} m² del predio madre")
            : fusion is { } f && f.FaltaM2 > tolerancia ? string.Create(
                CultureInfo.InvariantCulture,
                $"El trazo deja fuera {Math.Round(f.FaltaM2, 2):0.##} m² de los predios que se fusionan")
            : fusion is { } g && g.SobraM2 > tolerancia ? string.Create(
                CultureInfo.InvariantCulture,
                $"El trazo agrega {Math.Round(g.SobraM2, 2):0.##} m² fuera de los predios que se fusionan")
            : cuadra == false ? string.Create(
                CultureInfo.InvariantCulture,
                $"La suma de los lotes ({Math.Round(area, 2)} m²) no cuadra con el predio madre ({Math.Round(referenciaM2, 2)} m²)")
            : null;
        return new ValidacionOt(lotes, area, referencia, dentroOrigen, cuadra, problema);
    }
}

/// <summary>Datos para asignar la clave al autorizar: manzana que contiene el trazo.</summary>
/// <param name="Siguiente">Siguiente número de lote libre de la manzana (el mayor + 1); puede pasar de 999.</param>
public sealed record UbicacionClave(long ManzanaId, string Zona, string Region, string Manzana, int Siguiente)
{
    /// <summary>La clave catastral guarda el lote en 3 dígitos: del 001 al 999.</summary>
    public const int LoteMaximo = 999;

    /// <summary>Lote de 3 dígitos. Solo es válido si <see cref="Alcanzan"/> da verdadero para ese lote.</summary>
    public string Lote => Siguiente.ToString("000", CultureInfo.InvariantCulture);

    /// <summary>
    /// RF-MOV-04 (EVE-2): si quedan claves para <paramref name="lotes"/> lotes nuevos en la manzana. Antes, el lote 1000
    /// se recortaba a «100», una clave que ya existía.
    /// </summary>
    public bool Alcanzan(int lotes) => lotes >= 1 && Siguiente >= 1 && Siguiente + lotes - 1 <= LoteMaximo;

    /// <summary>Por qué no alcanzan las claves, para el Director.</summary>
    public string SinClaves(int lotes) =>
        $"La manzana {Manzana} ya no tiene claves de lote libres para {lotes} " + (lotes == 1 ? "predio nuevo" : "lotes nuevos")
        + $": el siguiente sería el {Siguiente} y el máximo es el {LoteMaximo}";
}

/// <summary>
/// Persistencia de las órdenes. Lo que devuelve <c>string?</c> en los que aplican el movimiento es el motivo
/// con que los triggers de PostGIS lo rechazaron (traslape que apareció entretanto, fuera de manzana o clave
/// repetida); <c>null</c> = aplicado. En Rust era <c>Aplicado = ResultadoInfra&lt;Result&lt;(), String&gt;&gt;</c>.
/// </summary>
public interface IRepoOrdenes
{
    /// <summary>#1130: folio del alta abierta de quien consulta con los mismos datos del predio, o <c>null</c>.</summary>
    Task<string?> AltaIgualAbierta(UsuarioId usuario, string tipoPredio, decimal? superficieM2, long? colonia, string domicilio, double[]? punto, CancellationToken ct = default);

    /// <summary>RF-MOV-01: predio en trámite (sin geometría ni clave) que solo ve quien lo pide.</summary>
    Task<PredioId> CrearPredioEnTramite(string tipoPredio, decimal? superficieM2, long? colonia, string domicilio, double[]? punto, string? terreno, long? calle, long[]? entreCalles, string? numeroExterior, CancellationToken ct = default);

    /// <summary>#1139: si el punto está en el municipio (límite de INEGI, con 50 m de tolerancia).</summary>
    Task<bool> EnMunicipio(double lng, double lat, CancellationToken ct = default);

    /// <summary>
    /// RF-MOV-01: la colonia del punto que marcó el ciudadano: la que lo contiene o, en un hueco entre colonias, la que
    /// pase a 50 m o menos. Si <paramref name="preferida"/> pasa a 50 m o menos, gana ella: un terreno en la orilla
    /// puede quedar del otro lado del trazo de la colonia. <c>null</c> si no hay ninguna cerca.
    /// </summary>
    Task<Catastro.Core.Predios.Colonia?> ColoniaDelPunto(double lng, double lat, long? preferida = null, CancellationToken ct = default);

    /// <summary>#506: el campo y el mensaje si una calle declarada no existe o no pasa a 500 m o menos del punto.</summary>
    Task<(string Campo, string Mensaje)?> ValidarCalles(long? calle, long[] entreCalles, double[]? punto, CancellationToken ct = default);

    /// <summary>
    /// RF-MOV-03/04/05, RF-MOR-03/05: si quien consulta es dueño vigente del predio (con identidad probada). Ver el predio
    /// no basta: quien lo sigue, lo tiene por instrumento o lo vinculó y ya lo vendió no abre fusión, subdivisión ni baja.
    /// </summary>
    Task<bool> EsDuenoVigente(PredioId predio, CancellationToken ct = default);

    /// <summary>
    /// RF-MOV-03 (EVE-3): área de la unión cerrada en m² (UTM 15N) y, si hay un trazo válido,
    /// cuánto deja fuera de la unión y cuánto agrega fuera de ella.
    /// </summary>
    Task<(decimal AreaM2, DiferenciaUnion? Diferencia)> DiferenciaConUnion(IReadOnlyList<PredioId> predios, string? geojson, CancellationToken ct = default);

    /// <summary>RF-MOV-08 (EVE-4): cómo quedó la visita más reciente del trámite (por su fecha, #1055).</summary>
    Task<EstadoVisita> UltimaVisita(TramiteId tramite, CancellationToken ct = default);

    /// <summary>#628 / #1055: el último resultado registrado (por la fecha de la visita) fue «no procede». Una visita
    /// pendiente programada después no lo borra: hace falta que otra visita proceda.</summary>
    Task<bool> UltimoResultadoImprocedente(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-MOV-03/04/05: por qué no procede el movimiento sobre estos predios (<c>null</c> = procede).</summary>
    Task<string?> MotivoNoMovimiento(TipoTramite tipo, IReadOnlyList<PredioId> predios, CancellationToken ct = default);

    Task<IReadOnlyList<ResumenOt>> ListarOrdenesTrabajo(IReadOnlyList<EstadoOt> estados, CancellationToken ct = default);

    Task<DetalleOt?> DetalleOrdenTrabajo(long id, CancellationToken ct = default);

    Task<OrdenTrabajo?> OrdenTrabajoParaActualizar(long id, CancellationToken ct = default);

    Task GuardarOrdenTrabajo(OrdenTrabajo ot, CancellationToken ct = default);

    /// <summary><paramref name="geojson"/> = un Polygon en WGS84. <paramref name="excluir"/>: predios de la misma OT.</summary>
    Task<ValidacionTrazo> ValidarTrazo(IReadOnlyList<PredioId> excluir, string geojson, PredioId? alta, CancellationToken ct = default);

    Task CrearSectorRural(long ot, CancellationToken ct = default);

    /// <summary>¿Algún par de lotes comparte interior? ¿Quedan dentro de <paramref name="origen"/>?</summary>
    /// <summary>#1067: si los lotes se enciman, si caben en la madre y cuántos m² de la madre dejan sin cubrir.</summary>
    Task<(bool Encimados, bool? Dentro, decimal? HuecoM2)> RevisarLotes(PredioId? origen, IReadOnlyList<string> lotes, CancellationToken ct = default);

    /// <summary>Lista vacía = descartar el borrador.</summary>
    Task GuardarLotes(long ot, PredioId predio, IReadOnlyList<string> lotes, CancellationToken ct = default);

    /// <summary>RF-EDI-05: índices de <paramref name="lotes"/> en espiral horaria dentro de su manzana, desde el noroeste.</summary>
    Task<IReadOnlyList<int>> OrdenEspiral(IReadOnlyList<string> lotes, CancellationToken ct = default);

    /// <summary>Manzana que contiene la geometría y su siguiente lote libre.</summary>
    Task<UbicacionClave?> UbicacionParaClave(string geojson, CancellationToken ct = default);

    /// <summary>Predio nuevo de una subdivisión: copia los datos de la madre, en trámite y en la OT.</summary>
    Task<PredioId> NuevoLote(long ot, PredioId madre, string geojson, CancellationToken ct = default);

    /// <summary>
    /// Activa un predio nuevo con su trazo y clave; propietarios: los de <paramref name="copiarDe"/> o el titular
    /// del trámite al 100 %. Deja la ficha catastral con <paramref name="causa"/>.
    /// </summary>
    Task<string?> ActivarPredio(long ot, TramiteId tramite, PredioId predio, string geojson, UbicacionClave u, char digito, PredioId? copiarDe, string causa, CancellationToken ct = default);

    /// <summary>Nueva geometría de un predio que ya tiene clave (el resultado de una fusión).</summary>
    Task<string?> CambiarGeometriaPredio(long ot, TramiteId tramite, PredioId predio, string geojson, string causa, CancellationToken ct = default);

    /// <summary>Fija la zona propia del predio y deja la ficha.</summary>
    Task AplicarZona(TramiteId tramite, PredioId predio, TipoZona zona, string causa, CancellationToken ct = default);

    /// <summary>RF-MOV-05: baja sin borrar nada; cierra la propiedad vigente y deja la ficha.</summary>
    /// <summary>
    /// #1158, #1168: el predio del alta o de la fusión y los lotes de la subdivisión reciben su predial del año, desde el bimestre en curso.
    /// Lo que el predio ya tenía no cambia.
    /// </summary>
    Task GenerarPredial(TramiteId tramite, CancellationToken ct = default);

    Task DarDeBajaPredio(TramiteId tramite, PredioId predio, string causa, CancellationToken ct = default);
}
