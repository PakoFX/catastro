using Catastro.Core;
using Catastro.Core.Estadisticas;
using Catastro.Core.Predios;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Estadisticas;

/// <param name="Zona"><c>urbana</c>, <c>suburbana</c> o <c>rural</c>; sin valor, todas.</param>
/// <param name="Uso"><c>habitacional</c>, <c>comercial</c>, <c>industrial</c> o <c>indefinido</c>; sin valor, todos.</param>
public sealed record ConsultaServicios(
    [property: FromQuery(Name = "zona")] string? Zona,
    [property: FromQuery(Name = "uso")] string? Uso)
{
    /// <summary>Vacío o en blanco = sin filtro; un valor desconocido es 422 en su campo.</summary>
    public FiltroServicios Filtro() => new(
        Leer<TipoZona>(Zona, "zona", "Zona desconocida"),
        Leer<UsoPredio>(Uso, "uso", "Uso desconocido"));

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

/// <summary>Porcentaje de predios con un servicio.</summary>
/// <param name="Servicio">Clave del catálogo (<c>agua_potable</c>…).</param>
public sealed record CoberturaServicio(string Servicio, string Nombre, double Porcentaje);

/// <param name="ColoniaId"><c>colonia_id</c> de la capa <c>colonias</c> de Martin; <c>null</c> = predios sin colonia.</param>
/// <param name="Porcentajes">Porcentajes en el mismo orden que <c>cobertura</c>.</param>
public sealed record ColoniaServicios(long? ColoniaId, string Colonia, long Predios, IReadOnlyList<double> Porcentajes);

/// <param name="Servicios">Servicios que tiene la mayoría de sus predios, de <c>total_servicios</c>.</param>
public sealed record CalleServiciosDto(string Calle, string Colonia, long Predios, long Servicios);

/// <summary>RF-EST-01/02: tablero de servicios con el filtro aplicado.</summary>
/// <param name="Cobertura">Los nueve servicios del catálogo, en orden fijo.</param>
/// <param name="CallesBajoUmbral">Calles con menos de <c>umbral</c> servicios.</param>
/// <param name="Colonias">De mejor a peor cobertura promedio.</param>
/// <param name="Calles">Las 10 calles con menos servicios.</param>
public sealed record EstadisticasServicios(
    long Predios,
    IReadOnlyList<CoberturaServicio> Cobertura,
    int TotalServicios,
    int CallesBajoUmbral,
    long Umbral,
    IReadOnlyList<ColoniaServicios> Colonias,
    IReadOnlyList<CalleServiciosDto> Calles)
{
    /// <summary>Calles en el ranking.</summary>
    public const int Ranking = 10;

    public static EstadisticasServicios De(ReporteServicios r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(
            r.Total.Predios,
            [.. Servicios.Todos.Select(s => new CoberturaServicio(EnumBd.Texto(s), s.Nombre(), r.Total.Porcentaje(s)))],
            Servicios.Todos.Count,
            r.CallesBajoUmbral(),
            Servicios.UmbralCalle,
            [.. r.Colonias.Select(c => new ColoniaServicios(
                c.ColoniaId, c.Colonia, c.Cobertura.Predios, [.. Servicios.Todos.Select(c.Cobertura.Porcentaje)]))],
            [.. r.Calles.Take(Ranking).Select(c => new CalleServiciosDto(c.Calle, c.Colonia, c.Predios, c.Servicios))]);
    }
}
