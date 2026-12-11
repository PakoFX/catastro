using Catastro.Core.Pagos;
using Catastro.Core.Predios;
using Catastro.Core.Tramites;
using Catastro.Core.Valores;

namespace Catastro.Core.Estadisticas;

// Estadísticas de servicios para el Director y ANA (RF-EST-01..03). Portado de crates/core/src/estadisticas.rs.
// La API agrega `cartografia.mv_servicios_predio` (una fila por predio activo) con el filtro.

/// <summary>Zona del predio (<c>catalogo.tipo_zona</c>).</summary>
public enum TipoZona
{
    Urbana,
    Suburbana,
    Rural,
}

/// <summary>Los nueve servicios del catálogo (<c>catalogo.servicio</c>), en el orden en que se muestran y exportan.</summary>
public enum Servicio
{
    AguaPotable,
    DrenajeSanitario,
    AlumbradoPublico,
    Pavimento,
    EnergiaElectrica,
    BanquetasGuarniciones,
    RecoleccionResiduos,
    TransportePublico,
    InternetTelefonia,
}

public static class Servicios
{
    /// <summary>Los nueve, en orden fijo (como <c>Servicio::TODOS</c>).</summary>
    public static IReadOnlyList<Servicio> Todos { get; } = Enum.GetValues<Servicio>();

    /// <summary>Calles con menos de este número de servicios cuentan en el mosaico del tablero.</summary>
    public const long UmbralCalle = 5;

    public static string Nombre(this Servicio s) => s switch
    {
        Servicio.AguaPotable => "Agua potable",
        Servicio.DrenajeSanitario => "Drenaje",
        Servicio.AlumbradoPublico => "Alumbrado",
        Servicio.Pavimento => "Pavimento",
        Servicio.EnergiaElectrica => "Energía eléctrica",
        Servicio.BanquetasGuarniciones => "Banquetas",
        Servicio.RecoleccionResiduos => "Recolección de basura",
        Servicio.TransportePublico => "Transporte público",
        _ => "Internet y telefonía",
    };
}

/// <summary>Filtro del tablero; <c>null</c> = todas las zonas o todos los usos.</summary>
public sealed record FiltroServicios(TipoZona? Zona = null, UsoPredio? Uso = null);

/// <summary>Cuántos predios hay y cuántos tienen cada servicio (en el orden de <see cref="Servicios.Todos"/>).</summary>
public sealed class Cobertura
{
    public long Predios { get; private set; }

    public IReadOnlyList<long> Con => _con;

    private readonly List<long> _con;

    public Cobertura() : this(0, []) { }

    public Cobertura(long predios, IEnumerable<long> con)
    {
        Predios = predios;
        _con = [.. con];
    }

    /// <summary>Porcentaje con un decimal; 0 sin predios. Mismo redondeo que <c>f64::round</c> (mitades hacia afuera).</summary>
    public double Porcentaje(Servicio s)
    {
        var i = (int)s; // el enum va en el orden de Servicios.Todos
        return Predios == 0 || i >= _con.Count
            ? 0.0
            : Math.Round(1000.0 * _con[i] / Predios, MidpointRounding.AwayFromZero) / 10.0;
    }

    /// <summary>Suma de coberturas (el total sale de las colonias).</summary>
    public void Sumar(Cobertura otra)
    {
        ArgumentNullException.ThrowIfNull(otra);
        Predios += otra.Predios;
        while (_con.Count < Servicios.Todos.Count)
        {
            _con.Add(0);
        }
        if (_con.Count > Servicios.Todos.Count)
        {
            _con.RemoveRange(Servicios.Todos.Count, _con.Count - Servicios.Todos.Count);
        }
        for (var i = 0; i < _con.Count && i < otra._con.Count; i++)
        {
            _con[i] += otra._con[i];
        }
    }

    internal double Promedio() => Servicios.Todos.Sum(Porcentaje) / Servicios.Todos.Count;
}

/// <param name="ColoniaId">Para pintar la colonia en el mapa temático (capa pública de Martin); <c>null</c> = sin colonia.</param>
public sealed record CoberturaColonia(long? ColoniaId, string Colonia, Cobertura Cobertura);

/// <summary>Una calle dentro de una colonia: <see cref="Servicios"/> = los que tiene la mayoría de sus predios.</summary>
public sealed record CalleServicios(string Calle, string Colonia, long Predios, long Servicios);

public sealed class ReporteServicios
{
    public Cobertura Total { get; }

    /// <summary>De mejor a peor cobertura promedio.</summary>
    public IReadOnlyList<CoberturaColonia> Colonias { get; }

    /// <summary>De menos a más servicios.</summary>
    public IReadOnlyList<CalleServicios> Calles { get; }

    private ReporteServicios(Cobertura total, IReadOnlyList<CoberturaColonia> colonias, IReadOnlyList<CalleServicios> calles) =>
        (Total, Colonias, Calles) = (total, colonias, calles);

    /// <summary>Arma el reporte: total sumado, colonias por cobertura promedio y calles con menos servicios primero.</summary>
    public static ReporteServicios Nuevo(IEnumerable<CoberturaColonia> colonias, IEnumerable<CalleServicios> calles)
    {
        var lista = colonias.ToList();
        var total = new Cobertura();
        foreach (var c in lista)
        {
            total.Sumar(c.Cobertura);
        }
        // OrderBy es estable, como sort_by de Rust; los textos se comparan por bytes (Ordinal), como String::cmp.
        return new ReporteServicios(
            total,
            [.. lista.OrderByDescending(c => c.Cobertura.Promedio()).ThenBy(c => c.Colonia, StringComparer.Ordinal)],
            [.. calles.OrderBy(c => c.Servicios).ThenByDescending(c => c.Predios).ThenBy(c => c.Calle, StringComparer.Ordinal)]);
    }

    public int CallesBajoUmbral() => Calles.Count(c => c.Servicios < Servicios.UmbralCalle);
}

public sealed record AdeudoColonia(long? ColoniaId, string Colonia, long PrediosConAdeudo, long PrediosTotales, Dinero MontoAdeudado);

/// <summary>
/// Grupo de cumplimiento predial del contribuyente según la antigüedad del bimestre más viejo no prescrito
/// (RF-EST-04, RF-PAG-09: solo cuentan los últimos 30 bimestres).
/// </summary>
public enum GrupoAdeudoPredial
{
    AlCorriente,
    Vencidos,
    UnAnio,
    DosAnios,
    CincoAnios,
}

public static class GruposAdeudoPredial
{
    /// <summary>Los cinco grupos en el orden fijo del tablero.</summary>
    public static IReadOnlyList<GrupoAdeudoPredial> Todos { get; } = Enum.GetValues<GrupoAdeudoPredial>();

    /// <summary>
    /// Clasifica según la antigüedad en bimestres del adeudo más viejo no prescrito (contando el bimestre actual):
    /// 0 = al corriente, 1..5 = vencidos (&lt; 1 año), 6..11 = 1 año, 12..29 = 2 a 4 años, 30+ = 5 años (tope de prescripción).
    /// </summary>
    public static GrupoAdeudoPredial Clasificar(int antiguedadBimestres) => antiguedadBimestres switch
    {
        <= 0 => GrupoAdeudoPredial.AlCorriente,
        < 6 => GrupoAdeudoPredial.Vencidos,
        < 12 => GrupoAdeudoPredial.UnAnio,
        < 30 => GrupoAdeudoPredial.DosAnios,
        _ => GrupoAdeudoPredial.CincoAnios,
    };

    public static string Etiqueta(this GrupoAdeudoPredial grupo) => grupo switch
    {
        GrupoAdeudoPredial.AlCorriente => "Al corriente",
        GrupoAdeudoPredial.Vencidos => "Vencidos (< 1 año)",
        GrupoAdeudoPredial.UnAnio => "1 año",
        GrupoAdeudoPredial.DosAnios => "2 a 4 años",
        _ => "5 años",
    };
}

public sealed record ResumenGrupoPredial(GrupoAdeudoPredial Grupo, long Contribuyentes, long Predios, Dinero MontoAdeudado);

public sealed record ColoniaGrupoPredial(long? ColoniaId, string Colonia, long Contribuyentes, long Predios, Dinero MontoAdeudado);

public sealed record ContribuyenteAdeudoPredial(
    string Nombre, string Colonia, long Predios, int BimestresAdeudo, int AntiguedadBimestres, GrupoAdeudoPredial Grupo, Dinero MontoAdeudado);

public sealed record ReporteContribuyentesPredial(
    GrupoAdeudoPredial? Grupo,
    IReadOnlyList<ResumenGrupoPredial> Grupos,
    IReadOnlyList<ColoniaGrupoPredial> Colonias,
    IReadOnlyList<ContribuyenteAdeudoPredial> Elementos,
    long Total);

/// <summary>Meses locales inclusivos, representados por su primer día.</summary>
public sealed record PeriodoRecaudacion(DateOnly Desde, DateOnly Hasta);

public sealed record RecaudacionMesMetodo(DateOnly Mes, MetodoPago Metodo, long Pagos, Dinero Monto);

/// <summary>Fechas locales de solicitud inclusivas.</summary>
public sealed record PeriodoTramites(DateOnly? Desde, DateOnly? Hasta);

public sealed record ConteoTramites(TipoTramite Tipo, EstadoTramite Estado, long Tramites);

public sealed record ReporteTramites(
    IReadOnlyList<ConteoTramites> Desglose, long TotalTramites, long TerminadosConTiempo, decimal? MedianaDias, decimal? PromedioDias);

public interface IRepoEstadisticas
{
    /// <summary>Cobertura por colonia y servicios por calle con el filtro aplicado.</summary>
    Task<(IReadOnlyList<CoberturaColonia> Colonias, IReadOnlyList<CalleServicios> Calles)> ServiciosEstadisticas(
        FiltroServicios filtro, CancellationToken ct = default);

    Task<IReadOnlyList<AdeudoColonia>> AdeudoEstadisticas(FiltroServicios filtro, CancellationToken ct = default);

    Task<ReporteContribuyentesPredial> ContribuyentesPredialEstadisticas(
        GrupoAdeudoPredial? grupo, Pagina? pagina, DateOnly hoy, CancellationToken ct = default);

    Task<IReadOnlyList<RecaudacionMesMetodo>> RecaudacionEstadisticas(PeriodoRecaudacion periodo, CancellationToken ct = default);

    Task<ReporteTramites> TramitesEstadisticas(PeriodoTramites periodo, CancellationToken ct = default);
}
