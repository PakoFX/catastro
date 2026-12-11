using System.Text.Json;
using System.Text.RegularExpressions;

namespace Catastro.Datagen;

/// <summary>Lo que se inserta en <c>cartografia.colonia</c>, más la fuente de su polígono.</summary>
internal sealed record ColoniaReal(string Nombre, string Tipo, string Cp, string Fuente);

/// <summary>
/// Colonias reales de Coatzacoalcos (<c>db/colonias/colonias.geojson</c>; cómo se armó, en <c>db/colonias/LEEME.md</c>).
/// Cada colonia es un polígono del INE o, donde el INE no llega, del INEGI. Ya vienen sin traslapes y cubren todas
/// las manzanas del Marco Geoestadístico, así que aquí solo se validan, se recortan al municipio y se asignan.
/// </summary>
internal static partial class ColoniasReales
{
    [GeneratedRegex(@"^\d{5}$")]
    private static partial Regex CodigoPostal();

    /// <summary>Las colonias del GeoJSON, validadas: nombre, tipo y fuente sin vacíos y CP de cinco dígitos.</summary>
    /// <exception cref="InvalidDataException">Si una colonia no trae alguno de esos datos.</exception>
    public static List<ColoniaReal> Leer(string geojson)
    {
        ArgumentNullException.ThrowIfNull(geojson);
        using var doc = JsonDocument.Parse(geojson);
        var salida = new List<ColoniaReal>();
        foreach (var f in doc.RootElement.GetProperty("features").EnumerateArray())
        {
            var p = f.GetProperty("properties");
            string Texto(string campo) =>
                p.TryGetProperty(campo, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()!.Trim() is { Length: > 0 } t
                    ? t
                    : throw new InvalidDataException($"Una colonia del GeoJSON no trae «{campo}» (n.º {salida.Count + 1}).");
            var colonia = new ColoniaReal(Texto("nombre"), Texto("tipo"), Texto("cp"), Texto("fuente"));
            if (!CodigoPostal().IsMatch(colonia.Cp))
            {
                throw new InvalidDataException($"«{colonia.Nombre}» trae un CP inválido: {colonia.Cp}.");
            }
            if (!f.TryGetProperty("geometry", out var g) || g.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidDataException($"«{colonia.Nombre}» no trae polígono.");
            }
            salida.Add(colonia);
        }
        return salida;
    }

    /// <summary>
    /// Carga las colonias recortadas al municipio y deja <c>real_mz.colonia_id</c> asignado: cada manzana va a la colonia
    /// que contiene un punto suyo. Las manzanas se movieron hasta ~25 m al ajustarlas a los lotes; la que quede fuera de
    /// todas va a la colonia más cercana.
    /// </summary>
    public static async Task Cargar(Db c)
    {
        ArgumentNullException.ThrowIfNull(c);
        var geojson = Reales.Recurso("colonias.geojson");
        var colonias = Leer(geojson);
        await c.Ejecutar(
            """
            CREATE TEMP TABLE col_real ON COMMIT DROP AS
            SELECT (n - 1)::int AS i,
                   ST_Multi(ST_CollectionExtract(ST_MakeValid(ST_Intersection(ST_SetSRID(ST_GeomFromGeoJSON(f->>'geometry'), 4326), m.geom)), 3)) AS g,
                   NULL::bigint AS colonia_id
              FROM jsonb_array_elements($1::jsonb->'features') WITH ORDINALITY AS t(f, n), cartografia.municipio m
             WHERE m.municipio_id = $2
            """,
            geojson,
            Planes.Municipio);
        for (var i = 0; i < colonias.Count; i++)
        {
            var col = colonias[i];
            // Fuera del municipio no queda nada que cargar.
            await c.Ejecutar(
                """
                WITH ins AS (INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                             SELECT $1, $2, $3, g FROM col_real WHERE i = $4 AND NOT ST_IsEmpty(g) RETURNING colonia_id)
                UPDATE col_real r SET colonia_id = ins.colonia_id FROM ins WHERE r.i = $4
                """,
                col.Nombre,
                col.Tipo,
                col.Cp,
                i);
        }
        await c.Ejecutar(
            """
            UPDATE real_mz z
               SET colonia_id = (SELECT r.colonia_id FROM col_real r
                                  WHERE r.colonia_id IS NOT NULL AND r.g && z.geom AND ST_Covers(r.g, ST_PointOnSurface(z.geom))
                                  ORDER BY ST_Area(r.g), r.i LIMIT 1)
            """);
        await c.Ejecutar(
            """
            UPDATE real_mz z
               SET colonia_id = (SELECT r.colonia_id FROM col_real r WHERE r.colonia_id IS NOT NULL ORDER BY r.g <-> z.geom, r.i LIMIT 1)
             WHERE z.colonia_id IS NULL
            """);
    }
}
