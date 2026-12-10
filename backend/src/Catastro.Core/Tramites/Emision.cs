using Catastro.Core.Valores;

namespace Catastro.Core.Tramites;

// Emisión de la cédula catastral (DGCV-015) y de la constancia de no adeudo
// (RF-TRA-05..09, RF-43, RF-44): valuación pura y lo que el repositorio entrega.
// Portado de crates/core/src/emision.rs.

/// <summary>Una construcción del predio con el valor unitario vigente de su tipología.</summary>
/// <param name="Tipologia">Por ejemplo <c>Habitacional media (HMB)</c>.</param>
/// <param name="Estado">Estado de conservación.</param>
/// <param name="Terminacion">Terminación de obra.</param>
/// <param name="Anio">Año de construcción.</param>
/// <param name="AreaM2">Área construida.</param>
/// <param name="ValorM2"><c>null</c> = la tipología no tiene valor vigente.</param>
public sealed record Construccion(string Tipologia, string Estado, string Terminacion, short Anio, decimal AreaM2, Dinero? ValorM2);

/// <param name="Terreno">Valor del terreno.</param>
/// <param name="Construcciones">Suma de las construcciones.</param>
/// <param name="Total">Terreno + construcciones.</param>
/// <param name="Provisional">RF-TRA-06: sin valor autorizado (suelo o construcción) el valor es provisional.</param>
public sealed record Valuacion(Dinero Terreno, Dinero Construcciones, Dinero Total, bool Provisional);

/// <summary>
/// RF-TRA-06: demérito de una construcción por estado de conservación y por edad. Los factores son provisionales
/// hasta que el ingeniero confirme el catálogo de E (descripción del proyecto, «Pendientes por confirmar»).
/// </summary>
public static class DemeritoConstruccion
{
    /// <summary>Lo que pierde la construcción por cada año de edad.</summary>
    public const decimal PorAnio = 0.01m;

    /// <summary>Por vieja que sea, la construcción conserva al menos este factor por edad.</summary>
    public const decimal EdadMinimo = 0.60m;

    /// <summary>Bueno 1.00, regular 0.85, malo 0.70. Un código que no está en el catálogo no castiga.</summary>
    public static decimal Conservacion(string estado) => estado switch
    {
        "regular" => 0.85m,
        "malo" => 0.70m,
        _ => 1.00m,
    };

    /// <summary>1 − 1 % por año desde la construcción hasta el año del avalúo, sin bajar de <see cref="EdadMinimo"/>.</summary>
    public static decimal Edad(short anioConstruccion, int anioAvaluo) =>
        Math.Max(EdadMinimo, 1m - (PorAnio * Math.Max(0, anioAvaluo - anioConstruccion)));

    public static decimal Factor(Construccion c, int anioAvaluo)
    {
        ArgumentNullException.ThrowIfNull(c);
        return Conservacion(c.Estado) * Edad(c.Anio, anioAvaluo);
    }
}

public static class Valuar
{
    /// <summary>
    /// RF-TRA-06: terreno = superficie × valor unitario × Π coeficientes; construcción = Σ área × valor por
    /// tipología × demérito (<see cref="DemeritoConstruccion"/>). Un valor que falta cuenta 0 y vuelve provisional el avalúo.
    /// </summary>
    /// <param name="anioAvaluo">Año al que se valúa: la edad de cada construcción se cuenta hasta él.</param>
    public static Valuacion Calcular(
        decimal superficieM2,
        Dinero? valorSueloM2,
        bool valorAutorizado,
        IEnumerable<decimal> coeficientes,
        IReadOnlyList<Construccion> construcciones,
        int anioAvaluo)
    {
        ArgumentNullException.ThrowIfNull(construcciones);
        var factor = coeficientes.Aggregate(superficieM2, (f, c) => f * c);
        var terreno = valorSueloM2 is { } v ? v.Multiplicar(factor) : Dinero.Cero;
        var total = construcciones.Aggregate(Dinero.Cero, (s, c) =>
            s.Sumar(c.ValorM2 is { } m ? m.Multiplicar(c.AreaM2 * DemeritoConstruccion.Factor(c, anioAvaluo)) : Dinero.Cero));
        return new Valuacion(
            terreno,
            total,
            terreno.Sumar(total),
            valorSueloM2 is null || !valorAutorizado || construcciones.Any(c => c.ValorM2 is null));
    }
}

/// <summary>Un ejercicio del historial predial (RF-TRA-02).</summary>
public sealed record EjercicioPredial(short Ejercicio, string Bimestres, decimal Importe, decimal Pagado, decimal Saldo);

/// <summary>Todo lo que imprime la cédula o la constancia, leído en una transacción.</summary>
public sealed record DatosEmision
{
    public required TramiteId TramiteId { get; init; }
    public required string TramiteFolio { get; init; }
    public required TipoTramite Tipo { get; init; }

    /// <summary>Quien firmó el trámite (Director); firma el documento con su llave.</summary>
    public UsuarioId? AutorizadoPor { get; init; }

    public required PredioId PredioId { get; init; }

    /// <summary><c>null</c> = predio en trámite de alta, sin clave: no se emite nada.</summary>
    public string? Clave { get; init; }

    public required string Nombres { get; init; }
    public string? ApellidoPaterno { get; init; }
    public string? ApellidoMaterno { get; init; }
    public string? Curp { get; init; }
    public string? Calle { get; init; }
    public string? Numero { get; init; }
    public string? Colonia { get; init; }
    public string? CodigoPostal { get; init; }
    public required string TipoPredio { get; init; }
    public required string Uso { get; init; }
    public string? TipoSuelo { get; init; }
    public required string TipoRegistro { get; init; }

    /// <summary>La del plano autorizado; la de la escritura si no hay plano o es un departamento (RF-TRA-06).</summary>
    public required decimal SuperficieM2 { get; init; }
    public Dinero? ValorSueloM2 { get; init; }
    public required bool ValorAutorizado { get; init; }

    /// <summary>(causa, factor) de mérito o demérito del terreno.</summary>
    public required IReadOnlyList<(string Causa, decimal Factor)> Coeficientes { get; init; }

    public required IReadOnlyList<Construccion> Construcciones { get; init; }

    /// <summary>Ejercicios no prescritos (últimos 30 bimestres), del más viejo al más nuevo.</summary>
    public required IReadOnlyList<EjercicioPredial> Ejercicios { get; init; }

    /// <summary>Folio del recibo oficial que ampara el trámite.</summary>
    public string? Recibo { get; init; }

    /// <param name="anioAvaluo">Año de la emisión; la captura usa el año en curso.</param>
    public Valuacion Valuar(int anioAvaluo) =>
        Tramites.Valuar.Calcular(SuperficieM2, ValorSueloM2, ValorAutorizado, Coeficientes.Select(c => c.Factor), Construcciones, anioAvaluo);

    /// <summary>RF-TRA-02: solo hay constancia si ningún ejercicio debe nada.</summary>
    public bool SinAdeudo => Ejercicios.All(e => e.Saldo <= 0m);
}

/// <summary>Documento emitido de un trámite, para mostrarlo y descargarlo.</summary>
/// <param name="Folio">CED-AAAA-nnnnnn o NAD-AAAA-nnnnnn.</param>
/// <param name="Uuid">UUID público del QR.</param>
/// <param name="PdfLlave">Llave del PDF en el almacenamiento.</param>
/// <param name="VigenteHasta">Fecha de vencimiento.</param>
/// <param name="Estado">Estado efectivo: vigente, vencido, sustituido o cancelado.</param>
public sealed record DocumentoTramite(string Folio, Guid Uuid, string PdfLlave, DateOnly? VigenteHasta, string Estado);

public interface IRepoEmision
{
    /// <summary>La cédula o constancia del trámite, si ya se emitió.</summary>
    Task<DocumentoTramite?> DocumentoDelTramite(TramiteId tramite, CancellationToken ct = default);

    Task<DatosEmision?> DatosEmision(TramiteId tramite, CancellationToken ct = default);

    /// <summary>RF-TRA-11: lo que capturó el Gestor pasa al predio.</summary>
    Task AplicarCaptura(TramiteId tramite, CancellationToken ct = default);

    /// <summary>BPMN G7: el Gestor ya guardó la captura de la cédula.</summary>
    Task<bool> TieneCaptura(TramiteId tramite, CancellationToken ct = default);

    /// <summary>Llaves de firma vigentes del usuario (id y kid), de la más reciente a la más vieja.</summary>
    Task<IReadOnlyList<(short Id, string Kid)>> LlavesVigentes(UsuarioId usuario, CancellationToken ct = default);
}
