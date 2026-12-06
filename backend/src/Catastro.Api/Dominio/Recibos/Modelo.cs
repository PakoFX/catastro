using System.Globalization;
using Catastro.Core;
using Catastro.Core.Recibos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Recibos;

// DTOs de los recibos del predial.

public sealed record ConsultaRecibos(
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    /// <summary>Acotada como <c>Pagina.Nueva</c>; un número mal formado es 422 en <c>consulta</c>.</summary>
    public Core.Pagina Paginado()
    {
        static int? Numero(string? v, string campo) => v is null ? null
            : uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (int)Math.Min(n, int.MaxValue)
            : throw new Validacion("consulta", $"{campo}: número inválido");
        return Core.Pagina.Nueva(Numero(Pagina, "pagina"), Numero(PorPagina, "por_pagina"));
    }
}

/// <summary>Un recibo del predial. <c>periodo_fin</c> es el último día del periodo.</summary>
/// <param name="Estado">Un pendiente con la fecha límite pasada llega como <c>vencido</c>; uno fuera de los últimos 30 bimestres, como <c>prescrito</c> (ya no se cobra).</param>
public sealed record ReciboPredial(
    string Clave,
    DateOnly PeriodoInicio,
    DateOnly PeriodoFin,
    DateOnly FechaEmision,
    DateOnly FechaLimite,
    Dinero Importe,
    string Estado,
    DateOnly? PagadoEn)
{
    /// <param name="hoy">Fecha con la que un pendiente se ve vencido o prescrito.</param>
    public static ReciboPredial De(Recibo r, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Clave, r.PeriodoInicio, r.PeriodoFin.AddDays(-1), r.FechaEmision, r.FechaLimite, r.Importe,
            EnumBd.Texto(r.Estado.Efectivo(r.PeriodoInicio, r.FechaLimite, hoy)), r.PagadoEn);
    }
}

/// <param name="Elementos">Historial del predial, del más reciente al más viejo.</param>
public sealed record RecibosPredio(IReadOnlyList<ReciboPredial> Elementos, long Total);
