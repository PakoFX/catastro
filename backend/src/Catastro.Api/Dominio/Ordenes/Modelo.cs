using System.Globalization;
using Catastro.Core;
using Catastro.Core.Ordenes;

namespace Catastro.Api.Dominio.Ordenes;

// DTOs del editor cartográfico, del alta en línea y de los movimientos (portado de dominio/ordenes/modelo.rs y de
// los cuerpos de propiedad.rs y zona.rs). Superficies como texto decimal ("250.00"); coordenadas [lng, lat] WGS84.

/// <param name="TipoPredio"><c>urbano</c>, <c>suburbano</c> o <c>rural</c>.</param>
/// <param name="SuperficieM2">Superficie según la escritura, como texto decimal (<c>"250.00"</c>). Opcional: si falta, se mide en la visita (#1139).</param>
/// <param name="ColoniaId">Con un punto que no cae en ninguna colonia puede faltar: queda por definir (#1139).</param>
/// <param name="Domicilio">Calle y número. Con <c>calle_id</c>, la calle es la del catálogo; sin ella, es una referencia.</param>
/// <param name="CalleId">#506: calle del catálogo del mapa (<c>GET /calles/cercanas</c>).</param>
/// <param name="EntreCalles">#506: hasta dos calles del catálogo entre las que está el terreno.</param>
/// <param name="NumeroExterior">#1173: el número de <c>domicilio</c>, aparte; al autorizar queda en la ficha del predio. Sin número, falta.</param>
public sealed record SolicitudAlta(string TipoPredio, string? SuperficieM2, long? ColoniaId, string Domicilio, double[]? Punto = null, string? Terreno = null, long? CalleId = null, long[]? EntreCalles = null, string? NumeroExterior = null)
{
    public DatosAlta Datos() => new(
        TipoPredio,
        string.IsNullOrWhiteSpace(SuperficieM2) ? null : decimal.TryParse(SuperficieM2, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var s)
            ? s
            : throw new Validacion("superficie_m2", "El dato no tiene el formato esperado"),
        ColoniaId,
        Domicilio,
        Punto,
        Terreno,
        CalleId,
        EntreCalles,
        string.IsNullOrWhiteSpace(NumeroExterior) ? null : NumeroExterior.Trim());
}

/// <param name="Tipo"><c>fusion</c>, <c>subdivision</c> o <c>baja</c>.</param>
/// <param name="Predios">Fusión: dos o más predios colindantes; subdivisión y baja: uno.</param>
/// <param name="Causa">Solo en la baja: <c>duplicado</c>, <c>error_registro</c>, <c>via_publica</c> o <c>sentencia</c>.</param>
public sealed record SolicitudMovimiento(string Tipo, Guid[] Predios, string? Causa);

/// <summary>Lotes del trazo: cada uno, vértices <c>[longitud, latitud]</c> en WGS84; el anillo se cierra solo.</summary>
/// <param name="Version"><c>version_borrador</c> del detalle que se editó. Si el borrador guardado ya es otro, 409.</param>
public sealed record Trazo(double[][][] Poligonos, string? Version = null);

/// <summary>Manzana propuesta para un lote que aún no tiene cobertura, con ambos trazos en WGS84.</summary>
/// <param name="Region">Región <c>existente</c> (por omisión), <c>ampliar</c> o <c>nueva</c>. Para una nueva se toma la zona de Objetivo y se usa la manzana 001.</param>
/// <param name="TipoZona">Obligatorio para una región nueva. Elige <c>urbana</c>, <c>suburbana</c> o <c>rural</c>.</param>
/// <param name="NombreRegion">Nombre opcional de la región nueva, de hasta 120 caracteres.</param>
public sealed record SolicitudManzanaOt(
    long Objetivo, int Numero, double[][] Lote, double[][] Poligono, string Motivo,
    string? Region = null, string? TipoZona = null, string? NombreRegion = null);

/// <param name="Clave">Clave catastral de 22 dígitos (los espacios se ignoran).</param>
/// <param name="Motivo"><c>compra</c> (o donación), <c>herencia</c> o <c>sentencia</c>; por omisión <c>compra</c>.</param>
/// <param name="Porcentaje">Parte que se transmite, de 0.01 a 100; por omisión 100.</param>
/// <param name="Transmite">CURP o RFC de quien transmite; obligatorio si no es el 100 %.</param>
public sealed record SolicitudCambioPropietario(string Clave, string? Motivo, decimal? Porcentaje, string? Transmite)
{
    public DatosCambio Datos() => new(
        Clave,
        EnumBd.TryParse<MotivoCambio>(Motivo ?? "compra", out var m) ? m : throw new Validacion("motivo", "Elige compra, herencia o sentencia"),
        Porcentaje ?? 100m,
        Transmite);
}

/// <param name="Motivo">Por qué no reconoces la venta (10 a 2000 caracteres).</param>
public sealed record CuerpoOposicion(string Motivo);

/// <param name="AFavor"><c>comprador</c> o <c>propietario</c>.</param>
/// <param name="OposicionId">Cuál oposición; hace falta si hay varias sin resolver.</param>
public sealed record CuerpoControversia(string AFavor, string Motivo, long? OposicionId = null);

internal static class TextoOrden
{
    public static string Decimal(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    public static string? Decimal(decimal? d) => d?.ToString(CultureInfo.InvariantCulture);

    /// <summary>Uno o varios estados separados por coma; por omisión las abiertas.</summary>
    public static IReadOnlyList<EstadoOt> Estados(string? texto) =>
        [.. (texto ?? "abierta,en_trazo,por_autorizar").Split(',').Select(e =>
            EnumBd.TryParse<EstadoOt>(e.Trim(), out var x) ? x : throw new Validacion("estado", "Estado de orden desconocido"))];
}

/// <param name="Valida"><c>false</c> = el polígono se cruza consigo mismo.</param>
/// <param name="Traslape">Clave del predio con el que se encima.</param>
public sealed record ValidacionLote(bool Valida, string AreaM2, bool DentroMunicipio, string? Manzana, string? Traslape);

/// <summary>RF-EDI-03 / RF-MOV-04: cómo valida el trazo completo.</summary>
/// <param name="Valida">Sin problema: se puede guardar y enviar.</param>
/// <param name="AreaM2">Suma de los lotes en m² (UTM 15N).</param>
/// <param name="ReferenciaM2">Escritura (alta, null si no se declaró), área de la unión con los huecos cerrados (fusión) o predio madre (subdivisión).</param>
/// <param name="DentroMunicipio">Todos los lotes dentro del municipio.</param>
/// <param name="Manzana">Manzana del primer lote.</param>
/// <param name="SectorRural">Número previsto para un alta rural sin manzana. Se asigna al autorizar.</param>
/// <param name="Traslape">Primer predio con el que algún lote se encima.</param>
/// <param name="DentroOrigen">Subdivisión: los lotes quedan dentro de la madre.</param>
/// <param name="Cuadra">Subdivisión: la suma de los lotes cuadra con la madre.</param>
/// <param name="Problema">Primer problema en lenguaje llano; <c>null</c> si el trazo se puede guardar.</param>
public sealed record ValidacionTrazoDto(
    bool Valida,
    string AreaM2,
    string? ReferenciaM2,
    bool DentroMunicipio,
    string? Manzana,
    string? SectorRural,
    string? Traslape,
    bool? DentroOrigen,
    bool? Cuadra,
    string? Problema,
    IReadOnlyList<ValidacionLote> Lotes)
{
    public static ValidacionTrazoDto De(ValidacionOt v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new(
            v.EsValida,
            TextoOrden.Decimal(v.AreaM2),
            TextoOrden.Decimal(v.ReferenciaM2),
            v.Lotes.Count > 0 && v.Lotes.All(l => l.DentroMunicipio),
            v.Lotes.Select(l => l.Manzana).FirstOrDefault(m => m is not null),
            v.Lotes.Select(l => l.SectorRural).FirstOrDefault(m => m is not null),
            v.Lotes.Select(l => l.Traslape).FirstOrDefault(t => t is not null),
            v.DentroOrigen,
            v.Cuadra,
            v.Problema,
            [.. v.Lotes.Select(l => new ValidacionLote(l.Valida, TextoOrden.Decimal(l.AreaM2), l.DentroMunicipio, l.Manzana, l.Traslape))]);
    }
}

/// <param name="Estado"><c>abierta</c>, <c>en_trazo</c>, <c>por_autorizar</c>, <c>cerrada</c> o <c>cancelada</c>.</param>
public sealed record ResumenOrden(
    long Id,
    string Estado,
    string Tipo,
    string TramiteFolio,
    string Titular,
    string? Colonia,
    DateTimeOffset AbiertaEn,
    string? Editor)
{
    public static ResumenOrden De(ResumenOt r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Id, EnumBd.Texto(r.Estado), r.Tipo, r.TramiteFolio, r.Titular, r.Colonia, r.AbiertaEn, r.Editor);
    }
}

/// <summary>Predio de la orden con su papel.</summary>
/// <param name="Rol"><c>origen</c> (cambia o se da de baja) o <c>resultado</c> (queda).</param>
/// <param name="Contorno">Geometría vigente: anillos <c>[lng, lat]</c>, uno por parte.</param>
public sealed record PredioOrden(Guid Uuid, string Rol, string? Clave, string Estado, string? SuperficieM2, IReadOnlyList<double[][]> Contorno);

public sealed record ZonaOrden(string? Actual, string Propuesta, string Motivo);

/// <param name="OpuestaPor">Quien se opuso, su motivo y cuándo.</param>
/// <param name="AFavor"><c>comprador</c> o <c>propietario</c>, cuando el Director ya resolvió.</param>
public sealed record OposicionRecibida(
    long Id,
    string OpuestaPor,
    string Motivo,
    DateTimeOffset OpuestaEn,
    string? AFavor,
    string? MotivoResolucion,
    string? Espera,
    string? EsperaMotivo,
    DateOnly? EsperaHasta);

/// <param name="Plazo">Último día para oponerse.</param>
/// <param name="Oposiciones">Las que llegaron, una por persona.</param>
/// <param name="DiasHabilesRestantes">Días hábiles que faltan para el último día del plazo; 0 ese día o ya vencido.</param>
public sealed record OposicionOrden(DateOnly Plazo, bool PlazoVencido, int DiasHabilesRestantes, OposicionRecibida[] Oposiciones)
{
    public static OposicionOrden De(Oposicion o)
    {
        ArgumentNullException.ThrowIfNull(o);
        return new(o.Plazo, o.PlazoVencido, o.DiasHabilesRestantes, [.. o.Presentadas.Select(x => new OposicionRecibida(
            x.Id, x.Por, x.Motivo, x.En, x.AFavor is { } a ? EnumBd.Texto(a) : null, x.MotivoResolucion, x.Espera?.Tipo, x.Espera?.Motivo, x.Espera?.Hasta))]);
    }
}

/// <param name="Identificador">CURP o, si no tiene, RFC.</param>
/// <param name="Porcentaje">Parte del predio que tiene hoy, en decimal; solo en los dueños.</param>
public sealed record PersonaOrden(string Nombre, string? Identificador, string? Porcentaje)
{
    public static PersonaOrden De(PersonaCambio p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Nombre, p.Identificador, p.Porcentaje is { } x ? TextoOrden.Decimal(x) : null);
    }
}

/// <summary>#1063: lo que el Director necesita para decidir un cambio de propietario.</summary>
/// <param name="Porcentaje">Parte del predio que recibe el titular, en decimal (<c>70.00</c>).</param>
/// <param name="Transmite">Null si no se indicó o no es un dueño vigente.</param>
public sealed record CambioOrden(string? Motivo, string Porcentaje, PersonaOrden Recibe, PersonaOrden? Transmite, PersonaOrden[] Duenos)
{
    public static CambioOrden De(CambioOt c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(c.Motivo is { } m ? EnumBd.Texto(m) : null, TextoOrden.Decimal(c.Porcentaje), PersonaOrden.De(c.Recibe),
            c.Transmite is { } t ? PersonaOrden.De(t) : null, [.. c.Duenos.Select(PersonaOrden.De)]);
    }
}

/// <summary>Detalle de la orden (en Rust: el resumen aplanado con <c>serde(flatten)</c>).</summary>
/// <param name="Observaciones">Motivo del último regreso del Director.</param>
/// <param name="Predios">Alta: el predio nuevo. Fusión: el que conserva la clave y los que se dan de baja. Subdivisión: la madre y, ya autorizada, los lotes nuevos.</param>
/// <param name="CajaColonia"><c>[oeste, sur, este, norte]</c> de la colonia declarada, para centrar el mapa.</param>
/// <param name="Lotes">Borrador: un anillo <c>[lng, lat]</c> por lote, sin vértice de cierre.</param>
/// <param name="Validacion">Cómo valida hoy el borrador (solo con la orden abierta).</param>
/// <param name="Oposicion">Cambio de propietario: plazo de oposición, oposición y resolución.</param>
/// <param name="Zona">Cambio de zona: la vigente del predio, la propuesta y el motivo.</param>
/// <param name="ManzanaCercana">Alta sin manzana: la más cercana (100 m o menos) al punto que marcó el ciudadano.</param>
/// <param name="PropuestaManzana">Propuesta de manzana de la orden que espera al Director; mientras exista no se propone otra.</param>
/// <param name="CalleDeclarada">#506: alta: la calle y las «entre calles» que declaró el solicitante, y si coincide con la del trazo.</param>
public sealed record DetalleOrden(
    long Id,
    string Estado,
    string Tipo,
    string TramiteFolio,
    string Titular,
    string? Colonia,
    DateTimeOffset AbiertaEn,
    string? Editor,
    long AbiertaPor,
    long? EditorId,
    string? Observaciones,
    IReadOnlyList<PredioOrden> Predios,
    string? Domicilio,
    double[]? CajaColonia,
    IReadOnlyList<double[][]> Lotes,
    ValidacionTrazoDto? Validacion,
    OposicionOrden? Oposicion,
    ZonaOrden? Zona,
    double[]? Punto,
    string? Terreno,
    ManzanaCercana? ManzanaCercana,
    PropuestaManzanaOt? PropuestaManzana,
    CalleDeclarada? CalleDeclarada)
{
    /// <summary>Con la orden en trazo, lo que falta en el trámite (visita, captura) para poder enviarla; <c>null</c> si nada.</summary>
    public string? FaltaParaEnviar { get; init; }

    /// <summary>Alta sin visita procedente: por qué todavía no se puede trazar (#1054); <c>null</c> si ya se puede.</summary>
    public string? FaltaParaTrazar { get; init; }

    /// <summary>Cambio de propietario: motivo, quién transmite, quién recibe y los dueños vigentes (#1063).</summary>
    public CambioOrden? Cambio { get; init; }

    /// <summary>Huella del borrador guardado; el editor la devuelve al guardar (<see cref="Trazo.Version"/>).</summary>
    public string VersionBorrador { get; init; } = "";

    public static DetalleOrden De(DetalleOt d, ValidacionOt? v)
    {
        ArgumentNullException.ThrowIfNull(d);
        var r = d.Resumen;
        return new(
            r.Id, EnumBd.Texto(r.Estado), r.Tipo, r.TramiteFolio, r.Titular, r.Colonia, r.AbiertaEn, r.Editor,
            d.AbiertaPor.Valor,
            d.EditorId?.Valor,
            d.Observaciones,
            [.. d.Predios.Select(p => new PredioOrden(p.Uuid, EnumBd.Texto(p.Rol), p.Clave, p.Estado, TextoOrden.Decimal(p.SuperficieM2), p.Contorno))],
            d.Domicilio,
            d.CajaColonia,
            d.Lotes(),
            v is null ? null : ValidacionTrazoDto.De(v),
            d.Oposicion is null ? null : OposicionOrden.De(d.Oposicion),
            d.Zona is { } z ? new ZonaOrden(z.Actual is { } a ? EnumBd.Texto(a) : null, EnumBd.Texto(z.Propuesta), z.Motivo) : null,
            d.Punto,
            d.Terreno,
            d.Cercana,
            d.PropuestaManzana,
            d.CalleDeclarada)
        { VersionBorrador = d.VersionBorrador(), Cambio = d.Cambio is { } c ? CambioOrden.De(c) : null };
    }
}

/// <summary>Cambio de propietario pedido sobre un predio tuyo.</summary>
/// <param name="Comprador">Quien dice haber comprado.</param>
/// <param name="Plazo">Último día para oponerte.</param>
/// <param name="Opuesta">Ya te opusiste; espera la resolución del Director.</param>
public sealed record OposicionAbierta(string Folio, string Clave, string Comprador, DateOnly Plazo, bool Opuesta);
