// make datos: genera los datos sintéticos (solo local/test).
// make sembrar (staging/produccion): solo la cartografía de INEGI, con SOLO_CARTOGRAFIA=1.
// Variables: DATABASE_URL_MIGRACIONES (dueño), SEMILLA (2026), LOTIFICAR (1 = lotes sintéticos),
// SOLO_CARTOGRAFIA (1 = sin predios ni personas).
using System.Diagnostics;
using System.Globalization;
using Catastro.Datagen;
using Npgsql;

if (Environment.GetEnvironmentVariable("PERMITIR_DATOS") != "1")
{
    await Console.Error.WriteLineAsync("Error: usa `make datos` (solo local/test)");
    return 1;
}

static ulong Entero(string nombre, ulong omision) =>
    Environment.GetEnvironmentVariable(nombre) is { Length: > 0 } v
        ? ulong.TryParse(v, CultureInfo.InvariantCulture, out var n) ? n : throw new InvalidOperationException($"{nombre} no es un entero")
        : omision;

var op = new Opciones(Entero("SEMILLA", 2026), Entero("LOTIFICAR", 1) == 1, Entero("SOLO_CARTOGRAFIA", 0) == 1);
var url = Environment.GetEnvironmentVariable("DATABASE_URL_MIGRACIONES") is { Length: > 0 } u
    ? u
    : throw new InvalidOperationException("falta DATABASE_URL_MIGRACIONES");
await using var fuente = NpgsqlDataSource.Create(Db.Cadena(url));
var reloj = Stopwatch.StartNew();
var r = await Carga.Asegurar(fuente, op);
var inv = CultureInfo.InvariantCulture;
if (r.YaExistia)
{
    Console.WriteLine("  Ya había datos: no se regeneró nada (para empezar de cero: make borrar && make all).");
}
else if (op.SoloCartografia)
{
    Console.WriteLine(string.Create(inv, $"  Cartografía de INEGI: {r.Regiones} regiones, {r.Colonias} colonias, {r.Manzanas} manzanas, {r.Tramos} tramos de calle (sin predios)"));
    return 0;
}
else
{
    Console.WriteLine(string.Create(inv, $"  Semilla {op.Semilla}: {r.Regiones} regiones, {r.Colonias} colonias, {r.Manzanas} manzanas, {r.Tramos} tramos de calle, {r.Predios} predios,"));
    Console.WriteLine(string.Create(inv, $"  {r.Construcciones} construcciones, {r.Personas} personas, {r.Propietarios} vínculos de propiedad, {r.Bimestres} bimestres de predial"));
}
Console.WriteLine(string.Create(inv, $"  Cuentas demo vinculadas (si existen): ciu@demo → 3 predios, not@demo → notaría 7.  {reloj.Elapsed.TotalSeconds:F1} s"));
return 0;
