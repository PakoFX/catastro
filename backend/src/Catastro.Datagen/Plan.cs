using Catastro.Core;
using Catastro.Core.Predios;
using Catastro.Core.Valores;

namespace Catastro.Datagen;

/// <summary>Un terreno del levantamiento, ya numerado por <see cref="Reales"/>.</summary>
/// <param name="Uso"><c>destino_uso</c> del CAD: HABITACIONAL, COMERCIAL o INSTITUCIONAL.</param>
internal sealed record Terreno(string Zona, string Region, string Manzana, string Lote, decimal Superficie, string Uso, Dinero ValorM2);

/// <summary>Persona física o moral, por índice en su lista.</summary>
internal readonly record struct Titular(bool Moral, int Indice);

internal sealed record Propiedad(Titular Titular, decimal Porcentaje, TipoVinculo Vinculo);

/// <summary>Su contorno es el del predio remetido 1 m (lo calcula PostGIS).</summary>
internal sealed record Construccion(string Tipologia, string Conservacion, string Terminacion, short Anio, short Niveles);

internal sealed record Bimestre(short Ejercicio, short Periodo, Dinero ImporteBase, Dinero Recargos, Dinero Pagado, string? Folio, DateOnly? FechaPago);

internal sealed class Lote
{
    public required ClaveCatastral Clave { get; init; }
    public required decimal SuperficieLegal { get; init; }
    public required string Uso { get; init; }
    public required string EstadoFisico { get; init; }
    public required string TipoRegistro { get; init; }
    public required string NumeroPostal { get; init; }
    public required DateOnly FechaAlta { get; init; }
    public Construccion? Construccion { get; init; }
    public List<Propiedad> Propietarios { get; set; } = [];
    public List<Bimestre> Historial { get; set; } = [];
}

/// <summary>Lotes en el mismo orden que los terrenos recibidos.</summary>
internal sealed record Plan(List<Lote> Lotes, List<PersonaFisica> Fisicas, List<PersonaMoral> Morales);

/// <summary>
/// Plan de los datos sintéticos, sin base de datos: padrón y, para cada terreno del levantamiento real,
/// su clave, uso, construcción, dueños e historial predial. La geometría no se inventa: es la del GeoJSON.
/// </summary>
internal static class Planes
{
    public const string Municipio = "040";
    public const string Localidad = "0001";
    public const string Zona = "01";

    /// <summary>Ejercicios del historial predial: 12 bimestres.</summary>
    private static readonly short[] Ejercicios = [2025, 2026];

    public static readonly string[] Colonias =
    [
        "Centro Histórico", "Brisas del Golfo", "Las Gaviotas", "Puerto Esperanza", "Lomas del Malecón", "El Palmar",
        "Santa Isabel", "Los Manglares", "Petrolera", "Rincón del Río", "Nuevo Coatza", "Las Dunas", "Jardines del Puerto",
        "Villa Marina", "El Tesoro", "Benito Juárez Norte", "Benito Juárez Sur", "Insurgentes", "La Ceiba", "Los Almendros",
        "Playa Azul", "Costa Verde", "Unidad Pescadores", "Industrial Pajaritos", "El Faro", "Las Palmas", "Revolución",
        "San Martín", "Los Laureles", "Prolongación Malecón",
    ];

    /// <summary>Lotes sin dueño sintético: los recibe el ciudadano demo (región 01, manzana 001, lotes 001-003).</summary>
    public const int ReservadosDemo = 3;

    /// <summary>Lotes del instrumento de la notaría demo: región 01, manzana 002, lotes 001-002.</summary>
    public static readonly (string Manzana, string Lote)[] LotesNotaria = [("002", "001"), ("002", "002")];

    private static readonly string[] Conservaciones = ["bueno", "bueno", "regular", "malo"];

    public static ClaveCatastral Clave(string region, string manzana, string lote) => ClaveEn(Zona, region, manzana, lote);

    /// <summary>Clave en cualquier zona (01 = ciudad, 02 = resto del municipio). La localidad queda en 0001.</summary>
    public static ClaveCatastral ClaveEn(string zona, string region, string manzana, string lote) =>
        ClaveCatastral.Componer(new PartesClave(zona, Municipio, Localidad, region, manzana, lote, "00", "00"));

    public static Dinero DineroDe(double x)
    {
        try
        {
            return Dinero.Redondear((decimal)x);
        }
        catch (ErrorValor)
        {
            return Dinero.Cero;
        }
    }

    /// <summary><paramref name="terrenos"/> ordenados por clave: los tres primeros son los reservados del ciudadano demo.</summary>
    public static Plan Planear(ulong semilla, IReadOnlyList<Terreno> terrenos)
    {
        var azar = new Azar(semilla);
        var n = terrenos.Count;
        var ocupadas = new HashSet<string>(StringComparer.Ordinal);
        var fisicas = Personas.Fisicas(azar, Math.Max(n * 3 / 4, 10), ocupadas);
        var morales = Personas.Morales(azar, Math.Max(n / 50, 5), fisicas.Count);
        var lotes = new List<Lote>(n);
        for (var i = 0; i < n; i++)
        {
            var t = terrenos[i];
            var l = NuevoLote(azar, t);
            l.Propietarios = Propietarios(azar, i, fisicas.Count, morales.Count);
            l.Historial = Historial(azar, l, t.ValorM2, i);
            lotes.Add(l);
        }
        return new Plan(lotes, fisicas, morales);
    }

    private static Lote NuevoLote(Azar azar, Terreno t)
    {
        var institucional = t.Uso == "INSTITUCIONAL";
        var uso = t.Uso switch
        {
            "HABITACIONAL" => "habitacional",
            "COMERCIAL" => "comercial",
            _ => "indefinido",
        };
        var x = azar.Entre(0.0, 1.0);
        var estadoFisico = institucional ? "construido" : t.Uso == "INDEFINIDO" ? "baldio" : x switch
        {
            < 0.85 => "construido",
            < 0.92 => "baldio",
            < 0.97 => "en_construccion",
            _ => "precaria",
        };
        x = azar.Entre(0.0, 1.0);
        var tipoRegistro = institucional ? "institucion" : x < 0.99 ? "privado" : "dominio_publico_municipal";
        // 5 % de los predios trae una superficie legal que difiere un poco de la del CAD.
        var legal = azar.Prob(0.05) ? Math.Round(t.Superficie * (decimal)azar.Entre(0.97, 1.03), 2) : t.Superficie;
        Construccion? construccion = null;
        if (estadoFisico is "construido" or "en_construccion" or "precaria")
        {
            var tipologia = (estadoFisico, uso) switch
            {
                ("precaria", _) => "PREC",
                (_, "comercial" or "indefinido") => "COM",
                _ when t.ValorM2.ComoDecimal > 1800m => "HAB-RES",
                _ when t.ValorM2.ComoDecimal > 1300m => "HAB-MED",
                _ => "HAB-POP",
            };
            var conservacion = azar.Elegir(Conservaciones);
            var terminacion = estadoFisico == "en_construccion" ? "obra_negra" : "terminada";
            var anio = (short)(1970 + azar.Rango(56));
            var niveles = (short)(azar.Prob(0.3) ? 2 : 1);
            construccion = new Construccion(tipologia, conservacion, terminacion, anio, niveles);
        }
        var numero = int.TryParse(t.Lote, out var v) ? v : 0;
        var a = 1980 + azar.Rango(46);
        var m = 1 + azar.Rango(12);
        var d = 1 + azar.Rango(28);
        return new Lote
        {
            Clave = ClaveEn(t.Zona, t.Region, t.Manzana, t.Lote),
            SuperficieLegal = legal,
            Uso = uso,
            EstadoFisico = estadoFisico,
            TipoRegistro = tipoRegistro,
            NumeroPostal = (100 + (2 * numero)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            FechaAlta = new DateOnly(a, m, d),
            Construccion = construccion,
        };
    }

    private static List<Propiedad> Propietarios(Azar azar, int i, int fisicas, int morales)
    {
        if (i < ReservadosDemo)
        {
            return [];
        }
        var x = azar.Entre(0.0, 1.0);
        if (x < 0.03)
        {
            return [new Propiedad(new Titular(true, azar.Rango(morales)), 100m, TipoVinculo.Propietario)];
        }
        if (x < 0.15)
        {
            decimal[] porciones = azar.Prob(0.5) ? [60m, 40m] : azar.Prob(0.5) ? [50m, 50m] : [50m, 30m, 20m];
            var vistos = new HashSet<int>();
            var salida = new List<Propiedad>();
            foreach (var p in porciones)
            {
                var f = azar.Rango(fisicas);
                while (!vistos.Add(f))
                {
                    f = (f + 1) % fisicas;
                }
                salida.Add(new Propiedad(new Titular(false, f), p, TipoVinculo.Copropietario));
            }
            return salida;
        }
        return [new Propiedad(new Titular(false, azar.Rango(fisicas)), 100m, TipoVinculo.Propietario)];
    }

    /// <summary>
    /// 12 bimestres; 20 % de los predios con adeudo en los últimos 1-4 (ERS §10.3).
    /// Los dos primeros del ciudadano demo al corriente; el tercero debe el último bimestre.
    /// </summary>
    private static List<Bimestre> Historial(Azar azar, Lote l, Dinero valorM2, int i)
    {
        const decimal tasa = 0.00025m; // 0.15 % anual del valor del suelo, por bimestre
        var calculado = valorM2.Multiplicar(l.SuperficieLegal * tasa);
        var minimo = DineroDe(120.0);
        var @base = calculado > minimo ? calculado : minimo;
        var adeudo = i switch
        {
            0 or 1 => 0,
            2 => 1,
            _ when i < ReservadosDemo => 0,
            _ when azar.Prob(0.2) => 1 + azar.Rango(4),
            _ => 0,
        };
        var total = Ejercicios.Length * 6;
        var salida = new List<Bimestre>(total);
        var n = 0;
        foreach (var ejercicio in Ejercicios)
        {
            for (short periodo = 1; periodo <= 6; periodo++, n++)
            {
                var debe = n >= total - adeudo;
                var atraso = total - n;
                var recargos = debe ? @base.Multiplicar(2 * atraso / 100m) : Dinero.Cero;
                var mes = (periodo * 2) - 1;
                // El último bimestre de 2026 abre en noviembre: pagos hasta el día 12.
                var dias = (ejercicio, periodo) == (2026, 6) ? 12 : 28;
                salida.Add(new Bimestre(
                    ejercicio,
                    periodo,
                    @base,
                    recargos,
                    debe ? Dinero.Cero : @base,
                    debe ? null : FormattableString.Invariant($"TES-{ejercicio}-{(i * total) + n + 1:D7}"),
                    debe ? null : new DateOnly(ejercicio, mes, 1 + azar.Rango(dias))));
            }
        }
        return salida;
    }
}
