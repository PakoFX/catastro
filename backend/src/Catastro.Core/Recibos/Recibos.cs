using System.Globalization;
using System.Text.Json.Serialization;
using Catastro.Core.Valores;

namespace Catastro.Core.Recibos;

// Recibos por vivienda (RF-40..42, ERS §13): luz (CFE), agua (CMAS) y predial juntos. CFE y CMAS no tienen API:
// los recibos llegan por archivo de convenio, carga del ciudadano, captura en ventanilla o el proveedor simulado;
// cada uno guarda su `origen`. Aquí van los tipos, las reglas y el lector del convenio.
// Portado de crates/core/src/recibos.rs.

[JsonConverter(typeof(ConvertidorId<ContratoId>))]
public readonly record struct ContratoId(long Valor) : IIdentificador<ContratoId>
{
    public static ContratoId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<ReciboServicioId>))]
public readonly record struct ReciboServicioId(long Valor) : IIdentificador<ReciboServicioId>
{
    public static ReciboServicioId Crear(long valor) => new(valor);
}

[JsonConverter(typeof(ConvertidorId<LoteId>))]
public readonly record struct LoteId(long Valor) : IIdentificador<LoteId>
{
    public static LoteId Crear(long valor) => new(valor);
}

/// <summary><c>catalogo.tipo_servicio</c>, en el orden de las tarjetas.</summary>
public enum TipoServicio
{
    Luz,
    Agua,
    Predial,
}

/// <summary><c>catalogo.origen_recibo</c>.</summary>
public enum OrigenRecibo
{
    ConvenioArchivo,
    CargaCiudadano,
    CapturaVentanilla,
    ProveedorSimulado,
    PadronPredial,
}

/// <summary><c>catalogo.estado_recibo</c>.</summary>
public enum EstadoRecibo
{
    Pendiente,
    Pagado,
    Vencido,
    EnAclaracion,
}

/// <summary>Proveedor de luz o agua (<c>catalogo.proveedor_servicio</c>).</summary>
public sealed record Proveedor(short Id, string Clave, TipoServicio Servicio);

/// <summary>Cuenta de servicio ligada a un predio (RPU de CFE, cuenta de CMAS).</summary>
public sealed record Contrato(ContratoId Id, TipoServicio Servicio, string Proveedor, string NumeroCuenta);

/// <summary>Lo que trae un recibo, venga de donde venga. <see cref="PeriodoFin"/> es exclusivo.</summary>
public sealed record DatosRecibo(
    DateOnly PeriodoInicio,
    DateOnly PeriodoFin,
    DateOnly FechaEmision,
    DateOnly FechaLimite,
    decimal? Consumo,
    Dinero Importe,
    EstadoRecibo Estado,
    DateOnly? PagadoEn)
{
    /// <summary>Las mismas reglas que los CHECK de <c>padron.recibo_servicio</c>, con mensaje por campo.</summary>
    public void Validar()
    {
        if (PeriodoFin <= PeriodoInicio)
        {
            throw new Validacion("periodo_fin", "No puede ser anterior al inicio del periodo");
        }
        if (FechaLimite < FechaEmision)
        {
            throw new Validacion("fecha_limite", "No puede ser anterior a la emisión");
        }
        if (Consumo < 0m)
        {
            throw new Validacion("consumo", "No puede ser negativo");
        }
        switch (Estado, PagadoEn)
        {
            case (EstadoRecibo.Pagado, null):
                throw new Validacion("pagado_en", "Indica cuándo se pagó");
            case (not EstadoRecibo.Pagado, not null):
                throw new Validacion("pagado_en", "Solo un recibo pagado lleva fecha de pago");
        }
    }
}

/// <summary>Una fila de <c>padron.v_recibos_predio</c>.</summary>
/// <param name="Id"><c>null</c> en el predial (viene del historial de Tesorería).</param>
public sealed record Recibo(
    ReciboServicioId? Id,
    TipoServicio Servicio,
    string Proveedor,
    string NumeroCuenta,
    DatosRecibo Datos,
    string? Unidad,
    OrigenRecibo Origen,
    bool ConArchivo);

/// <summary>Recibo nuevo para <c>padron.recibo_servicio</c>.</summary>
/// <param name="Archivo">Llave en el almacenamiento y SHA-256 del PDF, si se subió.</param>
public sealed record NuevoRecibo(ContratoId Contrato, DatosRecibo Datos, OrigenRecibo Origen, LoteId? Lote, (string Llave, byte[] Sha256)? Archivo);

/// <summary>Una fila válida del convenio.</summary>
public sealed record FilaConvenio(int Linea, string Cuenta, DatosRecibo Datos);

/// <summary>Una fila rechazada, con su línea (1 = encabezado) y el motivo.</summary>
public sealed record Rechazo(int Linea, string Motivo);

public static class ReglasRecibos
{
    /// <summary>
    /// Columnas del archivo de convenio, en este orden. Fechas <c>AAAA-MM-DD</c> (<c>periodo_fin</c> es el último
    /// día facturado), importe con punto.
    /// </summary>
    public const string ColumnasConvenio =
        "cuenta,periodo_inicio,periodo_fin,fecha_emision,fecha_limite,consumo,importe,estado,pagado_en";

    /// <summary>Un pendiente con la fecha límite pasada se muestra vencido aunque nadie lo haya marcado.</summary>
    public static EstadoRecibo Efectivo(this EstadoRecibo estado, DateOnly fechaLimite, DateOnly hoy) =>
        estado == EstadoRecibo.Pendiente && fechaLimite < hoy ? EstadoRecibo.Vencido : estado;

    /// <summary>Fecha <c>AAAA-MM-DD</c> (como <c>%Y-%m-%d</c> de chrono, que acepta mes y día sin cero).</summary>
    public static bool Fecha(string texto, out DateOnly fecha) =>
        DateOnly.TryParseExact(texto, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out fecha);

    /// <summary>Número decimal con punto (consumo).</summary>
    public static bool Numero(string texto, out decimal valor) =>
        decimal.TryParse(texto, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out valor);

    /// <summary>
    /// Lee el archivo de convenio (CSV sin comillas: ningún campo lleva comas). Una fila mala no tumba el archivo:
    /// se rechaza con su motivo y sigue.
    /// </summary>
    public static (IReadOnlyList<FilaConvenio> Filas, IReadOnlyList<Rechazo> Rechazos) LeerConvenio(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        // Como `str::lines` de Rust: corta en \n, quita el \r final y no da una línea vacía después del último \n.
        var lineas = texto.TrimStart('﻿').Split('\n').Select(l => l.EndsWith('\r') ? l[..^1] : l).ToList();
        if (lineas.Count > 0 && lineas[^1].Length == 0)
        {
            lineas.RemoveAt(lineas.Count - 1);
        }
        var encabezado = lineas.Count > 0 ? lineas[0].Trim().ToLowerInvariant() : "";
        if (encabezado != ColumnasConvenio)
        {
            throw new Validacion("archivo", $"El encabezado debe ser exactamente: {ColumnasConvenio}");
        }
        var (filas, rechazos) = (new List<FilaConvenio>(), new List<Rechazo>());
        for (var i = 1; i < lineas.Count; i++)
        {
            if (lineas[i].Trim().Length == 0)
            {
                continue;
            }
            try
            {
                var (cuenta, datos) = Fila(lineas[i]);
                filas.Add(new FilaConvenio(i + 1, cuenta, datos));
            }
            catch (FormatException e)
            {
                rechazos.Add(new Rechazo(i + 1, e.Message));
            }
        }
        return (filas, rechazos);
    }

    private static (string Cuenta, DatosRecibo Datos) Fila(string linea)
    {
        var c = linea.Split(',').Select(x => x.Trim()).ToArray();
        if (c.Length != 9)
        {
            throw new FormatException($"Se esperaban 9 columnas y hay {c.Length}");
        }
        var (cuenta, inicio, fin, emision, limite, consumo, importe, estado, pagado) = (c[0], c[1], c[2], c[3], c[4], c[5], c[6], c[7], c[8]);
        static DateOnly Fecha(string campo, string v) =>
            ReglasRecibos.Fecha(v, out var f) ? f : throw new FormatException($"{campo}: fecha inválida «{v}»");
        var periodoInicio = Fecha("periodo_inicio", inicio);
        // El archivo trae el último día del periodo; dentro es exclusivo.
        var periodoFin = Fecha("periodo_fin", fin).AddDays(1);
        var fechaEmision = Fecha("fecha_emision", emision);
        var fechaLimite = Fecha("fecha_limite", limite);
        decimal? consumoValor = consumo.Length == 0 ? null
            : Numero(consumo, out var n) ? n : throw new FormatException($"consumo: número inválido «{consumo}»");
        Dinero importeValor;
        try
        {
            importeValor = Dinero.Parse(importe);
        }
        catch (ErrorValor)
        {
            throw new FormatException($"importe: monto inválido «{importe}»");
        }
        var estadoValor = EnumBd.TryParse<EstadoRecibo>(estado, out var e) ? e : throw new FormatException($"estado: desconocido «{estado}»");
        DateOnly? pagadoEn = pagado.Length == 0 ? null : Fecha("pagado_en", pagado);
        var datos = new DatosRecibo(periodoInicio, periodoFin, fechaEmision, fechaLimite, consumoValor, importeValor, estadoValor, pagadoEn);
        try
        {
            datos.Validar();
        }
        catch (Validacion v)
        {
            throw new FormatException(v.Message);
        }
        return cuenta.Length == 0 ? throw new FormatException("cuenta: vacía") : (cuenta, datos);
    }
}

/// <summary>
/// Acceso a datos de recibos. Todo lo que recibe un predio asume que ya pasó por <see cref="PredioDeRecibos"/>,
/// que respeta el RLS de <c>cartografia.predio</c>.
/// </summary>
public interface IRepoRecibosServicio
{
    /// <summary>El predio, si quien está en sesión lo ve.</summary>
    Task<PredioId?> PredioDeRecibos(Guid uuid, CancellationToken ct = default);

    Task<IReadOnlyList<Contrato>> ContratosServicio(PredioId predio, CancellationToken ct = default);

    /// <summary>El recibo más reciente de cada servicio.</summary>
    Task<IReadOnlyList<Recibo>> UltimosRecibos(PredioId predio, CancellationToken ct = default);

    /// <summary>Historial de un servicio, del más reciente al más viejo, y el total.</summary>
    Task<(IReadOnlyList<Recibo> Recibos, long Total)> RecibosServicio(PredioId predio, TipoServicio servicio, Pagina pagina, CancellationToken ct = default);

    Task<Proveedor?> ProveedorServicio(string clave, CancellationToken ct = default);

    /// <summary>¿La cuenta cumple el formato del proveedor?</summary>
    Task<bool> CuentaServicioValida(short proveedor, string cuenta, CancellationToken ct = default);

    /// <summary>Contrato vigente con esa cuenta (en cualquier predio).</summary>
    Task<(ContratoId Contrato, PredioId Predio)?> ContratoPorCuenta(short proveedor, string cuenta, CancellationToken ct = default);

    Task<ContratoId> VincularContrato(PredioId predio, short proveedor, string cuenta, string? titular, UsuarioId usuario, CancellationToken ct = default);

    /// <summary>¿Ya hay un recibo de ese contrato que se traslape con el periodo?</summary>
    Task<bool> PeriodoOcupado(ContratoId contrato, DateOnly inicio, DateOnly fin, CancellationToken ct = default);

    Task<ReciboServicioId> RegistrarReciboServicio(NuevoRecibo recibo, CancellationToken ct = default);

    Task<bool> LoteCargado(byte[] sha256, CancellationToken ct = default);

    Task<LoteId> CrearLote(short proveedor, byte[] sha256, int registros, int rechazados, UsuarioId usuario, CancellationToken ct = default);

    /// <summary>Llave del PDF de un recibo del predio.</summary>
    Task<string?> ArchivoRecibo(PredioId predio, ReciboServicioId recibo, CancellationToken ct = default);
}
