using Catastro.Core.Tramites;

namespace Catastro.Core.Catalogos;

// Catálogos que alimentan los trámites y que el administrador edita (RF-ADM-01): días inhábiles (plazos,
// RF-TRA-04), tipos de documento y requisitos (RF-DOC-01). Las tarifas viven en Administracion porque se
// versionan por vigencia. Portado de crates/core/src/catalogos.rs.

/// <summary><c>catalogo.aplica_a</c> (y <c>catalogo.tipo_persona</c> para requisitos, salvo <c>ambas</c>).</summary>
public enum AplicaA
{
    Ambas,
    Fisica,
    Moral,
}

/// <summary>Validadores automáticos que existen en el código (RF-DOC-03). Sin validador = revisión manual.</summary>
public enum Validador
{
    Ine,
    Predial,
}

/// <summary>Un día inhábil nuevo, a futuro y de lunes a viernes. Recorre el plazo de los trámites abiertos que lo incluyan (RF-TRA-04).</summary>
public sealed record DiaInhabil
{
    public DateOnly Fecha { get; }
    public string Motivo { get; }

    /// <summary>Hasta cuántos años adelante se agrega un día inhábil: más allá es un error de captura (9999-12-31).</summary>
    public const int AniosAdelante = 2;

    private DiaInhabil(DateOnly fecha, string motivo) => (Fecha, Motivo) = (fecha, motivo);

    public static DiaInhabil Nuevo(DateOnly fecha, string motivo, DateOnly hoy) =>
        fecha <= hoy
            ? throw new Validacion("fecha", "Solo se agregan días a partir de mañana")
            : fecha > hoy.AddYears(AniosAdelante)
            ? throw new Validacion("fecha", $"Solo se agregan días de los próximos {AniosAdelante} años")
            : fecha.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday
            ? throw new Validacion("fecha", "Los sábados y domingos ya son inhábiles")
            : new DiaInhabil(fecha, ReglasCatalogos.Texto("motivo", motivo, 120));
}

/// <summary>
/// Un periodo inhábil (vacaciones del personal, Semana Santa): de <c>desde</c> a <c>hasta</c>, a futuro y de hasta
/// <see cref="MaxDias"/> días. Cada día de lunes a viernes es un <see cref="DiaInhabil"/> con las mismas reglas que uno suelto (#929).
/// </summary>
public sealed record PeriodoInhabil
{
    public DateOnly Desde { get; }
    public DateOnly Hasta { get; }
    public string Motivo { get; }

    /// <summary>Los días de lunes a viernes del rango; los sábados y domingos ya son inhábiles.</summary>
    public IReadOnlyList<DiaInhabil> Dias { get; }

    /// <summary>Largo máximo del rango, contando ambos extremos.</summary>
    public const int MaxDias = 31;

    private PeriodoInhabil(DateOnly desde, DateOnly hasta, string motivo, IReadOnlyList<DiaInhabil> dias) =>
        (Desde, Hasta, Motivo, Dias) = (desde, hasta, motivo, dias);

    public static PeriodoInhabil Nuevo(DateOnly desde, DateOnly hasta, string motivo, DateOnly hoy)
    {
        if (hasta < desde)
        {
            throw new Validacion("hasta", "La fecha final no puede ser anterior a la inicial");
        }
        if (hasta.DayNumber - desde.DayNumber + 1 > MaxDias)
        {
            throw new Validacion("hasta", $"Un periodo dura como máximo {MaxDias} días");
        }
        var texto = ReglasCatalogos.Texto("motivo", motivo, 120);
        if (desde <= hoy)
        {
            throw new Validacion("desde", "Solo se agregan días a partir de mañana");
        }
        if (hasta > hoy.AddYears(DiaInhabil.AniosAdelante))
        {
            throw new Validacion("hasta", $"Solo se agregan días de los próximos {DiaInhabil.AniosAdelante} años");
        }
        var dias = new List<DiaInhabil>();
        for (var d = desde; d <= hasta; d = d.AddDays(1))
        {
            if (d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                dias.Add(DiaInhabil.Nuevo(d, texto, hoy));
            }
        }
        return dias.Count == 0
            ? throw new Validacion("desde", "El periodo solo tiene sábados y domingos, que ya son inhábiles")
            : new PeriodoInhabil(desde, hasta, texto, dias);
    }
}

/// <param name="Clave"><c>INE</c>, <c>ESCRITURA</c>… No cambia: los requisitos la usan.</param>
/// <param name="VigenciaDias">Antigüedad máxima aceptada, en días.</param>
public sealed record TipoDocumento(string Clave, string Nombre, AplicaA AplicaA, bool RequiereAmbosLados, Validador? Validador, int? VigenciaDias)
{
    public static TipoDocumento Nuevo(string clave, string nombre, AplicaA aplicaA, bool requiereAmbosLados, Validador? validador, int? vigenciaDias)
    {
        ArgumentNullException.ThrowIfNull(clave);
        clave = clave.Trim().ToUpperInvariant();
        var valida = clave.Length is >= 2 and <= 30
            && char.IsAsciiLetterUpper(clave[0])
            && clave.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_');
        if (!valida)
        {
            throw new Validacion("clave", "Mayúsculas, dígitos y _; empieza con letra (2 a 30)");
        }
        if (vigenciaDias is { } d && d is < 1 or > 3650)
        {
            throw new Validacion("vigencia_dias", "Entre 1 y 3650 días");
        }
        return new TipoDocumento(clave, ReglasCatalogos.Texto("nombre", nombre, 120), aplicaA, requiereAmbosLados, validador, vigenciaDias);
    }
}

/// <param name="Documento">Clave del tipo de documento.</param>
/// <param name="TipoPersona"><c>null</c> = persona física y moral.</param>
public sealed record Requisito(TipoTramite TipoTramite, string Documento, AplicaA? TipoPersona, bool Obligatorio, string? Condicion)
{
    public static Requisito Nuevo(TipoTramite tipoTramite, string documento, AplicaA? tipoPersona, bool obligatorio, string? condicion)
    {
        ArgumentNullException.ThrowIfNull(documento);
        var c = condicion?.Trim() is { Length: > 0 } t ? ReglasCatalogos.Texto("condicion", t, 200) : null;
        // «ambas» como persona es lo mismo que no decir.
        return new Requisito(tipoTramite, documento.Trim().ToUpperInvariant(), tipoPersona == AplicaA.Ambas ? null : tipoPersona, obligatorio, c);
    }
}

public static class ReglasCatalogos
{
    internal static string Texto(string campo, string? s, int max)
    {
        var t = string.Join(' ', (s ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var n = t.EnumerateRunes().Count();
        return n < 3 || n > max ? throw new Validacion(campo, $"Entre 3 y {max} caracteres") : t;
    }

    /// <summary>Quitar un día inhábil: igual que agregarlo, solo a futuro.</summary>
    public static void PuedeQuitarDia(DateOnly fecha, DateOnly hoy)
    {
        if (fecha <= hoy)
        {
            throw new Conflicto("Un día inhábil de hoy o del pasado ya contó en los plazos; no se quita");
        }
    }
}

/// <summary>Escritura de catálogos. Leerlos es <c>IRepoTarifas.FilasCatalogo</c>.</summary>
public interface IRepoCatalogos
{
    /// <summary><c>false</c> si la fecha ya estaba.</summary>
    Task<bool> AgregarDiaInhabil(DiaInhabil d, CancellationToken ct = default);

    /// <summary>Agrega los días que no estaban y devuelve solo esos, en orden.</summary>
    Task<IReadOnlyList<DateOnly>> AgregarDiasInhabiles(IReadOnlyList<DiaInhabil> dias, CancellationToken ct = default);

    /// <summary><c>false</c> si no existía.</summary>
    Task<bool> QuitarDiaInhabil(DateOnly fecha, CancellationToken ct = default);

    /// <summary>¿Otro tipo de documento ya se llama así? (sin distinguir mayúsculas)</summary>
    Task<bool> NombreDeDocumentoUsado(TipoDocumento t, CancellationToken ct = default);

    /// <summary><c>false</c> si la clave ya existe.</summary>
    Task<bool> CrearTipoDocumento(TipoDocumento t, CancellationToken ct = default);

    /// <summary><c>false</c> si la clave no existe.</summary>
    Task<bool> EditarTipoDocumento(TipoDocumento t, CancellationToken ct = default);

    /// <summary>Alta o cambio. <c>false</c> si el tipo de documento no existe o lo consulta el sistema (DIO-13).</summary>
    Task<bool> GuardarRequisitoTramite(Requisito r, CancellationToken ct = default);

    /// <summary><c>false</c> si no existía.</summary>
    Task<bool> QuitarRequisitoTramite(TipoTramite tipo, string documento, CancellationToken ct = default);
}
