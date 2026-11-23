using Catastro.Core;
using Catastro.Core.Valores;

namespace Catastro.Datagen;

/// <summary>Persona física ficticia con CURP válida y RFC en la mitad de los casos.</summary>
internal sealed record PersonaFisica(string Nombres, string ApellidoPaterno, string ApellidoMaterno, Curp Curp, Rfc? Rfc);

/// <summary>Persona moral (RFC de 12) con representante: índice en la lista de personas físicas.</summary>
internal sealed record PersonaMoral(string RazonSocial, Rfc Rfc, int Representante);

/// <summary>
/// Personas ficticias con CURP y RFC válidos según los value objects de core.
/// Los nombres son comunes en México; la combinación es inventada.
/// </summary>
internal static class Personas
{
    private static readonly string[] NombresH =
    [
        "José", "Juan", "Luis", "Carlos", "Jorge", "Miguel", "Francisco", "Alejandro", "Roberto", "Fernando",
        "Ricardo", "Eduardo", "Raúl", "Javier", "Sergio", "Arturo", "Manuel", "Héctor", "Daniel", "Óscar",
        "Rafael", "Ernesto", "Gerardo", "Andrés", "Pedro", "Ramón", "Enrique", "Víctor", "Alberto", "Julio",
    ];

    private static readonly string[] NombresM =
    [
        "María", "Guadalupe", "Rosa", "Patricia", "Laura", "Elena", "Leticia", "Adriana", "Verónica", "Gabriela",
        "Claudia", "Silvia", "Teresa", "Alejandra", "Martha", "Lucía", "Mónica", "Sandra", "Beatriz", "Norma",
        "Araceli", "Isabel", "Carmen", "Yolanda", "Diana", "Karla", "Fernanda", "Susana", "Irma", "Angélica",
    ];

    private static readonly string[] Apellidos =
    [
        "Hernández", "García", "Martínez", "López", "González", "Pérez", "Rodríguez", "Sánchez", "Ramírez", "Cruz",
        "Flores", "Gómez", "Morales", "Vázquez", "Jiménez", "Reyes", "Díaz", "Torres", "Gutiérrez", "Ruiz",
        "Mendoza", "Aguilar", "Ortiz", "Moreno", "Castillo", "Romero", "Álvarez", "Méndez", "Chávez", "Rivera",
        "Juárez", "Ramos", "Domínguez", "Herrera", "Medina", "Castro", "Vargas", "Guzmán", "Velázquez", "Rojas",
        "Contreras", "Salazar", "Luna", "Ortega", "Santiago", "Guerrero", "Bautista", "Estrada", "Cortés", "Alvarado",
        "Sosa", "Fuentes", "Toledo", "Peña", "Zamudio", "Cabrera", "Lara", "Espinoza", "Ríos", "Uscanga",
    ];

    /// <summary>Entidades de nacimiento: la mayoría veracruzanos, algunos de estados vecinos.</summary>
    private static readonly string[] Entidades = ["VZ", "VZ", "VZ", "VZ", "VZ", "VZ", "VZ", "TC", "OC", "CS", "PL", "DF", "YN", "CM"];

    private static readonly string[] Giros = ["Inmobiliaria", "Comercializadora", "Constructora", "Servicios", "Grupo", "Distribuidora"];

    private static readonly string[] Razones =
    [
        "del Golfo", "Coatza", "Istmo", "Puerto Norte", "Malecón", "Pajaritos", "Barrillas", "Río Calzadas", "Allende",
        "Sotavento", "Tonalá", "Las Barrillas",
    ];

    private static readonly char[] AlfabetoHomoclave = [.. "ABCDEFGHIJKLMNPQRSTUVWXYZ0123456789"];

    /// <summary>Mayúsculas sin acentos, como se escriben en la CURP (la Ñ cuenta como X).</summary>
    internal static string Plegar(string s) => new([.. s
        .Select(c => c switch
        {
            'á' or 'Á' => 'A',
            'é' or 'É' => 'E',
            'í' or 'Í' => 'I',
            'ó' or 'Ó' => 'O',
            'ú' or 'Ú' or 'ü' or 'Ü' => 'U',
            'ñ' or 'Ñ' => 'X',
            >= 'a' and <= 'z' => (char)(c - 'a' + 'A'),
            _ => c,
        })
        .Where(c => c is >= 'A' and <= 'Z')]);

    private static bool EsVocal(char c) => c is 'A' or 'E' or 'I' or 'O' or 'U';

    /// <summary>Primera vocal (o consonante) interna: después de la primera letra.</summary>
    private static char Interna(string s, bool vocal) => s.Skip(1).Where(c => EsVocal(c) == vocal).DefaultIfEmpty('X').First();

    private static string Homoclave(Azar azar) => new([azar.Elegir(AlfabetoHomoclave), azar.Elegir(AlfabetoHomoclave), azar.Elegir(AlfabetoHomoclave)]);

    private static Rfc? RfcO(string texto)
    {
        try
        {
            return Rfc.Nuevo(texto);
        }
        catch (ErrorValor)
        {
            return null;
        }
    }

    /// <summary>
    /// <paramref name="n"/> personas físicas con CURP únicas (estructura de RENAPO + dígito verificador de core)
    /// y RFC en la mitad de ellas.
    /// </summary>
    public static List<PersonaFisica> Fisicas(Azar azar, int n, HashSet<string> ocupadas)
    {
        var rfcs = new HashSet<string>(StringComparer.Ordinal);
        var salida = new List<PersonaFisica>(n);
        while (salida.Count < n)
        {
            var mujer = azar.Prob(0.5);
            var lista = mujer ? NombresM : NombresH;
            var nombres = azar.Elegir(lista);
            if (azar.Prob(0.3))
            {
                nombres = $"{nombres} {azar.Elegir(lista)}";
            }
            var paterno = azar.Elegir(Apellidos);
            var materno = azar.Elegir(Apellidos);
            var (p, m, n1) = (Plegar(paterno), Plegar(materno), Plegar(nombres));
            var aa = 45 + azar.Rango(55);
            var mm = 1 + azar.Rango(12);
            var dd = 1 + azar.Rango(28);
            var entidad = azar.Elegir(Entidades);
            var fecha = FormattableString.Invariant($"{aa:D2}{mm:D2}{dd:D2}");
            var basee = $"{p[0]}{Interna(p, true)}{m[0]}{n1[0]}{fecha}{(mujer ? 'M' : 'H')}{entidad}{Interna(p, false)}{Interna(m, false)}{Interna(n1, false)}";
            // El diferenciador (posición 17) separa homónimos nacidos el mismo día; dígito = siglo XX.
            Curp? curp = null;
            for (var d = 0; d < 10 && curp is null; d++)
            {
                try
                {
                    var c = Curp.Completar(FormattableString.Invariant($"{basee}{d}"));
                    if (!ocupadas.Contains(c.Valor))
                    {
                        curp = c;
                    }
                }
                catch (ErrorValor)
                {
                }
            }
            if (curp is null)
            {
                continue;
            }
            ocupadas.Add(curp.Valor);
            Rfc? rfc = null;
            if (azar.Prob(0.5) && RfcO(curp.Valor[..10] + Homoclave(azar)) is { } r && rfcs.Add(r.Valor))
            {
                rfc = r;
            }
            salida.Add(new PersonaFisica(nombres, paterno, materno, curp, rfc));
        }
        return salida;
    }

    /// <summary>Personas morales (RFC de 12) con un representante legal persona física.</summary>
    public static List<PersonaMoral> Morales(Azar azar, int n, int fisicas)
    {
        var rfcs = new HashSet<string>(StringComparer.Ordinal);
        var salida = new List<PersonaMoral>(n);
        while (salida.Count < n)
        {
            var giro = azar.Elegir(Giros);
            var nombre = azar.Elegir(Razones);
            var razonSocial = $"{giro} {nombre} S.A. de C.V.";
            var iniciales = new string([.. $"{giro} {nombre} SA"
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w is not ("del" or "de" or "las" or "Las"))
                .Select(Plegar)
                .Where(w => w.Length > 0)
                .Select(w => w[0])
                .Take(3)]);
            var aa = 90 + azar.Rango(10);
            var mm = 1 + azar.Rango(12);
            var dd = 1 + azar.Rango(28);
            var texto = FormattableString.Invariant($"{iniciales}{aa:D2}{mm:D2}{dd:D2}") + Homoclave(azar);
            if (RfcO(texto) is not { } rfc || !rfcs.Add(rfc.Valor))
            {
                continue;
            }
            salida.Add(new PersonaMoral(razonSocial, rfc, azar.Rango(fisicas)));
        }
        return salida;
    }
}
