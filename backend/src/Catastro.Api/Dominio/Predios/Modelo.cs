using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Predios;
using Catastro.Core.Valores;

namespace Catastro.Api.Dominio.Predios;

// DTOs de predios y mapa (portado de dominio/predios/modelo.rs). Superficies y dinero viajan como texto
// decimal ("250.00"), nunca como flotante. Sin datos personales en el mapa.

internal static class Texto
{
    /// <summary>Decimal de la BD como texto con su escala (como <c>rust_decimal</c> con <c>serde-with-str</c>).</summary>
    public static string Decimal(decimal d) => d.ToString(CultureInfo.InvariantCulture);

    public static string? Decimal(decimal? d) => d?.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Fila de «mis predios».</summary>
/// <param name="AlCorriente">Sin adeudo predial.</param>
/// <param name="Propio">Quien consulta es dueño vigente. Solo el dueño abre fusión, subdivisión o baja; el resto lo ve por
/// seguimiento, instrumento notarial o vínculo.</param>
/// <param name="MovimientoFolio">Folio de la fusión, subdivisión, baja o cambio de propietario en curso: mientras siga abierto no
/// se pide cédula ni constancia, y si es fusión, subdivisión o baja tampoco otro movimiento (#641, #1072).</param>
/// <param name="MovimientoTipo">Tipo de ese movimiento: <c>alta</c>, <c>fusion</c>, <c>subdivision</c>, <c>baja</c> o
/// <c>cambio_propietario</c>; este último sin folio si lo pidió otra persona (#1135).</param>
/// <param name="Impedimento">Por qué no se inicia ningún trámite: <c>alta</c> (sin autorizar) o <c>sin_dueno</c> (#1135).</param>
public sealed record MiPredio(
    Guid Uuid,
    string? Clave,
    string? Colonia,
    string? CalleFrente,
    string? NumeroPostal,
    string? SuperficieM2,
    string Estado,
    bool AlCorriente,
    string? CedulaFolio,
    DateOnly? CedulaVence,
    bool Propio,
    string? MovimientoFolio,
    string? MovimientoTipo,
    string? Impedimento)
{
    public static MiPredio De(PredioMio p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Uuid, p.Clave?.Valor, p.Colonia, p.CalleFrente, p.NumeroPostal, Texto.Decimal(p.SuperficieM2),
            EnumBd.Texto(p.Estado), p.AlCorriente, p.CedulaFolio, p.CedulaVence, p.Propio, p.MovimientoFolio, p.MovimientoTipo, p.Impedimento);
    }
}

/// <summary>Ficha del predio para el panel lateral del mapa.</summary>
/// <param name="Exento">Exento de pago (dominio público, ejido, institución).</param>
/// <param name="SuperficieM2">Superficie legal (documento); null si el alta en trámite no la declaró (#1139).</param>
/// <param name="SuperficieCalcM2">Superficie calculada en UTM 15N.</param>
/// <param name="ValorAutorizado">Sin valor autorizado la cédula sale con valor provisional (RF-TRA-06).</param>
/// <param name="Titular">Titular de mayor porción + «y copropietario(s)» (RF-VIN-04).</param>
/// <param name="CedulaFolio">Folio de la cédula catastral vigente, si la hay.</param>
/// <param name="CedulaVence">Fin de la vigencia de esa cédula.</param>
/// <param name="NombreRegion">Nombre de la región catastral (la AGEB de INEGI, p. ej. «AGEB 019-0»), si lo tiene.</param>
public sealed record FichaPredioDto(
    Guid Uuid,
    string? Clave,
    string Estado,
    string TipoPredio,
    string Uso,
    string TipoRegistro,
    bool Exento,
    string? SuperficieM2,
    string? SuperficieCalcM2,
    string? Zona,
    string? Region,
    string? Manzana,
    string? Colonia,
    string? CodigoPostal,
    string? CalleFrente,
    string? NumeroPostal,
    Dinero? ValorSueloM2,
    bool ValorAutorizado,
    string? Titular,
    Dinero SaldoPredial,
    bool AlCorriente,
    string? CedulaFolio,
    DateOnly? CedulaVence,
    string? NombreRegion = null)
{
    public static FichaPredioDto De(FichaPredio f)
    {
        ArgumentNullException.ThrowIfNull(f);
        return new(f.Uuid, f.Clave?.Valor, EnumBd.Texto(f.Estado), EnumBd.Texto(f.TipoPredio), EnumBd.Texto(f.Uso),
            EnumBd.Texto(f.TipoRegistro), f.TipoRegistro.EsExento(), Texto.Decimal(f.SuperficieM2),
            f.SuperficieCalcM2 is { } s ? Texto.Decimal(s) : null, f.Zona, f.Region, f.Manzana, f.Colonia,
            f.CodigoPostal, f.CalleFrente, f.NumeroPostal, f.ValorSueloM2, f.ValorAutorizado, f.Titular,
            f.SaldoPredial, f.AlCorriente, f.CedulaFolio, f.CedulaVence, f.NombreRegion);
    }
}

/// <summary>Resultado de búsqueda.</summary>
public sealed record PredioBuscado(
    Guid Uuid,
    string? Clave,
    string? Colonia,
    string? CalleFrente,
    string? NumeroPostal,
    string Uso,
    string Estado,
    string? Titular)
{
    public static PredioBuscado De(PredioEncontrado p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Uuid, p.Clave?.Valor, p.Colonia, p.CalleFrente, p.NumeroPostal, EnumBd.Texto(p.Uso),
            EnumBd.Texto(p.Estado), p.Titular);
    }
}

/// <param name="Total">Total de coincidencias (todas las páginas).</param>
public sealed record PaginaPredios(IReadOnlyList<PredioBuscado> Elementos, long Total);

/// <summary>
/// Filtros de <c>GET /predios</c>. Llegan como texto y se leen a mano: un número mal formado es 422 en su campo
/// (y no el 400 genérico del enlazado).
/// </summary>
/// <param name="Q">Clave (prefijo, solo dígitos), titular, calle o colonia, sin importar acentos. Hasta 100 caracteres.</param>
/// <param name="Colonia"><c>id</c> de <c>GET /colonias</c>.</param>
/// <param name="Pagina">Desde 1 (por omisión 1).</param>
/// <param name="PorPagina">1 a 100 (por omisión 20).</param>
public sealed record ConsultaPredios(
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "q")] string? Q,
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "colonia")] string? Colonia,
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "pagina")] string? Pagina,
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "por_pagina")] string? PorPagina,
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "zona")] string? Zona,
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "uso")] string? Uso,
    [property: Microsoft.AspNetCore.Mvc.FromQuery(Name = "tipo_registro")] string? TipoRegistro)
{
    public FiltroPredios Filtro()
    {
        // #873: el error va en el campo que falló, no en «q».
        long? colonia = Colonia is null ? null
            : long.TryParse(Colonia, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var c) ? c
            : throw new Validacion("colonia", "Colonia desconocida");
        static uint Numero(string? v, uint omision, string campo, string mensaje) => v is null ? omision
            : uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : throw new Validacion(campo, mensaje);
        return FiltroPredios.Nuevo(Q, colonia,
            Numero(Pagina, 1, "pagina", "La página empieza en 1"),
            Numero(PorPagina, 20, "por_pagina", "Entre 1 y 100 resultados por página"),
            Leer<TipoZona>(Zona, "zona", "Zona desconocida"),
            Leer<UsoPredio>(Uso, "uso", "Uso desconocido"),
            Leer<TipoRegistro>(TipoRegistro, "tipo_registro", "Tipo de registro desconocido"));
    }

    private static T? Leer<T>(string? valor, string campo, string mensaje) where T : struct, Enum
    {
        var v = valor?.Trim();
        if (string.IsNullOrEmpty(v))
        {
            return null;
        }
        return EnumBd.TryParse<T>(v, out var r) ? r : throw new Validacion(campo, mensaje);
    }
}

/// <param name="Categoria">Vista 3D (RF-MAP-07): baldio, casa, edificio, comercio, industria, publico u obra.</param>
/// <param name="Niveles">Vista 3D: altura ilustrativa en niveles; 0 = plano. No es un dato catastral.</param>
/// <param name="Variante">Vista 3D: 0 a 3, color o textura dentro de su categoría.</param>
public sealed record PropiedadesPredio(string? Clave, string Uso, string Categoria, short Niveles, short Variante);

/// <summary>GeoJSON <c>Feature</c> de un predio (WGS84, EPSG:4326).</summary>
/// <param name="Geometry">Geometría GeoJSON (<c>MultiPolygon</c>), tal como la da PostGIS.</param>
/// <param name="Bbox"><c>[oeste, sur, este, norte]</c> para <c>fitBounds</c>.</param>
public sealed record GeoPredio(
    [property: JsonPropertyName("type")] string Tipo,
    Guid Id,
    JsonElement Geometry,
    PropiedadesPredio Properties,
    IReadOnlyList<double> Bbox)
{
    public static GeoPredio De(GeometriaPredio g)
    {
        ArgumentNullException.ThrowIfNull(g);
        return new("Feature", g.Uuid, JsonElement.Parse(g.GeoJson), new PropiedadesPredio(g.Clave?.Valor, EnumBd.Texto(g.Uso), g.Volumen.Categoria, g.Volumen.Niveles, g.Volumen.Variante), g.Bbox);
    }
}

/// <summary>GeoJSON <c>FeatureCollection</c> con la caja que envuelve a todos.</summary>
/// <param name="Bbox"><c>null</c> si no hay predios.</param>
public sealed record ColeccionPredios(
    [property: JsonPropertyName("type")] string Tipo,
    IReadOnlyList<GeoPredio> Features,
    IReadOnlyList<double>? Bbox)
{
    public static ColeccionPredios Nueva(IReadOnlyList<GeoPredio> features)
    {
        ArgumentNullException.ThrowIfNull(features);
        IReadOnlyList<double>? bbox = null;
        foreach (var b in features.Select(f => f.Bbox))
        {
            bbox = bbox is null ? b : [Math.Min(bbox[0], b[0]), Math.Min(bbox[1], b[1]), Math.Max(bbox[2], b[2]), Math.Max(bbox[3], b[3])];
        }
        return new("FeatureCollection", features, bbox);
    }
}

/// <summary>#506: una calle del catálogo del mapa cerca de un punto, para elegirla en la solicitud del alta.</summary>
/// <param name="DistanciaM">Metros del punto a su tramo más cercano.</param>
public sealed record CalleCercana(long Id, string Nombre, string TipoVialidad, int DistanciaM);

/// <summary>La manzana del catastro donde cae un punto, para llenarla sola en el alta.</summary>
/// <param name="Numero">Número de la manzana en su región, de tres dígitos (como lo muestra el mapa: «Mz 025»).</param>
public sealed record ManzanaEnPunto(string Numero);

/// <param name="Bbox"><c>[oeste, sur, este, norte]</c> (WGS84).</param>
public sealed record ColoniaMapa(long Id, string Nombre, string CodigoPostal, IReadOnlyList<double> Bbox)
{
    public static ColoniaMapa De(Colonia c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(c.Id, c.Nombre, c.CodigoPostal, c.Bbox);
    }
}

/// <summary>RF-VIN-05: predios que se sugieren para vincular. No dan acceso: se vinculan con el folio del último recibo.</summary>
/// <param name="Identificador">CURP o RFC de la cuenta con que coinciden; <c>null</c> si no hay sugerencias.</param>
public sealed record SugerenciasVinculacion(string? Identificador, PredioSugeridoDto[] Predios);

/// <param name="TerminaEn">Últimos 4 dígitos de la clave catastral.</param>
public sealed record PredioSugeridoDto(string? Colonia, string TipoPredio, string? TerminaEn)
{
    public static PredioSugeridoDto De(PredioSugerido p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Colonia, p.TipoPredio, p.TerminaEn);
    }
}

/// <summary>RF-VIN-01/02: CURP <b>o</b> RFC del propietario + folio del último recibo predial.</summary>
public sealed record SolicitudVinculacion(string? Curp, string? Rfc, string FolioRecibo)
{
    public (IdPropietario Propietario, string Folio) Validar()
    {
        static string? Limpio(string? s) => s?.Trim() is { Length: > 0 } t ? t : null;
        IdPropietario propietario = (Limpio(Curp), Limpio(Rfc)) switch
        {
            ({ } c, null) => new IdPropietario.PorCurp(Leer("curp", () => Core.Valores.Curp.Nueva(c))),
            (null, { } r) => new IdPropietario.PorRfc(Leer("rfc", () => Core.Valores.Rfc.Nuevo(r))),
            _ => throw new Validacion("curp", "Escribe la CURP o el RFC del propietario (solo uno)"),
        };
        // #641: los folios se imprimen en mayúsculas.
        var folio = (FolioRecibo ?? "").Trim().ToUpperInvariant();
        // Como `len()` de Rust: bytes UTF-8, no caracteres.
        if (folio.Length == 0 || Encoding.UTF8.GetByteCount(folio) > 40)
        {
            throw new Validacion("folio_recibo", "Escribe el folio de tu último recibo predial");
        }
        return (propietario, folio);
    }

    private static T Leer<T>(string campo, Func<T> crear)
    {
        try
        {
            return crear();
        }
        catch (ErrorValor e)
        {
            throw Validacion.En(campo, e);
        }
    }
}
