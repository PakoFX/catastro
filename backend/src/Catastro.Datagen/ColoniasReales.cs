using System.Globalization;
using System.Text;

namespace Catastro.Datagen;

/// <summary>Un asentamiento del catálogo de SEPOMEX (<c>db/colonias/sepomex.csv</c>).</summary>
internal sealed record Asentamiento(string Nombre, string Tipo, string Cp);

/// <summary>Un lugar con nombre y su posición (lng, lat): un polígono de OSM (un punto dentro) o un punto de OSM.</summary>
internal sealed record Lugar(string Nombre, double X, double Y);

/// <summary>Un grupo de manzanas sin polígono de OSM y su centro (lng, lat).</summary>
internal sealed record Grupo(int Id, double X, double Y);

/// <summary>Lo que se inserta en <c>cartografia.colonia</c>.</summary>
internal sealed record ColoniaReal(string Nombre, string Tipo, string Cp);

/// <summary>
/// #495: colonias reales de Coatzacoalcos (<c>db/colonias/</c>). Donde OSM tiene polígono, la colonia es ese contorno
/// con su nombre; el resto de la mancha urbana se agrupa por manzanas y cada grupo toma un nombre y CP reales de
/// SEPOMEX. Aquí van las reglas sin base de datos; la carga está en <see cref="Cargar"/>.
/// </summary>
internal static class ColoniasReales
{
    /// <summary>Manzanas por colonia en lo que no cubre OSM (las de OSM tienen de 1 a 138; la mediana, unas 20).</summary>
    public const int ManzanasPorGrupo = 35;

    /// <summary>Tipos de SEPOMEX que no son colonias.</summary>
    private static readonly HashSet<string> NoSonColonias = new(["Zona industrial", "Equipamiento", "Ejido", "Ranchería"], StringComparer.Ordinal);

    /// <summary>Lo que se quita al comparar nombres: «Lic. Luis Echeverría Álvarez» es «Licenciado Luis Echeverría Álvarez» en SEPOMEX.</summary>
    private static readonly string[] Prefijos = ["licenciado ", "lic ", "coatzacoalcos ", "fraccionamiento ", "colonia ", "unidad habitacional "];

    private const string ConAcento = "áàäâéèëêíìïîóòöôúùüûñ";
    private const string SinAcento = "aaaaeeeeiiiioooouuuun";

    /// <summary>Minúsculas, sin acentos ni signos y sin prefijos como «Fraccionamiento» o «Lic.».</summary>
    public static string Normalizar(string nombre)
    {
        ArgumentNullException.ThrowIfNull(nombre);
        // Con InvariantGlobalization no hay tablas de Unicode (Normalize no separa los acentos): se quitan a mano.
        var sb = new StringBuilder(nombre.Length);
        foreach (var ch in nombre.ToLowerInvariant())
        {
            var i = ConAcento.IndexOf(ch, StringComparison.Ordinal);
            var sin = i >= 0 ? SinAcento[i] : ch;
            sb.Append(char.IsLetterOrDigit(sin) ? sin : ' ');
        }
        var s = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        for (var cambio = true; cambio;)
        {
            cambio = false;
            foreach (var p in Prefijos)
            {
                if (s.StartsWith(p, StringComparison.Ordinal) && s.Length > p.Length)
                {
                    s = s[p.Length..];
                    cambio = true;
                }
            }
        }
        return s;
    }

    /// <summary>
    /// El catálogo limpio: sin los tipos que no son colonias y sin repetidos (mismo nombre y CP, como «Santa María» 96536,
    /// que viene como colonia y como fraccionamiento: se queda el primero).
    /// </summary>
    public static List<Asentamiento> Catalogo(string csv)
    {
        ArgumentNullException.ThrowIfNull(csv);
        var vistos = new HashSet<(string, string)>();
        var salida = new List<Asentamiento>();
        foreach (var linea in csv.Split('\n').Skip(1))
        {
            var c = linea.TrimEnd('\r').Split(',');
            if (c.Length < 3 || NoSonColonias.Contains(c[1]))
            {
                continue;
            }
            var a = new Asentamiento(c[0].Trim(), c[1].Trim(), c[2].Trim());
            if (vistos.Add((Normalizar(a.Nombre), a.Cp)))
            {
                salida.Add(a);
            }
        }
        return salida;
    }

    /// <summary>Distancia aproximada en metros (equirrectangular; sobra para comparar dentro del municipio).</summary>
    private static double Metros(double x1, double y1, double x2, double y2)
    {
        var kx = 111_320 * Math.Cos(18.1 * Math.PI / 180);
        return Math.Sqrt(Math.Pow((x1 - x2) * kx, 2) + Math.Pow((y1 - y2) * 110_574, 2));
    }

    /// <summary>
    /// Nombres y CP reales para los polígonos de OSM y para los grupos de manzanas.
    /// <list type="number">
    /// <item>Cada polígono de OSM toma el CP y el tipo del asentamiento con su nombre; si hay varios (como «Ejidal», en
    /// 96380 y 96495), el del CP ubicado más cerca. Sin coincidencia, el CP ubicado más cerca y tipo «Colonia».</item>
    /// <item>Cada CP queda ubicado donde están los polígonos y puntos de OSM con ese CP. Un CP sin ubicación usa la del
    /// CP más cercano en número (los vecinos en número suelen serlo en el mapa).</item>
    /// <item>Un punto de OSM con nombre de SEPOMEX nombra al grupo libre más cercano.</item>
    /// <item>Los demás grupos toman, del más cercano al más lejano, los asentamientos libres cuyo CP está ubicado más cerca.</item>
    /// </list>
    /// Determinista: a igual distancia decide el orden de las listas.
    /// </summary>
    public static (ColoniaReal[] Poligonos, Dictionary<int, ColoniaReal> Grupos) Asignar(
        IReadOnlyList<Asentamiento> catalogo, IReadOnlyList<Lugar> poligonos, IReadOnlyList<Lugar> puntos, IReadOnlyList<Grupo> grupos)
    {
        ArgumentNullException.ThrowIfNull(catalogo);
        ArgumentNullException.ThrowIfNull(poligonos);
        ArgumentNullException.ThrowIfNull(puntos);
        ArgumentNullException.ThrowIfNull(grupos);
        var porNombre = catalogo.Select((a, i) => (a, i)).ToLookup(t => Normalizar(t.a.Nombre), t => t.i, StringComparer.Ordinal);
        var usados = new HashSet<int>();
        var ubicados = new Dictionary<string, List<(double X, double Y)>>(StringComparer.Ordinal);
        void Ubicar(string cp, double x, double y)
        {
            if (!ubicados.TryGetValue(cp, out var l))
            {
                ubicados[cp] = l = [];
            }
            l.Add((x, y));
        }
        double DistanciaCp(string cp, double x, double y)
        {
            if (ubicados.TryGetValue(cp, out var l))
            {
                return l.Min(p => Metros(p.X, p.Y, x, y));
            }
            if (ubicados.Count == 0)
            {
                return double.MaxValue;
            }
            // Sin ubicación: la del CP más cercano en número.
            var n = int.Parse(cp, CultureInfo.InvariantCulture);
            var vecino = ubicados.Keys.MinBy(k => (Math.Abs(int.Parse(k, CultureInfo.InvariantCulture) - n), k))!;
            return ubicados[vecino].Min(p => Metros(p.X, p.Y, x, y));
        }

        // Las coincidencias únicas ubican sus CP primero, para resolver después las que tienen varios.
        foreach (var l in poligonos.Concat(puntos))
        {
            if (porNombre[Normalizar(l.Nombre)].ToList() is [var unica])
            {
                Ubicar(catalogo[unica].Cp, l.X, l.Y);
            }
        }

        var deOsm = new ColoniaReal[poligonos.Count];
        for (var i = 0; i < poligonos.Count; i++)
        {
            var p = poligonos[i];
            var candidatos = porNombre[Normalizar(p.Nombre)].Where(k => !usados.Contains(k)).ToList();
            if (candidatos.Count > 0)
            {
                var k = candidatos.MinBy(k => DistanciaCp(catalogo[k].Cp, p.X, p.Y));
                usados.Add(k);
                Ubicar(catalogo[k].Cp, p.X, p.Y);
                deOsm[i] = new ColoniaReal(p.Nombre, catalogo[k].Tipo, catalogo[k].Cp);
            }
            else
            {
                var cp = ubicados.Count == 0 ? "96400" : ubicados.Keys.MinBy(c => (DistanciaCp(c, p.X, p.Y), c))!;
                deOsm[i] = new ColoniaReal(p.Nombre, "Colonia", cp);
            }
        }

        var deGrupos = new Dictionary<int, ColoniaReal>();
        foreach (var punto in puntos)
        {
            var k = porNombre[Normalizar(punto.Nombre)].Where(k => !usados.Contains(k))
                .OrderBy(k => DistanciaCp(catalogo[k].Cp, punto.X, punto.Y)).Select(k => (int?)k).FirstOrDefault();
            var g = grupos.Where(g => !deGrupos.ContainsKey(g.Id)).MinBy(g => Metros(g.X, g.Y, punto.X, punto.Y));
            if (k is { } kk && g is not null)
            {
                usados.Add(kk);
                deGrupos[g.Id] = new ColoniaReal(catalogo[kk].Nombre, catalogo[kk].Tipo, catalogo[kk].Cp);
            }
        }

        var pares = (from g in grupos
                     where !deGrupos.ContainsKey(g.Id)
                     from k in Enumerable.Range(0, catalogo.Count)
                     where !usados.Contains(k)
                     select (g, k, d: DistanciaCp(catalogo[k].Cp, g.X, g.Y)))
            .OrderBy(t => t.d).ThenBy(t => t.k).ThenBy(t => t.g.Id);
        foreach (var (g, k, _) in pares)
        {
            if (!deGrupos.ContainsKey(g.Id) && usados.Add(k))
            {
                deGrupos[g.Id] = new ColoniaReal(catalogo[k].Nombre, catalogo[k].Tipo, catalogo[k].Cp);
            }
        }
        // Si se acabaran los nombres (no pasa: se piden tantos grupos como nombres libres), el grupo queda con el CP más cercano.
        foreach (var g in grupos.Where(g => !deGrupos.ContainsKey(g.Id)))
        {
            var cp = ubicados.Count == 0 ? "96400" : ubicados.Keys.MinBy(c => (DistanciaCp(c, g.X, g.Y), c))!;
            deGrupos[g.Id] = new ColoniaReal(string.Create(CultureInfo.InvariantCulture, $"Sector {g.Id}"), "Colonia", cp);
        }
        return (deOsm, deGrupos);
    }

    /// <summary>
    /// Carga las colonias y deja <c>real_mz.colonia_id</c> asignado: las manzanas dentro de un polígono de OSM van a él
    /// (si dos se enciman, gana el más chico) y las demás a su grupo. Cada colonia de OSM es su polígono recortado al
    /// municipio; cada grupo es la unión de sus manzanas «cerrada» (+25 m, −20 m) sin lo que ya tomaron las anteriores.
    /// </summary>
    public static async Task Cargar(Db c)
    {
        ArgumentNullException.ThrowIfNull(c);
        // Polígonos de OSM dentro del municipio, del más chico al más grande; cada uno cede lo que ya tomó uno más chico.
        await c.Ejecutar(
            """
            CREATE TEMP TABLE col_osm ON COMMIT DROP AS
            WITH p AS (SELECT f->'properties'->>'name' AS nombre,
                              ST_CollectionExtract(ST_MakeValid(ST_Intersection(ST_SetSRID(ST_GeomFromGeoJSON(f->>'geometry'), 4326), m.geom)), 3) AS g
                         FROM jsonb_array_elements($1::jsonb->'features') AS f, cartografia.municipio m
                        WHERE m.municipio_id = $2),
                 a AS (SELECT row_number() OVER (ORDER BY ST_Area(g), nombre) AS i, nombre, g FROM p WHERE NOT ST_IsEmpty(g))
            SELECT i, nombre,
                   ST_Multi(ST_CollectionExtract(ST_MakeValid(coalesce(
                     ST_Difference(g, (SELECT ST_Union(b.g) FROM a b WHERE b.i < a.i AND b.g && a.g)), g)), 3)) AS g
              FROM a
            """,
            Reales.Recurso("colonias_poligonos.geojson"),
            Planes.Municipio);
        await c.Ejecutar(
            """
            CREATE TEMP TABLE mz_col ON COMMIT DROP AS
            SELECT z.k, z.zona, (SELECT o.i FROM col_osm o WHERE o.g && z.geom AND ST_Covers(o.g, ST_PointOnSurface(z.geom)) ORDER BY o.i LIMIT 1) AS i,
                   NULL::int AS grupo
              FROM real_mz z
            """);
        // Los polígonos sin manzanas (afueras, otro municipio) no se cargan.
        await c.Ejecutar("DELETE FROM col_osm o WHERE ST_IsEmpty(o.g) OR NOT EXISTS (SELECT 1 FROM mz_col m WHERE m.i = o.i)");

        var poligonos = new List<(long I, Lugar L)>();
        await using (var l = await c.Leer("SELECT i, nombre, ST_X(ST_PointOnSurface(g)), ST_Y(ST_PointOnSurface(g)) FROM col_osm ORDER BY i"))
        {
            while (await l.ReadAsync())
            {
                poligonos.Add((l.GetInt64(0), new Lugar(l.GetString(1), l.GetDouble(2), l.GetDouble(3))));
            }
        }
        // Puntos de OSM en la mancha urbana (a 300 m o menos de una manzana); los de las afueras no nombran nada.
        var puntos = new List<Lugar>();
        await using (var l = await c.Leer(
            """
            SELECT f->'properties'->>'name', ST_X(g), ST_Y(g)
              FROM jsonb_array_elements($1::jsonb->'features') AS f,
                   LATERAL (SELECT ST_SetSRID(ST_GeomFromGeoJSON(f->>'geometry'), 4326) AS g) p
             WHERE EXISTS (SELECT 1 FROM real_mz z WHERE ST_DWithin(z.geom::geography, p.g::geography, 300))
             ORDER BY 1, 2, 3
            """,
            Reales.Recurso("colonias_puntos.geojson")))
        {
            while (await l.ReadAsync())
            {
                puntos.Add(new Lugar(l.GetString(0), l.GetDouble(1), l.GetDouble(2)));
            }
        }

        // Grupos por zona (la ciudad y el resto del municipio no se mezclan), tantos como nombres libres alcancen.
        var catalogo = Catalogo(Reales.Recurso("sepomex.csv"));
        var libres = catalogo.Count - poligonos.Count(p => catalogo.Any(a => Normalizar(a.Nombre) == Normalizar(p.L.Nombre)));
        var porZona = new List<(string Zona, long N)>();
        await using (var l = await c.Leer("SELECT zona, count(*) FROM mz_col WHERE i IS NULL GROUP BY zona ORDER BY zona"))
        {
            while (await l.ReadAsync())
            {
                porZona.Add((l.GetString(0), l.GetInt64(1)));
            }
        }
        var total = porZona.Sum(z => z.N);
        var pedidos = porZona.Select(z => (z.Zona, K: (int)Math.Clamp(Math.Round((double)z.N / ManzanasPorGrupo), 1, Math.Max(1, libres * z.N / Math.Max(1, total))))).ToList();
        var base0 = 0;
        foreach (var (zona, k) in pedidos)
        {
            await c.Ejecutar(
                """
                UPDATE mz_col m SET grupo = $3 + km.col
                  FROM (SELECT z.k, ST_ClusterKMeans(ST_Centroid(z.geom), $2) OVER () AS col
                          FROM real_mz z JOIN mz_col x USING (k) WHERE x.i IS NULL AND x.zona = $1) km
                 WHERE km.k = m.k
                """,
                zona,
                k,
                base0);
            base0 += k;
        }
        var grupos = new List<Grupo>();
        await using (var l = await c.Leer(
            """
            SELECT m.grupo, ST_X(ST_Centroid(ST_Collect(ST_Centroid(z.geom)))), ST_Y(ST_Centroid(ST_Collect(ST_Centroid(z.geom))))
              FROM mz_col m JOIN real_mz z USING (k) WHERE m.grupo IS NOT NULL GROUP BY m.grupo ORDER BY m.grupo
            """))
        {
            while (await l.ReadAsync())
            {
                grupos.Add(new Grupo(l.GetInt32(0), l.GetDouble(1), l.GetDouble(2)));
            }
        }

        var (deOsm, deGrupos) = Asignar(catalogo, [.. poligonos.Select(p => p.L)], puntos, grupos);
        for (var i = 0; i < poligonos.Count; i++)
        {
            var col = deOsm[i];
            await c.Ejecutar(
                """
                WITH ins AS (INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                             SELECT $1, $2, $3, g FROM col_osm WHERE i = $4 RETURNING colonia_id)
                UPDATE real_mz z SET colonia_id = ins.colonia_id FROM ins, mz_col m WHERE m.k = z.k AND m.i = $4
                """,
                col.Nombre,
                col.Tipo,
                col.Cp,
                poligonos[i].I);
        }
        foreach (var g in grupos)
        {
            var col = deGrupos[g.Id];
            await c.Ejecutar(
                """
                WITH s AS (SELECT ST_Buffer(ST_Buffer(ST_Union(z.geom)::geography, 25)::geometry::geography, -20)::geometry AS g
                             FROM real_mz z JOIN mz_col m USING (k) WHERE m.grupo = $4),
                     ins AS (INSERT INTO cartografia.colonia (nombre, tipo_asentamiento, codigo_postal, geom)
                             SELECT $1, $2, $3, ST_Multi(ST_CollectionExtract(ST_MakeValid(coalesce(
                                      ST_Difference(s.g, (SELECT ST_Union(o.geom) FROM cartografia.colonia o WHERE o.geom && s.g)), s.g)), 3))
                               FROM s RETURNING colonia_id)
                UPDATE real_mz z SET colonia_id = ins.colonia_id FROM ins, mz_col m WHERE m.k = z.k AND m.grupo = $4
                """,
                col.Nombre,
                col.Tipo,
                col.Cp,
                g.Id);
        }
    }
}
