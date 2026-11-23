using System.Globalization;
using Catastro.Core;
using Catastro.Core.Recibos;
using Catastro.Core.Valores;
using Microsoft.AspNetCore.Mvc;

namespace Catastro.Api.Dominio.Recibos;

// DTOs de recibos por vivienda (portado de dominio/recibos/mod.rs).

/// <param name="Servicio"><c>luz</c>, <c>agua</c> o <c>predial</c> (por omisión <c>luz</c>).</param>
public sealed record ConsultaRecibos(
    [property: FromQuery(Name = "servicio")] string? Servicio,
    [property: FromQuery(Name = "pagina")] string? Pagina,
    [property: FromQuery(Name = "por_pagina")] string? PorPagina)
{
    public TipoServicio TipoServicio() =>
        EnumBd.TryParse<TipoServicio>(Servicio ?? "luz", out var s) ? s : throw new Validacion("servicio", "Usa luz, agua o predial");

    /// <summary>Acotada como <c>Pagina::nueva</c>; un número mal formado es 422 en <c>consulta</c> (como el extractor <c>Consulta</c>).</summary>
    public Core.Pagina Paginado()
    {
        static int? Numero(string? v, string campo) => v is null ? null
            : uint.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? (int)Math.Min(n, int.MaxValue)
            : throw new Validacion("consulta", $"{campo}: número inválido");
        return Core.Pagina.Nueva(Numero(Pagina, "pagina"), Numero(PorPagina, "por_pagina"));
    }
}

/// <summary>Un recibo. <c>periodo_fin</c> es el último día facturado.</summary>
/// <param name="Id"><c>null</c> en el predial (sale del historial de Tesorería).</param>
/// <param name="NumeroCuenta">RPU, cuenta de CMAS o clave catastral.</param>
/// <param name="Estado">Un pendiente con la fecha límite pasada llega como <c>vencido</c>.</param>
/// <param name="ConArchivo">Hay PDF o foto en <c>GET /predios/{uuid}/recibos/{id}/archivo</c>.</param>
public sealed record ReciboVivienda(
    long? Id,
    string Servicio,
    string Proveedor,
    string NumeroCuenta,
    DateOnly PeriodoInicio,
    DateOnly PeriodoFin,
    DateOnly FechaEmision,
    DateOnly FechaLimite,
    string? Consumo,
    string? Unidad,
    Dinero Importe,
    string Estado,
    DateOnly? PagadoEn,
    string Origen,
    bool ConArchivo)
{
    /// <param name="hoy">Fecha con la que un pendiente se ve vencido. Rust usa la fecha UTC (<c>Utc::now().date_naive()</c>).</param>
    public static ReciboVivienda De(Recibo r, DateOnly hoy)
    {
        ArgumentNullException.ThrowIfNull(r);
        var d = r.Datos;
        return new(r.Id?.Valor, EnumBd.Texto(r.Servicio), r.Proveedor, r.NumeroCuenta, d.PeriodoInicio, d.PeriodoFin.AddDays(-1),
            d.FechaEmision, d.FechaLimite, d.Consumo?.ToString(CultureInfo.InvariantCulture), r.Unidad, d.Importe,
            EnumBd.Texto(d.Estado.Efectivo(d.FechaLimite, hoy)), d.PagadoEn, EnumBd.Texto(r.Origen), r.ConArchivo);
    }
}

/// <summary>Contrato de luz o agua vinculado al predio.</summary>
/// <param name="Proveedor"><c>CFE</c> o <c>CMAS</c>.</param>
public sealed record ContratoServicio(long Id, string Servicio, string Proveedor, string NumeroCuenta)
{
    public static ContratoServicio De(Contrato c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(c.Id.Valor, EnumBd.Texto(c.Servicio), c.Proveedor, c.NumeroCuenta);
    }
}

/// <summary>Tarjeta de un servicio: sus cuentas y el recibo más reciente.</summary>
public sealed record ResumenServicio(string Servicio, IReadOnlyList<ContratoServicio> Cuentas, ReciboVivienda? Ultimo);

/// <param name="Servicios">Siempre <c>luz</c>, <c>agua</c> y <c>predial</c>, en ese orden.</param>
/// <param name="Elementos">Historial del servicio pedido, del más reciente al más viejo.</param>
public sealed record RecibosPredio(IReadOnlyList<ResumenServicio> Servicios, IReadOnlyList<ReciboVivienda> Elementos, long Total);

/// <param name="Proveedor"><c>CFE</c> o <c>CMAS</c>.</param>
/// <param name="NumeroCuenta">RPU de CFE (12 dígitos) o cuenta de CMAS (<c>00-118-4402</c>). Los espacios se ignoran.</param>
/// <param name="TitularNombre">Como aparece en el recibo.</param>
public sealed record VincularServicioBody(string Proveedor, string NumeroCuenta, string? TitularNombre);

public sealed record ReciboCreado(long Id);

/// <param name="Linea">Línea del archivo (1 = encabezado).</param>
public sealed record FilaRechazada(int Linea, string Motivo);

public sealed record ResultadoConvenio(long Lote, int Aceptados, IReadOnlyList<FilaRechazada> Rechazados);
