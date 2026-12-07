-- RF-MAP-07: modelos ilustrativos por categoría. Las huellas se trazan en
-- metros, en el marco del lote, y solo se calculan para los predios visibles.
CREATE OR REPLACE FUNCTION cartografia.clasificacion_3d(
    fisico catalogo.estado_fisico, tipo catalogo.tipo_predio, uso catalogo.uso_predio,
    registro catalogo.tipo_registro, superficie numeric, n bigint,
    OUT categoria text, OUT niveles smallint, OUT variante smallint
)
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    WITH c AS (
        SELECT CASE
            WHEN fisico = 'baldio' OR (fisico IS NULL AND tipo = 'rural') THEN 'baldio'
            WHEN fisico IN ('en_construccion', 'precaria') THEN 'obra'
            WHEN uso = 'indefinido' AND superficie > 50000 THEN 'escuela'
            WHEN uso = 'comercial' AND superficie > 50000 THEN 'comercio'
            WHEN uso = 'habitacional' AND superficie > 50000 THEN 'casa'
            WHEN registro <> 'privado' AND superficie BETWEEN 1000 AND 50000 THEN 'escuela'
            WHEN registro <> 'privado' THEN 'publico'
            WHEN uso = 'habitacional' AND n % 25 = 0 AND superficie BETWEEN 2000 AND 20000 THEN 'escuela'
            WHEN uso = 'comercial' THEN 'comercio'
            WHEN uso = 'industrial' THEN 'industria'
            WHEN n % 12 = 0 AND superficie BETWEEN 200 AND 5000 THEN 'edificio'
            ELSE 'casa'
        END AS cat
    )
    SELECT cat, (CASE cat
        WHEN 'baldio' THEN 0
        WHEN 'edificio' THEN 4 + (n / 100) % 9
        WHEN 'escuela' THEN 1 + (n / 100) % 2
        WHEN 'publico' THEN 1 + (n / 100) % 3
        WHEN 'casa' THEN CASE WHEN superficie > 10000 THEN 1
                              WHEN (n / 100) % 20 = 0 THEN 3 ELSE 1 + (n / 1000) % 2 END
        ELSE 1
    END)::smallint, ((n / 10000) % 4)::smallint FROM c;
$$;

CREATE OR REPLACE FUNCTION cartografia.volumen_3d(
    p cartografia.predio, OUT categoria text, OUT niveles smallint, OUT variante smallint
)
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT v.* FROM cartografia.clasificacion_3d(p.estado_fisico, p.tipo_predio, p.uso, p.tipo_registro,
        p.superficie_m2, abs(hashtext(p.uuid_publico::text)::bigint)) v;
$$;

-- Extrae solo superficies. Una huella contenida evita la intersección GEOS.
CREATE OR REPLACE FUNCTION cartografia.recorte_3d(huella geometry, limite geometry)
RETURNS geometry LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT CASE WHEN huella && limite AND ST_CoveredBy(huella, limite) THEN huella
                WHEN NOT (huella && limite) OR NOT ST_Intersects(huella, limite)
                    THEN ST_SetSRID('POLYGON EMPTY'::geometry, ST_SRID(limite))
                ELSE ST_CollectionExtract(ST_Intersection(huella, limite), 3) END;
$$;

CREATE OR REPLACE FUNCTION cartografia.rectangulo_3d(
    x0 double precision, y0 double precision, x1 double precision, y1 double precision
)
RETURNS geometry LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT CASE WHEN x1 - x0 >= 0.08 AND y1 - y0 >= 0.08
                THEN ST_MakeEnvelope(x0, y0, x1, y1, 32615) END;
$$;

CREATE OR REPLACE FUNCTION cartografia.alto_cuerpo_3d(cat text, pisos smallint, tono smallint)
RETURNS double precision LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT (CASE cat WHEN 'casa' THEN 3.0 * pisos WHEN 'edificio' THEN 3.1 * pisos
        WHEN 'comercio' THEN 4.0 WHEN 'industria' THEN 6.5 + tono * 0.8
        WHEN 'publico' THEN 3.3 * pisos WHEN 'escuela' THEN 3.2 * pisos ELSE 1.9 END)::double precision;
$$;

-- Cuerpo compacto para los lotes grandes de Plano con la cámara cercana.
CREATE OR REPLACE FUNCTION cartografia.huella_cuerpo_3d(g geometry, z integer)
RETURNS geometry LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    WITH lote AS (
        SELECT d.geom FROM ST_Dump(g) d ORDER BY ST_Area(d.geom) DESC, d.path LIMIT 1
    ), plano AS (
        SELECT ST_Transform(l.geom, 3857) AS geom FROM lote l
    ), rect AS MATERIALIZED (
        SELECT p.geom, ST_Centroid(ST_Envelope(p.geom)) AS centro,
               least((ST_XMax(p.geom) - ST_XMin(p.geom)) * 0.36, 36.0) AS dx,
               least((ST_YMax(p.geom) - ST_YMin(p.geom)) * 0.36, 32.0) AS dy
          FROM plano p
    ), huella AS (
        SELECT r.geom, r.dx, r.dy, cartografia.recorte_3d(ST_Expand(r.centro, r.dx, r.dy), r.geom) AS central
          FROM rect r
    )
    SELECT CASE WHEN ST_NPoints(d.geom) > 5 AND z = 16
                THEN ST_SimplifyPreserveTopology(d.geom, 0.15) ELSE d.geom END
      FROM huella h CROSS JOIN LATERAL ST_Dump(
        CASE WHEN ST_Area(h.central) < h.dx * h.dy
             THEN cartografia.recorte_3d(ST_Expand(ST_PointOnSurface(h.geom), h.dx, h.dy), h.geom)
             ELSE h.central END) d
     ORDER BY ST_Area(d.geom) DESC, d.path LIMIT 1;
$$;

-- RF-MAP-07: la tesela clasifica una vez y construye el detalle según el zoom.
-- Las franjas de muro de dos pisos contiguos comparten una sola pieza.
CREATE OR REPLACE FUNCTION cartografia.fachada_3d(
    inferior double precision, piso double precision, pisos integer, vidrio boolean
)
RETURNS TABLE (base double precision, alto double precision, material text)
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT inferior, inferior + piso * pisos, 'muro' WHERE NOT vidrio
    UNION ALL
    SELECT inferior, inferior + 0.9, 'muro' WHERE vidrio AND pisos > 0
    UNION ALL
    SELECT inferior + i * piso + 0.9, inferior + (i + 1) * piso - 0.4, 'vidrio'
      FROM generate_series(0, pisos - 1) i WHERE vidrio
    UNION ALL
    SELECT inferior + (i + 1) * piso - 0.4, inferior + least((i + 1) * piso + 0.9, piso * pisos), 'muro'
      FROM generate_series(0, pisos - 1) i WHERE vidrio;
$$;

-- El anillo sigue el perímetro real. Un corte circular de diámetro igual al
-- acceso abre la barda incluso cuando la arista del lote es oblicua.
CREATE OR REPLACE FUNCTION cartografia.barda_3d(lote geometry, acceso geometry, grueso double precision, vano double precision)
RETURNS geometry LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    SELECT ST_Difference(ST_Difference(lote, ST_Buffer(lote, -grueso)),
                         ST_Buffer(acceso, vano / 2, 'quad_segs=4'));
$$;

CREATE OR REPLACE FUNCTION cartografia.cancha_3d(hueco geometry)
RETURNS geometry LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    centro geometry := ST_Centroid(hueco);
    xmin double precision := ST_XMin(hueco);
    ymin double precision := ST_YMin(hueco);
    ancho_hueco double precision := ST_XMax(hueco) - xmin;
    fondo_hueco double precision := ST_YMax(hueco) - ymin;
    candidato geometry;
    posicion record;
BEGIN
    candidato := ST_Expand(centro, 7.5, 13);
    IF ST_Within(candidato, hueco) THEN
        RETURN candidato;
    END IF;
    candidato := ST_Expand(centro, 13, 7.5);
    IF ST_Within(candidato, hueco) THEN
        RETURN candidato;
    END IF;

    -- Ordena coordenadas y solo construye huellas hasta hallar la primera que cabe.
    FOR posicion IN
        SELECT o.x, o.y, d.ancho, d.fondo
          FROM (VALUES (15, 26), (26, 15)) d(ancho, fondo)
         CROSS JOIN generate_series(0, 24) i
         CROSS JOIN generate_series(0, 24) j
         CROSS JOIN LATERAL (SELECT xmin + i * (ancho_hueco - d.ancho) / 24 AS x,
                                    ymin + j * (fondo_hueco - d.fondo) / 24 AS y) o
         WHERE ancho_hueco >= d.ancho AND fondo_hueco >= d.fondo
         ORDER BY (o.x + d.ancho / 2.0 - ST_X(centro)) ^ 2
                + (o.y + d.fondo / 2.0 - ST_Y(centro)) ^ 2, d.ancho, i, j
    LOOP
        candidato := cartografia.rectangulo_3d(posicion.x, posicion.y,
                                               posicion.x + posicion.ancho, posicion.y + posicion.fondo);
        IF ST_Within(candidato, hueco) THEN
            RETURN candidato;
        END IF;
    END LOOP;
    RETURN NULL;
END;
$$;

CREATE OR REPLACE FUNCTION cartografia.escuela_3d(lote geometry, acceso geometry, h double precision, z integer)
RETURNS TABLE (parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE plpgsql IMMUTABLE STRICT PARALLEL SAFE AS $$
DECLARE
    interior geometry := ST_Buffer(lote, -4);
    barda geometry := cartografia.barda_3d(lote, acceso, 0.3, 5);
    cancha geometry;
    reserva geometry;
    pabellones geometry[] := ARRAY[]::geometry[];
    candidatos geometry[];
    huella geometry;
    ampliada geometry;
    conjunto geometry;
    libre geometry;
    hueco geometry;
    patio geometry;
    conexion geometry;
    i_primera integer;
    otras geometry[];
    paso_x double precision := greatest(3.0, ST_XMax(lote) / 28);
    paso_y double precision := greatest(3.0, ST_YMax(lote) / 28);
    objetivo integer := least(5, greatest(1, (ST_Area(lote) / 2500)::integer + 1));
    i integer;
BEGIN
    RETURN QUERY SELECT 'barda'::text, 0.0::double precision, 2.4::double precision, 'barda'::text, barda;
    IF ST_IsEmpty(interior) THEN
        RETURN;
    END IF;
    IF ST_Area(lote) > 2000 THEN
        objetivo := greatest(3, objetivo);
    END IF;

    -- Se prueban las dos orientaciones. Las aulas parten de 18 m para que
    -- las más largas no impidan armar filas separadas por al menos 3 m.
    SELECT ARRAY(
        SELECT r.geom
          FROM (VALUES (18.0, 7.5), (7.5, 18.0)) d(ancho, fondo)
         CROSS JOIN LATERAL generate_series(0, floor((ST_XMax(interior) - ST_XMin(interior) - d.ancho) / paso_x)::integer) x
         CROSS JOIN LATERAL generate_series(0, floor((ST_YMax(interior) - ST_YMin(interior) - d.fondo) / paso_y)::integer) y
         CROSS JOIN LATERAL (SELECT ST_XMin(interior) + x * paso_x AS x, ST_YMin(interior) + y * paso_y AS y) o
         CROSS JOIN LATERAL (SELECT cartografia.rectangulo_3d(o.x, o.y, o.x + d.ancho, o.y + d.fondo) AS geom) r
         WHERE ST_Within(r.geom, interior)
         ORDER BY d.fondo, o.y, o.x
    ) INTO candidatos;

    -- Conserva espacio para la cancha si aún caben tres aulas. El segundo
    -- recorrido recupera ese espacio cuando el lote es estrecho o cóncavo.
    reserva := cartografia.cancha_3d(interior);
    FOR intento IN 1..2 LOOP
        pabellones := ARRAY[]::geometry[];
        FOREACH huella IN ARRAY candidatos LOOP
            CONTINUE WHEN reserva IS NOT NULL AND ST_DWithin(huella, reserva, 2.5);
            CONTINUE WHEN EXISTS (SELECT 1 FROM unnest(pabellones) p WHERE ST_DWithin(huella, p, 2.9));
            pabellones := array_append(pabellones, huella);
            EXIT WHEN cardinality(pabellones) >= objetivo;
        END LOOP;
        EXIT WHEN reserva IS NULL OR cardinality(pabellones) >= least(3, objetivo);
        reserva := NULL;
    END LOOP;

    -- El recorrido lineal puede elegir un aula que bloquee tres alternativas.
    -- Se prueban solo pares compatibles con la primera y se para al hallar el trío.
    IF objetivo >= 3 AND cardinality(pabellones) < 3 AND cardinality(candidatos) >= 3 THEN
        FOR i_primera IN 1..cardinality(candidatos) - 2 LOOP
            WITH compatibles AS MATERIALIZED (
                SELECT a.g, a.n FROM unnest(candidatos[i_primera + 1:]) WITH ORDINALITY a(g, n)
                 WHERE NOT ST_DWithin(candidatos[i_primera], a.g, 2.9)
            )
            SELECT ARRAY[b.g, c.g] INTO otras
              FROM compatibles b CROSS JOIN LATERAL (
                  SELECT a.g FROM compatibles a WHERE a.n > b.n AND NOT ST_DWithin(b.g, a.g, 2.9)
                   ORDER BY a.n LIMIT 1
              ) c
             ORDER BY b.n LIMIT 1;
            IF otras IS NOT NULL THEN
                pabellones := array_prepend(candidatos[i_primera], otras);
                EXIT;
            END IF;
        END LOOP;
    END IF;

    -- Un lote angosto puede admitir un aula más corta con el mismo retiro.
    IF cardinality(pabellones) = 0 THEN
        huella := cartografia.recorte_3d(ST_Expand(ST_PointOnSurface(interior), 3.75, 9), interior);
        IF ST_Area(huella) >= 24 THEN
            pabellones := ARRAY[huella];
        END IF;
    ELSE
        FOR i IN 1..cardinality(pabellones) LOOP
            huella := pabellones[i];
            FOR incremento IN REVERSE 12..6 BY 6 LOOP
                ampliada := ST_Expand(huella,
                    CASE WHEN ST_XMax(huella) - ST_XMin(huella) > 10 THEN incremento / 2.0 ELSE 0 END,
                    CASE WHEN ST_YMax(huella) - ST_YMin(huella) > 10 THEN incremento / 2.0 ELSE 0 END);
                IF ST_Within(ampliada, interior)
                    AND (reserva IS NULL OR NOT ST_DWithin(ampliada, reserva, 2.5))
                    AND NOT EXISTS (SELECT 1 FROM unnest(pabellones) WITH ORDINALITY p(g, n)
                                    WHERE n <> i AND ST_DWithin(ampliada, p.g, 2.9)) THEN
                    pabellones[i] := ampliada;
                    EXIT;
                END IF;
            END LOOP;
        END LOOP;
    END IF;

    RETURN QUERY
    SELECT 'pabellon'::text, 0.0::double precision, h, 'muro'::text, p FROM unnest(pabellones) p
    UNION ALL
    SELECT 'cubierta'::text, h, h + 0.24, 'lamina'::text, p FROM unnest(pabellones) p;
    IF z < 18 THEN
        RETURN;
    END IF;

    conjunto := ST_Collect(pabellones);
    libre := CASE WHEN conjunto IS NULL THEN interior
                  ELSE ST_Difference(interior, ST_Buffer(conjunto, 2, 'join=mitre')) END;
    -- Primero se intenta el componente libre de mayor superficie.
    FOR hueco IN SELECT d.geom FROM ST_Dump(libre) d ORDER BY ST_Area(d.geom) DESC, d.path LOOP
        cancha := cartografia.cancha_3d(hueco);
        EXIT WHEN cancha IS NOT NULL;
    END LOOP;
    IF cancha IS NOT NULL THEN
        patio := ST_Difference(cartografia.recorte_3d(ST_Expand(cancha, 3, 4), hueco), cancha);
    ELSE
        SELECT d.geom INTO hueco FROM ST_Dump(libre) d ORDER BY ST_Area(d.geom) DESC, d.path LIMIT 1;
        patio := cartografia.recorte_3d(ST_Expand(ST_PointOnSurface(hueco), 7.5, 13), hueco);
    END IF;

    SELECT c.linea INTO conexion
      FROM unnest(pabellones) WITH ORDINALITY p(g, n)
     CROSS JOIN LATERAL (SELECT ST_ShortestLine(p.g, patio) AS linea) c
     WHERE ST_CoveredBy(c.linea, interior) AND ST_Length(c.linea) > 0
       AND NOT EXISTS (SELECT 1 FROM unnest(pabellones) WITH ORDINALITY q(g, n)
                       WHERE q.n <> p.n AND ST_DWithin(q.g, c.linea, 1.1))
     ORDER BY ST_Length(c.linea), p.n LIMIT 1;

    RETURN QUERY
    SELECT 'cancha'::text, 0.0::double precision, 0.14::double precision, 'cancha'::text, cancha
    UNION ALL SELECT 'patio', 0.0, 0.13, 'patio', patio
    UNION ALL SELECT 'pasillo', 2.65, 2.94, 'lamina',
        ST_Difference(cartografia.recorte_3d(ST_Buffer(conexion, 1.1, 'endcap=flat'), interior), conjunto)
    UNION ALL SELECT 'marquesina', 2.4, 2.73, 'lamina',
        cartografia.recorte_3d(ST_Expand(acceso, 2.7, 1.15), lote);
END;
$$;

-- Se conserva la primera aula completa entre las dos orientaciones grandes.
-- Solo las celdas parciales necesitan probar recortes y comparar sus áreas.
CREATE OR REPLACE FUNCTION cartografia.huella_aula_3d(punto geometry, util geometry, vertical boolean)
RETURNS geometry LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    WITH opciones AS MATERIALIZED (
        SELECT dx, dy, ST_Expand(punto, dx, dy) AS g, (dx < dy) <> vertical AS giro
          FROM (VALUES (17, 7), (7, 17), (12, 7), (7, 12)) m(dx, dy)
    ), completa AS MATERIALIZED (
        SELECT o.g FROM opciones o WHERE o.dx * o.dy = 119 AND ST_CoveredBy(o.g, util)
         ORDER BY o.giro, o.dx LIMIT 1
    )
    SELECT coalesce((SELECT g FROM completa), (
        SELECT d.geom FROM opciones o
         CROSS JOIN LATERAL ST_Dump(cartografia.recorte_3d(o.g, util)) d
         CROSS JOIN LATERAL (SELECT ST_Area(d.geom) AS area OFFSET 0) a
        WHERE a.area >= 225
          AND least(ST_XMax(d.geom) - ST_XMin(d.geom), ST_YMax(d.geom) - ST_YMin(d.geom)) >= 8
        ORDER BY a.area DESC, o.giro, o.dx, d.path LIMIT 1));
$$;

-- La rejilla sigue el marco del lote y aprovecha las celdas parciales del retiro real.
CREATE OR REPLACE FUNCTION cartografia.campus_3d(
    lote geometry, interior geometry, acceso geometry, ancho double precision, largo double precision,
    razon double precision, tono smallint, z integer
)
RETURNS TABLE (parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    WITH medidas AS (
        SELECT greatest(44.0, greatest(ancho, largo) / 28) AS paso,
               ST_PointOnSurface(interior) AS centro
    ), marcos AS MATERIALIZED (
        SELECT i, j, m.centro, r.g
          FROM medidas m
         CROSS JOIN LATERAL generate_series(0, ceil(ancho / m.paso)::int - 1) AS cx(i)
         CROSS JOIN LATERAL generate_series(0, ceil(largo / m.paso)::int - 1) AS cy(j)
         CROSS JOIN LATERAL (SELECT cartografia.rectangulo_3d(i * m.paso + 3, j * m.paso + 3,
                                    least((i + 1) * m.paso, ancho) - 3, least((j + 1) * m.paso, largo) - 3) AS g) r
         WHERE r.g && interior
    ), celdas AS MATERIALIZED (
        SELECT i, j, m.centro, ST_PointOnSurface(rec.g) AS punto, rec.g AS util
          FROM marcos m
         CROSS JOIN LATERAL (
            SELECT d.geom AS g FROM ST_Dump(cartografia.recorte_3d(m.g, interior)) d
             CROSS JOIN LATERAL (SELECT ST_Area(d.geom) AS area OFFSET 0) a
             WHERE a.area >= 300
             ORDER BY a.area DESC, d.path LIMIT 1
         ) rec
    ), plazas AS MATERIALIZED (
        SELECT i, j, punto, r.g
          FROM celdas CROSS JOIN LATERAL (SELECT ST_Expand(punto, 18, 18) AS g) r
         WHERE ST_Within(r.g, util)
         ORDER BY ST_Distance(punto, centro), j, i
         LIMIT CASE WHEN ST_Area(lote) >= 45000 THEN 2 ELSE 1 END
    ), libres AS (
        SELECT c.* FROM celdas c WHERE NOT EXISTS (SELECT 1 FROM plazas p WHERE p.i = c.i AND p.j = c.j)
    ), rectoria AS MATERIALIZED (
        SELECT i, j, r.g, 3 + tono % 2 AS pisos, 3.5::double precision AS piso
          FROM libres
         CROSS JOIN LATERAL (SELECT CASE WHEN razon > 2.2 AND largo > ancho
              THEN ST_Expand(punto, 9, 18) ELSE ST_Expand(punto, 18, 9) END AS g) r
         WHERE ST_Within(r.g, util)
         ORDER BY ST_Distance(punto, acceso), j, i LIMIT 1
    ), biblioteca AS MATERIALIZED (
        SELECT l.i, l.j, r.g, 3 AS pisos, 3.8::double precision AS piso
          FROM libres l
         CROSS JOIN LATERAL (SELECT ST_Expand(l.punto, 16, 11) AS g) r
         WHERE ST_Within(r.g, l.util)
           AND NOT EXISTS (SELECT 1 FROM rectoria p WHERE p.i = l.i AND p.j = l.j)
         ORDER BY ST_Distance(l.punto, l.centro), l.j, l.i LIMIT 1
    ), estacionamiento AS MATERIALIZED (
        SELECT l.i, l.j, r.g
          FROM libres l
         CROSS JOIN LATERAL (SELECT cartografia.recorte_3d(ST_Expand(l.punto, 18, 15), l.util) AS g) r
         WHERE ST_Area(r.g) >= 250
           AND NOT EXISTS (SELECT 1 FROM rectoria p WHERE p.i = l.i AND p.j = l.j)
           AND NOT EXISTS (SELECT 1 FROM biblioteca p WHERE p.i = l.i AND p.j = l.j)
         ORDER BY ST_Distance(l.punto, acceso), l.j, l.i LIMIT 1
    ), celdas_aulas AS MATERIALIZED (
        SELECT l.punto, l.util, l.i, l.j,
               CASE WHEN razon > 2.2 THEN largo > ancho ELSE (l.i + l.j + tono) % 3 = 0 END AS vertical,
               row_number() OVER (ORDER BY ST_Distance(l.punto, l.centro), l.j, l.i) AS orden
          FROM libres l
         WHERE NOT EXISTS (SELECT 1 FROM rectoria p WHERE p.i = l.i AND p.j = l.j)
           AND NOT EXISTS (SELECT 1 FROM biblioteca p WHERE p.i = l.i AND p.j = l.j)
           AND NOT EXISTS (SELECT 1 FROM estacionamiento p WHERE p.i = l.i AND p.j = l.j)
    ), aulas_cercanas AS MATERIALIZED (
        SELECT l.punto, r.g, l.i, l.j, l.orden
          FROM celdas_aulas l
         CROSS JOIN LATERAL (SELECT cartografia.huella_aula_3d(l.punto, l.util, l.vertical) AS g OFFSET 0) r
         WHERE l.orden <= 32 AND r.g IS NOT NULL
         ORDER BY l.orden LIMIT 11
    ), aulas_elegidas AS (
        SELECT * FROM aulas_cercanas
        UNION ALL
        (SELECT l.punto, r.g, l.i, l.j, l.orden
           FROM celdas_aulas l
          CROSS JOIN LATERAL (SELECT cartografia.huella_aula_3d(l.punto, l.util, l.vertical) AS g OFFSET 0) r
          WHERE l.orden > 32 AND r.g IS NOT NULL
          ORDER BY l.orden LIMIT (SELECT 11 - count(*) FROM aulas_cercanas))
    ), aulas AS MATERIALIZED (
        SELECT a.punto, a.g, 2 + (a.i + a.j + tono) % 2 AS pisos,
               (3.3 + 0.05 * ((row_number() OVER (ORDER BY a.orden) - 1) % 6))::double precision AS piso
          FROM aulas_elegidas a
    ), edificios AS MATERIALIZED (
        SELECT g, pisos, piso, pisos * piso AS h, 0.30 AS cubierta, 'rectoria'::text AS parte FROM rectoria
        UNION ALL SELECT g, pisos, piso, pisos * piso, 0.38, 'biblioteca' FROM biblioteca
        UNION ALL SELECT g, pisos, piso, pisos * piso, 0.28, 'pabellon' FROM aulas
    ), fachadas AS MATERIALIZED (
        SELECT e.piso, e.pisos, r.g FROM edificios e
         CROSS JOIN LATERAL (SELECT cartografia.recorte_3d(cartografia.rectangulo_3d(
            ST_XMin(e.g), ST_YMin(e.g) - 0.24, ST_XMax(e.g), ST_YMin(e.g)), interior) AS g) r
         WHERE z >= 18
    ), exteriores AS (
        SELECT cartografia.barda_3d(lote, acceso, 0.35, 10) AS barda,
               ST_Expand(acceso, 5, 2) AS acceso_techado,
               coalesce((SELECT punto FROM plazas p ORDER BY ST_Distance(p.punto, m.centro), p.j, p.i LIMIT 1), m.centro) AS destino,
               coalesce((SELECT ST_Union(g) FROM edificios), ST_GeomFromText('POLYGON EMPTY', 32615)) AS masas,
               coalesce((SELECT ST_Union(g) FROM fachadas), ST_GeomFromText('POLYGON EMPTY', 32615)) AS frentes,
               coalesce((SELECT ST_Union(g) FROM plazas), ST_GeomFromText('POLYGON EMPTY', 32615)) AS patios
          FROM medidas m
    )
    SELECT e.parte, 0.0::double precision, e.h, 'muro', e.g FROM edificios e
    UNION ALL SELECT 'cubierta', h, h + cubierta, 'lamina', g FROM edificios
    UNION ALL SELECT 'barda', 0, 2.4, 'barda', barda FROM exteriores
    UNION ALL SELECT 'marquesina', 2.4, 2.8, 'lamina', cartografia.recorte_3d(acceso_techado, lote) FROM exteriores WHERE z >= 18
    UNION ALL SELECT 'patio', 0, 0.12, 'patio', g FROM plazas WHERE z >= 18
    UNION ALL SELECT 'cancha', 0.12, 0.16, 'cancha', ST_Expand(punto, 10, 17) FROM plazas WHERE z >= 18
    UNION ALL SELECT 'estacionamiento', 0, 0.10, 'estacionamiento', g FROM estacionamiento WHERE z >= 18
    UNION ALL SELECT 'patio', 0, 0.13, 'patio',
        ST_Difference(cartografia.recorte_3d(ST_Buffer(ST_MakeLine(acceso, destino), 3, 'endcap=flat'), lote),
                      ST_Union(ARRAY[masas, frentes, patios, barda, (SELECT g FROM estacionamiento)]))
      FROM exteriores WHERE z >= 18
    -- Cada pabellón se une con su vecino más cercano y solo el más cercano llega al patio:
    -- unir todos con el patio dibujaba una estrella.
    UNION ALL SELECT 'pasillo', 2.7, 3.0, 'lamina',
        ST_Difference(cartografia.recorte_3d(ST_Union(ST_Buffer(t.linea, 1.3, 'endcap=flat')), interior),
                      ST_Union(ARRAY[e.masas, e.frentes, e.acceso_techado]))
      FROM exteriores e
     CROSS JOIN LATERAL (
        SELECT ST_MakeLine(a.punto, v.punto) AS linea FROM aulas a
         CROSS JOIN LATERAL (SELECT b.punto FROM aulas b WHERE NOT ST_Equals(b.punto, a.punto)
                              ORDER BY ST_Distance(a.punto, b.punto) LIMIT 1) v
        UNION ALL
        SELECT ST_MakeLine(e.destino, (SELECT a.punto FROM aulas a ORDER BY ST_Distance(a.punto, e.destino) LIMIT 1))
     ) t
     WHERE z >= 18 GROUP BY e.masas, e.frentes, e.acceso_techado
    UNION ALL SELECT 'ventana', f.base, f.alto, f.material, e.g FROM fachadas e
     CROSS JOIN LATERAL cartografia.fachada_3d(0, e.piso, e.pisos, true) f
     WHERE f.material = 'vidrio';
$$;

CREATE OR REPLACE FUNCTION cartografia.plaza_comercial_3d(
    lote geometry, interior geometry, acceso geometry, ancho double precision, largo double precision,
    razon double precision, tono smallint, z integer
)
RETURNS TABLE (parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    WITH bandas AS (
        SELECT least(4 + least(greatest(largo * 0.45, 24), CASE WHEN razon > 2.2 THEN 52 ELSE 85 END),
                    largo - 34) AS fin_est
    ), medidas AS (
        SELECT ancho, largo, fin_est, least(42 + 8 * tono, ancho * 0.38) AS frente,
               least(34 + 6 * tono, 0.65 * (largo - fin_est - 16)) AS fondo,
               least(14 + 2 * (tono % 2), largo - fin_est - 16) AS fondo_local,
               12 + 2 * (tono % 3) AS frente_local,
               ST_Area(lote) >= 60000 AND ancho >= 160 AS dos
          FROM bandas
    ), posiciones_ancla AS MATERIALIZED (
        SELECT r.g, m.dos, p.x, p.y,
               ST_Distance(ST_Centroid(r.g), ST_SetSRID(ST_MakePoint(
                   m.ancho * CASE WHEN razon > 2.2 THEN CASE WHEN tono % 2 = 0 THEN 0.24 ELSE 0.76 END
                                  WHEN m.dos THEN 0.25 ELSE 0.5 END, m.largo), 32615)) AS distancia
          FROM medidas m
         CROSS JOIN generate_series(0, 12) AS fx(i)
         CROSS JOIN generate_series(0, 10) AS fy(j)
         CROSS JOIN LATERAL (SELECT 5 + (m.ancho - m.frente - 10) * i / 12 AS x,
                                    m.largo - 5 - m.fondo
                                        - (m.largo - 19 - m.fondo - m.fin_est) * j / 10 AS y) p
         CROSS JOIN LATERAL (SELECT cartografia.rectangulo_3d(
             p.x, p.y, p.x + m.frente, p.y + m.fondo) AS g) r
         WHERE m.ancho >= m.frente + 10 AND p.y >= m.fin_est + 14 AND ST_Within(r.g, interior)
    ), ancla_principal AS (
        SELECT * FROM posiciones_ancla ORDER BY distancia, x, y LIMIT 1
    ), anclas AS MATERIALIZED (
        SELECT a.g, 8 + 0.4 * tono AS h, 2.4 AS vuelo, 3.6 AS altura_toldo, 4.0 AS alto_toldo,
               0.35 AS cubierta, 'lamina' AS acabado
          FROM (SELECT g FROM ancla_principal UNION ALL
                (SELECT a.g FROM posiciones_ancla a CROSS JOIN ancla_principal p
                  WHERE a.dos AND NOT ST_DWithin(a.g, p.g, 3)
                  ORDER BY abs(a.y - p.y), abs(a.x - (ancho - p.x - (ST_XMax(p.g) - ST_XMin(p.g)))), a.x, a.y
                  LIMIT 1)) a
    ), malla_locales AS (
        SELECT m.*, greatest(m.frente_local + 2, (m.ancho - 10) / 45) AS px,
               greatest(m.fondo_local + 4, (m.largo - m.fin_est - 19) / 28) AS py
          FROM medidas m
    ), candidatos AS (
        SELECT r.g, f.j, c.i, ST_Distance(r.g, acceso) AS distancia,
               CASE WHEN razon <= 2.2 AND f.j IN (1, 2)
                          AND abs(p.x + m.frente_local / 2.0 - ST_X(acceso)) BETWEEN 2 * m.px AND 3 * m.px
                    THEN 0 WHEN f.j = 0 THEN 1 ELSE 2 END AS sector
          FROM malla_locales m
         CROSS JOIN LATERAL generate_series(0, floor((m.ancho - 10 - m.frente_local) / m.px)::int) AS c(i)
         CROSS JOIN LATERAL generate_series(0, floor((m.largo - m.fin_est - 19 - m.fondo_local) / m.py)::int) AS f(j)
         CROSS JOIN LATERAL (SELECT 5 + i * m.px AS x, m.fin_est + 14 + j * m.py AS y) p
         CROSS JOIN LATERAL (SELECT cartografia.rectangulo_3d(p.x, p.y,
                                    p.x + m.frente_local, p.y + m.fondo_local) AS g) r
         WHERE ST_Within(r.g, interior) AND ST_Area(r.g) >= 90
           AND NOT EXISTS (SELECT 1 FROM anclas a WHERE ST_DWithin(a.g, r.g, 3))
         ORDER BY sector, f.j, distancia, c.i LIMIT 10
    ), locales AS (
        SELECT c.g, 4.6 + 0.1 * ((row_number() OVER (ORDER BY c.j, c.distancia, c.i) - 1 + tono) % 10) AS h,
               1.6 AS vuelo, 3.2 AS altura_toldo, 3.5 AS alto_toldo,
               0.26 AS cubierta, 'losa' AS acabado
          FROM candidatos c
    ), edificios AS MATERIALIZED (
        SELECT * FROM anclas UNION ALL SELECT * FROM locales
    ), estacionamiento AS (
        SELECT cartografia.recorte_3d(cartografia.rectangulo_3d(4, 4, ancho - 4, fin_est), interior) AS g, fin_est
          FROM bandas
    ), marcas AS (
        SELECT e.g, ST_Union(ARRAY[
            (SELECT ST_Union(cartografia.rectangulo_3d(4, f.y, ancho - 4, f.y + 1.8))
               FROM generate_series(10.5::numeric, e.fin_est::numeric, 18::numeric) AS f(y)),
            cartografia.rectangulo_3d(ST_X(acceso) - 2.25, 4, ST_X(acceso) + 2.25, e.fin_est)
        ]) AS franjas FROM estacionamiento e
    )
    SELECT 'cuerpo', 0.0::double precision, h::double precision, 'muro', g FROM edificios
    UNION ALL SELECT 'cubierta', h, h + cubierta, acabado, g FROM edificios
    UNION ALL SELECT 'toldo', altura_toldo, alto_toldo, 'toldo', cartografia.recorte_3d(
        cartografia.rectangulo_3d(ST_XMin(g), ST_YMin(g) - vuelo, ST_XMax(g), ST_YMin(g)), interior) FROM edificios
    UNION ALL SELECT 'aparador', 0.16, altura_toldo, 'aparador', cartografia.recorte_3d(
        cartografia.rectangulo_3d(ST_XMin(g), ST_YMin(g) - 0.35, ST_XMax(g), ST_YMin(g)), interior) FROM edificios WHERE z >= 18
    UNION ALL SELECT 'letrero', alto_toldo, CASE WHEN acabado = 'lamina' THEN 7.2 ELSE h END, 'letrero',
        cartografia.recorte_3d(cartografia.rectangulo_3d(ST_XMin(g), ST_YMin(g) - 0.35, ST_XMax(g), ST_YMin(g)), interior)
      FROM edificios WHERE z >= 18
    UNION ALL SELECT 'estacionamiento', 0, 0.10, 'estacionamiento', g FROM estacionamiento WHERE z >= 18
    UNION ALL SELECT 'pasillo', 0.10, 0.15, 'patio', cartografia.recorte_3d(franjas, g)
      FROM marcas WHERE z >= 18
    UNION ALL SELECT 'plaza', 0, 0.16, 'patio',
        cartografia.recorte_3d(cartografia.rectangulo_3d(4, fin_est, ancho - 4, fin_est + 12), interior)
      FROM bandas WHERE z >= 18;
$$;

CREATE OR REPLACE FUNCTION cartografia.fraccionamiento_3d(
    lote geometry, interior geometry, acceso geometry, ancho double precision, largo double precision,
    razon double precision, tono smallint, z integer
)
RETURNS TABLE (parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    WITH traza AS (
        SELECT 2 * least(2, greatest(1, ceil(ancho / 128)::int)) AS nx,
               least(6, ceil(largo / 42)::int, greatest(1, floor(largo / 38)::int)) AS ny,
               razon <= 2.0 AND tono = 3 AS vertical, ST_PointOnSurface(interior) AS centro
    ), pasos AS (
        SELECT *, ancho / nx AS px, largo / ny AS py FROM traza
    ), calles AS (
        SELECT cartografia.recorte_3d(ST_Union(c.g), interior) AS g FROM pasos m
         CROSS JOIN LATERAL (
             SELECT cartografia.rectangulo_3d(i * px - w, 0, i * px + w, largo) AS g
               FROM generate_series(1, m.nx - 1) i
              CROSS JOIN LATERAL (SELECT CASE WHEN i = m.nx / 2 THEN 4.5 ELSE 3.5 END AS w) a
             UNION ALL
             SELECT cartografia.rectangulo_3d(0, j * py - 3.5, ancho, j * py + 3.5)
               FROM generate_series(1, m.ny - 1) j
             UNION ALL
             SELECT ST_Buffer(ST_MakeLine(acceso, ST_SetSRID(ST_MakePoint(ancho / 2, 0), 32615)), 4.5, 'endcap=flat')
         ) c
    ), manzanas AS MATERIALIZED (
        SELECT i, j, m.vertical, r.g AS marco, r2.g, ST_Centroid(r.g) AS punto,
               row_number() OVER (ORDER BY ST_Distance(m.centro, ST_Centroid(r.g)), j, i) AS orden
          FROM pasos m
         CROSS JOIN LATERAL generate_series(0, m.nx - 1) i
         CROSS JOIN LATERAL generate_series(0, m.ny - 1) j
         CROSS JOIN LATERAL (SELECT cartografia.rectangulo_3d(
             i * px + 6.5, j * py + 5.5, (i + 1) * px - 6.5, (j + 1) * py - 5.5) AS g) r
         CROSS JOIN LATERAL (SELECT cartografia.recorte_3d(r.g, interior) AS g) r2
         WHERE ST_Area(r2.g) >= 450
    ), parque AS (
        SELECT g, CASE WHEN ST_Within(ST_Expand(punto, 7, 12), g) THEN ST_Expand(punto, 7, 12) END AS cancha
          FROM manzanas WHERE orden = 1
    ), candidatos AS (
        SELECT m.i, m.j, fila, k, m.g AS limite, r.g, ST_Area(m.g) AS area,
               CASE WHEN (m.i + m.j + k + tono) % 2 = 0 THEN 3.1 ELSE 6.0 END AS h
          FROM manzanas m CROSS JOIN (VALUES (-1), (1)) f(fila)
         CROSS JOIN LATERAL (SELECT 14 + 2 * (tono % 4) AS ancho_casa, 9 + tono % 3 AS fondo_casa) d
         CROSS JOIN LATERAL generate_series(0, least(11, floor((ST_XMax(m.marco) - ST_XMin(m.marco) - 4)
                                                              / (d.ancho_casa + 1.8))::int - 1)) k
         CROSS JOIN LATERAL (SELECT ST_XMin(m.marco) + 2 + k * (d.ancho_casa + 1.8) AS x,
            ST_Y(m.punto) + CASE WHEN fila = 1 THEN 2 ELSE -2 - d.fondo_casa END AS y) p
         CROSS JOIN LATERAL (SELECT cartografia.rectangulo_3d(x, y, x + d.ancho_casa, y + d.fondo_casa) AS g) r
         WHERE NOT m.vertical AND m.orden > 1 AND ST_Within(r.g, m.g)
         ORDER BY area DESC, m.j, m.i, k, fila LIMIT 24
    ), torres AS (
        SELECT t.g, m.g AS limite, CASE WHEN (m.i + m.j + tono) % 2 = 0 THEN 9.6 ELSE 12.8 END AS h
          FROM (SELECT i, j, g, punto FROM manzanas
                 WHERE vertical AND orden > 1 ORDER BY ST_Area(g) DESC, j, i LIMIT 10) m
         CROSS JOIN LATERAL (SELECT ST_Translate(ST_Expand(m.punto, 13 + tono % 4, 6), 0, fila * 8) AS g
              FROM (VALUES (-1), (1)) p(fila)) t
         WHERE ST_Within(t.g, m.g)
    ), edificios AS MATERIALIZED (
        SELECT c.g, c.limite, c.h, 0.22 AS cubierta, CASE WHEN tono = 2 THEN 'lamina' ELSE 'losa' END AS acabado,
               CASE WHEN c.h > 4 THEN 2 ELSE 1 END AS pisos, 3.0 AS piso FROM candidatos c
        UNION ALL SELECT t.g, t.limite, t.h, 0.30, 'losa', round(t.h / 3.2)::int, 3.2 FROM torres t
    ), banquetas AS (
        SELECT ST_Difference(ST_Union(ST_Difference(g, ST_Buffer(marco, -1))),
            coalesce((SELECT ST_Union(g) FROM edificios), ST_GeomFromText('POLYGON EMPTY', 32615))) AS g
          FROM manzanas WHERE orden > 1
    )
    SELECT 'cuerpo', 0.0::double precision, h::double precision, 'muro', g FROM edificios
    UNION ALL SELECT 'cubierta', h, h + cubierta, acabado, g FROM edificios
    UNION ALL SELECT 'barda', 0, 2.1, 'barda', cartografia.barda_3d(lote, acceso, 0.25, 8) WHERE tono IN (0, 1)
    UNION ALL SELECT 'calle', 0, 0.10, 'calle-interna',
        ST_Difference(c.g, coalesce((SELECT ST_Union(g) FROM manzanas), ST_GeomFromText('POLYGON EMPTY', 32615)))
      FROM calles c WHERE z >= 18
    UNION ALL SELECT 'patio', 0.10, 0.13, 'patio', g FROM banquetas WHERE z >= 18
    UNION ALL SELECT 'patio', 0, 0.12, 'patio', g FROM parque WHERE z >= 18
    UNION ALL SELECT 'cancha', 0.12, 0.15, 'cancha', cancha FROM parque WHERE z >= 18
    UNION ALL SELECT 'ventana', f.base, f.alto, f.material, cartografia.recorte_3d(cartografia.rectangulo_3d(
        ST_XMin(e.g), ST_YMin(e.g) - 0.24, ST_XMax(e.g), ST_YMin(e.g)), e.limite)
      FROM edificios e CROSS JOIN LATERAL cartografia.fachada_3d(0, e.piso, e.pisos, true) f
     WHERE z >= 18 AND f.material = 'vidrio';
$$;

CREATE OR REPLACE FUNCTION cartografia.conjunto_3d(
    lote geometry, interior geometry, acceso geometry, ancho double precision, largo double precision,
    tipo text, tono smallint, z integer, ambos boolean
)
RETURNS TABLE (nivel text, parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE AS $$
    WITH marco AS (
        SELECT greatest(ancho, largo) / least(ancho, largo) AS razon
    ), piezas AS MATERIALIZED (
        SELECT t.* FROM marco CROSS JOIN LATERAL cartografia.campus_3d(lote, interior, acceso, ancho, largo, razon, tono, z) t
         WHERE tipo = 'campus'
        UNION ALL
        SELECT t.* FROM marco CROSS JOIN LATERAL cartografia.plaza_comercial_3d(lote, interior, acceso, ancho, largo, razon, tono, z) t
         WHERE tipo = 'plaza'
        UNION ALL
        SELECT t.* FROM marco CROSS JOIN LATERAL cartografia.fraccionamiento_3d(lote, interior, acceso, ancho, largo, razon, tono, z) t
         WHERE tipo = 'fraccionamiento'
    ), fragmentos AS MATERIALIZED (
        SELECT p.parte, p.base, p.alto, p.material, d.geom, ST_Area(d.geom) AS area
          FROM piezas p CROSS JOIN LATERAL ST_Dump(ST_CollectionExtract(p.geom, 3)) d
         WHERE p.base >= 0 AND p.alto > p.base
    ), compacto AS MATERIALIZED (
        SELECT d.geom, ST_Area(d.geom) AS area
          FROM ST_Dump(cartografia.recorte_3d(ST_Expand(ST_PointOnSurface(interior), 10, 8), interior)) d
         ORDER BY area DESC, d.path LIMIT 1
    ), niveles AS (
        SELECT 'medio'::text AS nivel, 8 AS area_minima, 16 AS tope WHERE ambos OR z < 18
        UNION ALL SELECT 'alto', 2, 40 WHERE z >= 18
    )
    SELECT n.nivel, a.* FROM niveles n CROSS JOIN LATERAL (
    WITH admitidos AS MATERIALIZED (
        SELECT f.* FROM fragmentos f WHERE f.area >= n.area_minima
           AND (n.nivel = 'alto' OR f.parte IN ('rectoria', 'biblioteca', 'pabellon', 'cuerpo', 'cubierta', 'barda', 'toldo'))
    ), tiene_edificios AS (
        SELECT 1 FROM admitidos f WHERE f.parte IN ('rectoria', 'biblioteca', 'pabellon', 'cuerpo') LIMIT 1
    ), agrupadas AS (
        SELECT f.parte, f.base, f.alto, f.material, ST_Multi(ST_Collect(f.geom ORDER BY ST_AsEWKB(f.geom))) AS geom
          FROM admitidos f WHERE EXISTS (SELECT 1 FROM tiene_edificios)
         GROUP BY f.parte, f.base, f.alto, f.material
        UNION ALL
        SELECT CASE WHEN tipo = 'campus' THEN 'pabellon' ELSE 'cuerpo' END, 0.0, 6.4, 'muro', ST_Multi(d.geom)
          FROM compacto d WHERE NOT EXISTS (SELECT 1 FROM tiene_edificios) AND d.area >= n.area_minima
    )
    SELECT a.* FROM agrupadas a ORDER BY CASE a.parte
        WHEN 'rectoria' THEN 1 WHEN 'biblioteca' THEN 1 WHEN 'pabellon' THEN 1 WHEN 'cuerpo' THEN 1
        WHEN 'cubierta' THEN 2 WHEN 'barda' THEN 3 WHEN 'toldo' THEN 3
        WHEN 'estacionamiento' THEN 4 WHEN 'calle' THEN 4 WHEN 'plaza' THEN 4 WHEN 'patio' THEN 4
        WHEN 'cancha' THEN 4 WHEN 'pasillo' THEN CASE WHEN a.material = 'patio' THEN 4 ELSE 5 END
        ELSE 5 END, ST_Area(a.geom) DESC, a.parte, a.base, a.alto, a.material, ST_AsEWKB(a.geom)
    LIMIT n.tope
    ) a;
$$;

-- Recibe la clasificación y la calle ya proyectada. El modelo se construye en UTM.
CREATE OR REPLACE FUNCTION cartografia.partes_3d_niveles_utm(
    g geometry, z integer, cat text, pisos smallint, tono smallint, calle geometry, ambos boolean
)
RETURNS TABLE (nivel text, parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE plpgsql IMMUTABLE PARALLEL SAFE AS $$
DECLARE
    lote geometry;
    marco geometry;
    anillo geometry;
    frente geometry;
    origen geometry;
    acceso geometry;
    interior geometry;
    cuerpo geometry;
    rect geometry;
    torre geometry;
    fachada geometry;
    tramo geometry;
    aparador geometry;
    toldo geometry;
    angulo double precision;
    dx double precision;
    dy double precision;
    ancho double precision;
    largo double precision;
    area_lote double precision;
    lado_corto double precision;
    razon double precision;
    conjunto text;
    centro double precision;
    x0 double precision;
    x1 double precision;
    y0 double precision;
    y1 double precision;
    f0 double precision;
    f1 double precision;
    fy double precision;
    fw double precision;
    h double precision;
    es_rectangular boolean;
    compacto boolean := false;
BEGIN
    IF z < 16 OR cat = 'baldio' OR g IS NULL OR ST_IsEmpty(g) THEN
        RETURN;
    END IF;

    IF ST_NumGeometries(g) > 1 THEN
        SELECT d.geom INTO lote FROM ST_Dump(g) d ORDER BY ST_Area(d.geom) DESC, d.path LIMIT 1;
    ELSE
        lote := ST_GeometryN(g, 1);
    END IF;
    lote := ST_Transform(lote, 32615);
    area_lote := ST_Area(lote);
    marco := ST_OrientedEnvelope(lote);
    IF ST_GeometryType(marco) <> 'ST_Polygon' THEN
        RETURN;
    END IF;
    anillo := ST_ExteriorRing(ST_ForcePolygonCCW(marco));
    ancho := ST_Distance(ST_PointN(anillo, 1), ST_PointN(anillo, 2));
    largo := ST_Distance(ST_PointN(anillo, 2), ST_PointN(anillo, 3));
    lado_corto := least(ancho, largo);
    IF lado_corto < 0.35 THEN
        RETURN;
    END IF;
    razon := greatest(ancho, largo) / lado_corto;
    conjunto := CASE
        WHEN cat = 'escuela' AND area_lote >= 15000 AND lado_corto >= 55 THEN 'campus'
        WHEN cat = 'comercio' AND area_lote >= 10000 AND lado_corto >= 45 THEN 'plaza'
        WHEN cat = 'casa' AND area_lote >= 15000 AND lado_corto >= 50 THEN 'fraccionamiento' END;
    IF calle IS NOT NULL AND NOT ST_DWithin(calle, lote, CASE WHEN area_lote >= 10000 THEN 50 ELSE 30 END) THEN
        calle := NULL;
    END IF;
    IF cat = 'comercio' AND calle IS NOT NULL AND conjunto IS NULL THEN
        -- Mide desde el centro de cada arista real para evitar empates en las esquinas.
        SELECT s.geom INTO frente
          FROM ST_DumpSegments(ST_ExteriorRing(ST_ForcePolygonCCW(lote))) s
         WHERE ST_Length(s.geom) >= 1.4
         ORDER BY ST_Distance(calle, ST_LineInterpolatePoint(s.geom, 0.5)), ST_Length(s.geom) DESC, s.path LIMIT 1;
    END IF;
    IF frente IS NULL THEN
        SELECT a.arista INTO frente
          FROM generate_series(1, 4) i
         CROSS JOIN LATERAL (SELECT ST_MakeLine(ST_PointN(anillo, i), ST_PointN(anillo, i + 1)) AS arista) a
         ORDER BY CASE WHEN conjunto IS NOT NULL THEN ST_Distance(calle, a.arista)
                       ELSE ST_Distance(calle, ST_LineInterpolatePoint(a.arista, 0.5)) END,
                  CASE WHEN calle IS NULL AND (conjunto = 'plaza' OR (conjunto IS NOT NULL AND razon > 2.5))
                       THEN -ST_Length(a.arista) ELSE ST_Length(a.arista) END,
                  i LIMIT 1;
    END IF;

    origen := ST_StartPoint(frente);
    angulo := ST_Azimuth(origen, ST_EndPoint(frente)) - pi() / 2;
    lote := ST_Rotate(lote, angulo, origen);
    dx := ST_XMin(lote);
    dy := ST_YMin(lote);
    ancho := ST_XMax(lote) - dx;
    largo := ST_YMax(lote) - dy;
    IF ancho < 0.35 OR largo < 0.35 THEN
        RETURN;
    END IF;
    lote := ST_Translate(lote, -dx, -dy);
    centro := ancho / 2;
    IF conjunto IS NOT NULL THEN
        interior := ST_Buffer(lote, CASE WHEN conjunto = 'campus' THEN -6 ELSE -4 END, 'join=mitre');
        IF NOT ST_IsEmpty(interior) AND ST_Area(interior) >= 4000 THEN
            acceso := ST_ClosestPoint(ST_ExteriorRing(lote), ST_SetSRID(ST_MakePoint(centro, 0), 32615));
            RETURN QUERY SELECT t.nivel, t.parte, t.base, t.alto, t.material,
                                ST_Rotate(ST_Translate(t.geom, dx, dy), -angulo, origen)
              FROM cartografia.conjunto_3d(lote, interior, acceso, ancho, largo, conjunto, tono, z, ambos) t;
            IF FOUND THEN
                RETURN;
            END IF;
        END IF;
    END IF;
    IF cat = 'escuela' OR (cat = 'casa' AND z >= 18 AND ancho >= 5) THEN
        acceso := ST_ClosestPoint(ST_ExteriorRing(lote), ST_SetSRID(ST_MakePoint(centro, 0), 32615));
    END IF;
    IF cat = 'escuela' THEN
        RETURN QUERY
        WITH piezas AS MATERIALIZED (
            SELECT t.parte, t.base, t.alto, t.material, ST_Rotate(ST_Translate(t.geom, dx, dy), -angulo, origen) AS geom
              FROM cartografia.escuela_3d(lote, acceso, 3.2 * pisos, z) t
             WHERE NOT ST_IsEmpty(t.geom) AND ST_Area(t.geom) >= 0.02
        )
        SELECT n.nombre, p.* FROM piezas p
         CROSS JOIN LATERAL (
             SELECT 'alto'::text AS nombre WHERE z >= 18
             UNION ALL SELECT 'medio' WHERE (ambos OR z < 18) AND p.parte IN ('barda', 'pabellon', 'cubierta')
         ) n;
        RETURN;
    END IF;

    x0 := greatest(0.75, ancho * 0.10, centro - (CASE cat
        WHEN 'industria' THEN 46 WHEN 'publico' THEN 32 ELSE 24 END) / 2.0);
    x1 := ancho - x0;
    y0 := CASE cat
        WHEN 'casa' THEN 2.5 + tono / 6.0 WHEN 'comercio' THEN ST_Y(origen) - dy + 1.15
        WHEN 'industria' THEN least(16, largo * 0.24) WHEN 'publico' THEN least(12, largo * 0.24)
        ELSE least(6, largo * 0.16) END;
    y1 := least(largo - greatest(1.2, largo * 0.17), y0 + (CASE cat
        WHEN 'industria' THEN 66 WHEN 'publico' THEN 38 WHEN 'casa' THEN 22 ELSE 32 END));
    rect := cartografia.rectangulo_3d(x0, y0, x1, y1);
    es_rectangular := coalesce(ST_ContainsProperly(lote, rect), false);
    IF es_rectangular THEN
        cuerpo := rect;
    ELSE
        interior := ST_Buffer(lote, -0.45, 'join=mitre');
        cuerpo := cartografia.recorte_3d(rect, interior);
        IF cuerpo IS NULL OR ST_Area(cuerpo) < greatest(0.7, 0.2 * ST_Area(rect)) THEN
            interior := ST_Buffer(lote, -least(0.15, ancho / 8, largo / 8), 'join=mitre');
            cuerpo := cartografia.recorte_3d(rect, interior);
            IF cuerpo IS NULL OR ST_Area(cuerpo) < greatest(0.7, 0.2 * ST_Area(rect)) THEN
                cuerpo := cartografia.recorte_3d(ST_Expand(ST_PointOnSurface(interior), 2.2, 3.1), interior);
            END IF;
            compacto := true;
        END IF;
        IF cuerpo IS NULL OR ST_IsEmpty(cuerpo) OR ST_Area(cuerpo) < 0.5 THEN
            RETURN;
        END IF;
    END IF;

    h := cartografia.alto_cuerpo_3d(cat, pisos, tono);

    IF cat = 'comercio' THEN
        -- La diferencia con la huella desplazada cubre todo el frente hacia la calle,
        -- incluso si el lote recortó el cuerpo. Las piezas quedan fuera del muro y dentro del lote.
        toldo := cartografia.recorte_3d(ST_Difference(ST_Translate(cuerpo, 0, -0.9), cuerpo), lote);
        aparador := cartografia.recorte_3d(ST_Difference(ST_Translate(cuerpo, 0, -0.45), cuerpo), lote);
    ELSIF cat = 'casa' THEN
        -- El tramo recto mantiene la fachada pegada al cuerpo recortado.
        fy := ST_YMin(cuerpo);
        tramo := ST_MakeLine(ST_SetSRID(ST_MakePoint(ST_XMin(cuerpo), fy), 32615),
                             ST_SetSRID(ST_MakePoint(ST_XMax(cuerpo), fy), 32615));
        IF es_rectangular THEN
            fachada := tramo;
        ELSE
            SELECT d.geom INTO fachada FROM ST_Dump(ST_Intersection(cuerpo, tramo)) d
             WHERE ST_Length(d.geom) >= 1.4 ORDER BY ST_Length(d.geom) DESC, d.path LIMIT 1;
        END IF;
        f0 := ST_XMin(fachada);
        f1 := ST_XMax(fachada);
        fw := f1 - f0;
    END IF;

    IF cat = 'edificio' THEN
        torre := cartografia.recorte_3d(cartografia.rectangulo_3d(
            x0 + (x1 - x0) * 0.13, y0 + (y1 - y0) * 0.14,
            x1 - (x1 - x0) * 0.13, y1 - (y1 - y0) * 0.14), cuerpo);
        IF torre IS NULL OR ST_Area(torre) < 0.5 THEN
            torre := cuerpo;
        END IF;
    END IF;

    RETURN QUERY
    WITH detalles AS (
        SELECT d.nombre, d.b, d.a, d.m, cartografia.recorte_3d(
            cartografia.rectangulo_3d(d.x0, d.y0, d.x1, d.y1), d.limite) AS g
          FROM (VALUES
            ('casa', 'puerta', 0.0, 2.2, 'puerta', f0 + fw * 0.42, fy - 0.34, f1 - fw * 0.42, fy, lote),
            ('casa', 'cochera', 2.45, 2.72, 'lamina', x0, y0 - 1.9, least(x0 + 3.2, x1), y0,
                CASE WHEN tono = 1 AND NOT compacto THEN lote END),
            ('casa', 'techo_alto', h + 0.22, h + 0.55, 'lamina', x0 + 0.45, y0 + 0.45, x1 - 0.45, y1 - 0.45,
                CASE WHEN tono = 2 AND NOT compacto THEN cuerpo END),
            ('publico', 'portico', 3.05, 3.42, 'losa', centro - least(4, (x1-x0)/2), y0 - 2.0,
                centro + least(4, (x1-x0)/2), y0, CASE WHEN NOT compacto THEN lote END),
            ('publico', 'explanada', 0.0, 0.12, 'patio', x0, 0.65, x1, y0 - 2.1, CASE WHEN NOT compacto THEN lote END),
            ('industria', 'patio_maniobras', 0.0, 0.12, 'patio', x0, 0.65, x1, y0 - 0.3, CASE WHEN NOT compacto THEN lote END),
            ('edificio', 'maquinas', h + 0.42, h + 2.6, 'losa', centro - (x1-x0)*0.17, y0 + (y1-y0)*0.35,
                centro + (x1-x0)*0.17, y0 + (y1-y0)*0.65, CASE WHEN NOT compacto THEN torre END),
            ('obra', 'muro', 0.36, h, 'muro', x0, y1 - 0.25, x1, y1, CASE WHEN NOT compacto THEN cuerpo END)
          ) d(categoria, nombre, b, a, m, x0, y0, x1, y1, limite)
         WHERE d.categoria = cat AND d.limite IS NOT NULL AND (z >= 18 OR d.nombre IN ('puerta', 'techo_alto'))
    ), apoyos AS (
        SELECT s.nombre, s.b, s.a, s.m, ST_Collect(cartografia.recorte_3d(
            cartografia.rectangulo_3d(xx, yy, xx + s.lado, yy + s.lado), s.limite)) AS g
          FROM (VALUES
            ('casa', 'poste', 0.0, 2.45, 'muro', x0, least(x0 + 3.2, x1) - 0.2, y0 - 1.9, y0 - 1.9, 0.2,
                CASE WHEN tono = 1 AND x1 - x0 >= 0.65 THEN lote END),
            ('publico', 'columna', 0.0, 3.05, 'muro', centro - least(4, (x1-x0)/2), centro + least(4, (x1-x0)/2) - 0.38,
                y0 - 1.9, y0 - 1.9, 0.38, CASE WHEN x1 - x0 >= 1.4 THEN lote END),
            ('obra', 'columna', 0.36, h, 'muro', x0, x1 - 0.35, y0, y1 - 0.6, 0.35,
                CASE WHEN x1 - x0 >= 1.2 AND y1 - y0 >= 1.2 THEN cuerpo END)
          ) s(categoria, nombre, b, a, m, izq, der, frente, fondo, lado, limite)
         CROSS JOIN LATERAL (SELECT s.izq AS xx UNION SELECT s.der) xs
         CROSS JOIN LATERAL (SELECT s.frente AS yy UNION SELECT s.fondo) ys
         WHERE z >= 18 AND s.categoria = cat AND s.limite IS NOT NULL AND NOT compacto
         GROUP BY s.nombre, s.b, s.a, s.m
    ), ventanas AS (
        SELECT cartografia.recorte_3d(ST_Collect(
            cartografia.rectangulo_3d(f0 + fw * 0.1, fy - 0.28, f0 + fw * 0.34, fy),
            cartografia.rectangulo_3d(f1 - fw * 0.34, fy - 0.28, f1 - fw * 0.1, fy)), lote) AS g
         WHERE cat = 'casa' AND fachada IS NOT NULL
    ), piezas AS (
        SELECT CASE cat WHEN 'edificio' THEN 'podio' WHEN 'industria' THEN 'nave'
                        WHEN 'obra' THEN 'plataforma' ELSE 'cuerpo' END AS nombre,
               0.0::double precision AS b, CASE WHEN cat = 'obra' AND NOT compacto THEN 0.36
                    WHEN cat = 'edificio' THEN 3.1 ELSE h END AS a,
               CASE WHEN cat = 'obra' THEN 'losa' ELSE 'muro' END AS m, cuerpo AS g
        UNION ALL
        SELECT 'torre', f.base, f.alto, f.material, torre
          FROM cartografia.fachada_3d(3.1, 3.1, pisos - 1, pisos > 3) f WHERE cat = 'edificio'
        UNION ALL SELECT 'pretil', h, h + 0.42, 'losa', torre WHERE cat = 'edificio'
        UNION ALL
        SELECT CASE WHEN cat = 'publico' THEN 'cornisa' ELSE 'cubierta' END, h,
               h + CASE WHEN cat = 'industria' THEN 0.44 ELSE 0.22 END,
               CASE WHEN cat = 'industria' OR (cat = 'casa' AND tono = 2) THEN 'lamina' ELSE 'losa' END, cuerpo
          WHERE cat IN ('casa', 'comercio', 'publico', 'industria')
        UNION ALL
        SELECT 'pretil', h + 0.22, h + 0.53, 'losa', ST_Difference(cuerpo, ST_Buffer(cuerpo, -0.19, 'join=mitre'))
         WHERE cat = 'casa' AND tono <> 2
        UNION ALL
        SELECT 'tinaco', h + 0.22, h + 1.28, 'tinaco', ST_Buffer(p.g, 0.55, 'quad_segs=2')
          FROM (SELECT ST_SetSRID(ST_MakePoint(centro, y0 + (y1-y0)*0.73), 32615) AS g) p
         WHERE cat = 'casa' AND tono <> 2 AND NOT compacto AND ST_Contains(cuerpo, p.g)
           AND ST_Distance(ST_Boundary(cuerpo), p.g) > 0.8
        UNION ALL
        SELECT 'barda', 0.0, 1.8, 'barda',
               ST_Difference(cartografia.barda_3d(lote, acceso, 0.2, least(3.2, ancho * 0.55)), cuerpo)
         WHERE cat = 'casa' AND acceso IS NOT NULL
        UNION ALL
        SELECT 'ventana', i * 3 + 0.94, i * 3 + 2.2, 'vidrio', v.g
          FROM ventanas v CROSS JOIN generate_series(0, CASE WHEN z >= 18 THEN pisos - 1 ELSE 0 END) i
        UNION ALL SELECT 'aparador', 0.0, 3.0, 'aparador', aparador WHERE cat = 'comercio'
        UNION ALL SELECT 'toldo', 3.0, 3.24, 'toldo', toldo WHERE cat = 'comercio'
        UNION ALL SELECT 'letrero', 3.24, h, 'letrero', aparador WHERE cat = 'comercio'
        UNION ALL SELECT d.nombre, d.b, d.a, d.m, d.g FROM detalles d
        UNION ALL SELECT s.nombre, s.b, s.a, s.m, s.g FROM apoyos s
    ), ubicadas AS MATERIALIZED (
        SELECT t.nombre, t.b, t.a, t.m,
               ST_Rotate(ST_Translate(ST_CollectionExtract(t.g, 3), dx, dy), -angulo, origen) AS g
          FROM piezas t
         WHERE t.a > t.b AND t.g IS NOT NULL AND NOT ST_IsEmpty(t.g) AND ST_Area(t.g) >= 0.02
    )
    SELECT 'alto', t.nombre, t.b, t.a, t.m, t.g FROM ubicadas t WHERE z >= 18
    UNION ALL
    SELECT 'medio', CASE t.nombre WHEN 'nave' THEN 'cuerpo' WHEN 'plataforma' THEN 'cuerpo'
                                  WHEN 'cornisa' THEN 'cubierta' ELSE t.nombre END,
           t.b, CASE WHEN t.nombre = 'plataforma' THEN h
                     WHEN cat = 'industria' AND t.nombre = 'cubierta' THEN h + 0.22 ELSE t.a END, t.m, t.g
      FROM ubicadas t WHERE (ambos OR z < 18) AND (
           t.nombre IN ('cuerpo', 'podio', 'torre', 'cubierta', 'pretil', 'tinaco', 'techo_alto',
                        'puerta', 'aparador', 'toldo', 'letrero', 'nave', 'plataforma', 'cornisa')
           OR (t.nombre = 'ventana' AND t.b < 3));
END;
$$;

CREATE OR REPLACE FUNCTION cartografia.partes_3d_utm(
    g geometry, z integer, cat text, pisos smallint, tono smallint, calle geometry
)
RETURNS TABLE (parte text, base double precision, alto double precision, material text, geom geometry)
LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT p.parte, p.base, p.alto, p.material, p.geom
      FROM cartografia.partes_3d_niveles_utm(g, z, cat, pisos, tono, calle, false) p;
$$;

CREATE OR REPLACE FUNCTION cartografia.partes_3d(p cartografia.predio, z integer DEFAULT 18)
RETURNS TABLE (parte text, base double precision, alto double precision, material text, variante smallint, geom geometry)
LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT t.parte, t.base, t.alto, t.material, v.variante, ST_Transform(t.geom, 4326)
      FROM cartografia.volumen_3d(p) v
      LEFT JOIN cartografia.tramo_calle c ON c.tramo_id = p.tramo_frente_id
     CROSS JOIN LATERAL cartografia.partes_3d_utm(p.geom, z, v.categoria, v.niveles, v.variante,
                                                 ST_Transform(c.geom, 32615)) t;
$$;

CREATE TABLE IF NOT EXISTS cartografia.pieza_3d (
    predio_id bigint NOT NULL REFERENCES cartografia.predio (predio_id) ON DELETE CASCADE,
    nivel text NOT NULL CHECK (nivel IN ('medio', 'alto')),
    parte text NOT NULL,
    base double precision NOT NULL,
    alto double precision NOT NULL CHECK (alto > base),
    material text NOT NULL,
    variante smallint NOT NULL,
    geom geometry(Geometry, 3857) NOT NULL
);

DROP POLICY IF EXISTS pieza_3d_visible ON cartografia.pieza_3d;
ALTER TABLE cartografia.pieza_3d DISABLE ROW LEVEL SECURITY;
REVOKE ALL ON cartografia.pieza_3d FROM PUBLIC, catastro_app;

CREATE OR REPLACE VIEW cartografia.v_predios_cache_3d
WITH (security_invoker = true) AS
    SELECT predio_id, geom FROM cartografia.predio WHERE estado <> 'baja' AND geom IS NOT NULL;

-- La vista exterior aporta el permiso de lectura de la caché. La interior
-- conserva la RLS del invocador y el lateral lee piezas solo después del lote.
CREATE OR REPLACE VIEW cartografia.v_piezas_visibles_3d
WITH (security_barrier = true) AS
    SELECT p.predio_id, c.nivel, c.parte, c.base, c.alto, c.material, c.variante, c.geom, p.geom AS lote
      FROM cartografia.v_predios_cache_3d p
     CROSS JOIN LATERAL (
        SELECT c.nivel, c.parte, c.base, c.alto, c.material, c.variante, c.geom
          FROM cartografia.pieza_3d c WHERE c.predio_id = p.predio_id OFFSET 0
     ) c;

REVOKE ALL ON cartografia.v_predios_cache_3d, cartografia.v_piezas_visibles_3d FROM PUBLIC;
GRANT SELECT ON cartografia.v_piezas_visibles_3d TO catastro_app;

CREATE OR REPLACE FUNCTION cartografia.leer_piezas_3d(sobre geometry, ids bigint[])
RETURNS SETOF cartografia.pieza_3d
LANGUAGE sql STABLE STRICT SECURITY INVOKER PARALLEL SAFE
SET search_path = pg_catalog, public, pg_temp AS $$
    SELECT v.predio_id, v.nivel, v.parte, v.base, v.alto, v.material, v.variante, v.geom
      FROM cartografia.v_piezas_visibles_3d v
     WHERE v.predio_id = ANY(ids) AND v.lote && ST_Transform(sobre, 4326)
       -- Plano también indica que el predio está cacheado, aunque su cuerpo
       -- quede fuera del borde de esta tesela.
       AND (v.parte = 'plano' OR v.geom && sobre);
$$;

REVOKE EXECUTE ON FUNCTION cartografia.leer_piezas_3d(geometry, bigint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION cartografia.leer_piezas_3d(geometry, bigint[]) TO catastro_app;

CREATE OR REPLACE FUNCTION cartografia.candidato_cache_3d(p cartografia.predio)
RETURNS boolean LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $$
    SELECT CASE
        WHEN p.geom IS NULL OR p.estado = 'baja' OR p.estado_fisico = 'baldio'
          OR (p.estado_fisico IS NULL AND p.tipo_predio = 'rural') THEN false
        -- Las plazas y los fraccionamientos superan este umbral geométrico.
        WHEN p.superficie_m2 > 5000 OR p.superficie_calc_m2 > 5000 THEN true
        WHEN p.superficie_m2 >= 1000 AND (p.tipo_registro <> 'privado' OR p.uso = 'habitacional')
            THEN (SELECT v.categoria = 'escuela' FROM cartografia.volumen_3d(p) v)
        ELSE false
    END;
$$;

-- La clasificación y el modelo se calculan una sola vez para ambos niveles.
CREATE OR REPLACE FUNCTION cartografia.piezas_cache_3d(p cartografia.predio)
RETURNS SETOF cartografia.pieza_3d LANGUAGE sql STABLE PARALLEL SAFE
SET jit = off AS $$
    WITH clasificado AS MATERIALIZED (
        SELECT v.*
          FROM cartografia.volumen_3d(p) v
         WHERE p.estado <> 'baja' AND NOT ST_IsEmpty(p.geom)
    ), lote AS MATERIALIZED (
        SELECT p AS predio, v.*, ST_Transform(p.geom, 3857) AS plano
          FROM clasificado v
         WHERE v.categoria <> 'baldio'
           AND (v.categoria = 'escuela' OR p.superficie_m2 > 5000 OR p.superficie_calc_m2 > 5000)
    )
    SELECT (l.predio).predio_id, t.nivel, t.parte, t.base, t.alto, t.material, l.variante,
           CASE WHEN s.geom IS NOT NULL AND ST_CoveredBy(s.geom, l.plano) THEN s.geom ELSE g.geom END
      FROM lote l LEFT JOIN cartografia.tramo_calle c ON c.tramo_id = (l.predio).tramo_frente_id
     CROSS JOIN LATERAL cartografia.partes_3d_niveles_utm((l.predio).geom, 18, l.categoria, l.niveles, l.variante,
                                                         ST_Transform(c.geom, 32615), true) t
     CROSS JOIN LATERAL (SELECT ST_Transform(t.geom, 3857) AS geom OFFSET 0) g
     CROSS JOIN LATERAL (SELECT CASE WHEN t.nivel = 'medio' AND ST_NPoints(g.geom) > 12
                                    THEN ST_SimplifyPreserveTopology(g.geom, 0.075) END AS geom OFFSET 0) s
    UNION ALL
    SELECT (l.predio).predio_id, 'medio', 'plano', 0.0::double precision,
           CASE WHEN l.categoria = 'escuela' AND (l.predio).superficie_m2 >= 15000 THEN 14.0
                WHEN l.categoria = 'comercio' AND (l.predio).superficie_m2 >= 10000 THEN 8.8
                ELSE cartografia.alto_cuerpo_3d(l.categoria, l.niveles, l.variante) END,
           CASE WHEN l.categoria = 'obra' THEN 'losa' ELSE 'muro' END, l.variante,
           CASE WHEN h.geom IS NULL OR ST_IsEmpty(h.geom) THEN l.plano ELSE h.geom END
      FROM lote l
     CROSS JOIN LATERAL (
        SELECT CASE WHEN (l.predio).superficie_calc_m2 >= 4000
                    THEN cartografia.huella_cuerpo_3d((l.predio).geom, 17)
                    ELSE ST_Buffer(l.plano, -0.75, 'join=mitre') END AS geom OFFSET 0
     ) h;
$$;

CREATE OR REPLACE FUNCTION cartografia.refrescar_piezas_3d(p cartografia.predio)
RETURNS void LANGUAGE plpgsql VOLATILE SET search_path = pg_catalog, public AS $$
BEGIN
    DELETE FROM cartografia.pieza_3d c WHERE c.predio_id = p.predio_id;
    INSERT INTO cartografia.pieza_3d SELECT c.* FROM cartografia.piezas_cache_3d(p) c;
END;
$$;

CREATE OR REPLACE FUNCTION cartografia.fn_predio_piezas_3d()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    cachear boolean := cartografia.candidato_cache_3d(NEW);
BEGIN
    IF TG_OP = 'UPDATE' THEN
        IF ROW(NEW.geom, NEW.uso, NEW.superficie_m2, NEW.superficie_calc_m2, NEW.estado_fisico,
               NEW.tipo_predio, NEW.tipo_registro, NEW.tramo_frente_id, NEW.uuid_publico, NEW.estado = 'baja')
           IS NOT DISTINCT FROM
           ROW(OLD.geom, OLD.uso, OLD.superficie_m2, OLD.superficie_calc_m2, OLD.estado_fisico,
               OLD.tipo_predio, OLD.tipo_registro, OLD.tramo_frente_id, OLD.uuid_publico, OLD.estado = 'baja')
           OR (NOT cachear AND NOT cartografia.candidato_cache_3d(OLD)) THEN
            RETURN NULL;
        END IF;
    ELSIF NOT cachear THEN
        RETURN NULL;
    END IF;
    -- Espera cambios concurrentes del tramo antes de leer su geometría.
    IF cachear AND NEW.tramo_frente_id IS NOT NULL THEN
        PERFORM 1 FROM cartografia.tramo_calle c WHERE c.tramo_id = NEW.tramo_frente_id FOR SHARE;
    END IF;
    PERFORM cartografia.refrescar_piezas_3d(NEW);
    RETURN NULL;
END;
$$;

CREATE OR REPLACE FUNCTION cartografia.fn_tramo_piezas_3d()
RETURNS trigger LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, public AS $$
DECLARE
    p cartografia.predio;
BEGIN
    FOR p IN SELECT v.* FROM cartografia.predio v
              WHERE v.tramo_frente_id = NEW.tramo_id AND v.geom IS NOT NULL AND v.estado <> 'baja'
                AND cartografia.candidato_cache_3d(v)
              ORDER BY v.predio_id FOR NO KEY UPDATE
    LOOP
        PERFORM cartografia.refrescar_piezas_3d(p);
    END LOOP;
    RETURN NULL;
END;
$$;

REVOKE EXECUTE ON FUNCTION cartografia.piezas_cache_3d(cartografia.predio),
    cartografia.refrescar_piezas_3d(cartografia.predio), cartografia.fn_predio_piezas_3d(),
    cartografia.fn_tramo_piezas_3d() FROM PUBLIC;

DROP TRIGGER IF EXISTS tramo_piezas_3d_au ON cartografia.tramo_calle;
CREATE TRIGGER tramo_piezas_3d_au AFTER UPDATE OF geom ON cartografia.tramo_calle
    FOR EACH ROW WHEN (OLD.geom IS DISTINCT FROM NEW.geom)
    EXECUTE FUNCTION cartografia.fn_tramo_piezas_3d();

DROP TRIGGER IF EXISTS predio_piezas_3d_aiu ON cartografia.predio;
CREATE TRIGGER predio_piezas_3d_aiu
    AFTER INSERT OR UPDATE OF geom, uso, superficie_m2, superficie_calc_m2, estado_fisico,
                               tipo_predio, tipo_registro, tramo_frente_id, uuid_publico, estado ON cartografia.predio
    FOR EACH ROW EXECUTE FUNCTION cartografia.fn_predio_piezas_3d();

-- Carga inicial de la caché (también sirve para recargarla).
DROP INDEX IF EXISTS cartografia.pieza_3d_geom_gix;
TRUNCATE cartografia.pieza_3d;
WITH candidatos AS MATERIALIZED (
    SELECT p AS predio FROM cartografia.predio p
     WHERE p.geom IS NOT NULL AND p.estado <> 'baja' AND p.estado_fisico IS DISTINCT FROM 'baldio'
       AND (p.superficie_m2 > 5000 OR p.superficie_calc_m2 > 5000 OR
            (p.superficie_m2 >= 1000 AND (p.tipo_registro <> 'privado' OR p.uso = 'habitacional')))
)
INSERT INTO cartografia.pieza_3d (predio_id, nivel, parte, base, alto, material, variante, geom)
SELECT c.* FROM candidatos p CROSS JOIN LATERAL cartografia.piezas_cache_3d(p.predio) c;

CREATE INDEX IF NOT EXISTS pieza_3d_predio_nivel_ix ON cartografia.pieza_3d (predio_id, nivel);
CREATE INDEX IF NOT EXISTS predio_tramo_frente_3d_ix ON cartografia.predio (tramo_frente_id)
    WHERE geom IS NOT NULL AND estado <> 'baja';
ANALYZE cartografia.pieza_3d;

CREATE OR REPLACE FUNCTION cartografia.mvt_predios(z integer, x integer, y integer, fondo text)
RETURNS bytea LANGUAGE sql STABLE SECURITY INVOKER PARALLEL SAFE
SET jit = off AS $$
    WITH limites AS MATERIALIZED (
        SELECT ST_TileEnvelope(z, x, y) AS env, s.consulta,
               ST_Transform(s.consulta, 4326) AS sobre_4326,
               CASE WHEN z < 15 THEN 512 WHEN z = 15 THEN 1024 ELSE 4096 END AS extension,
               fondo IS DISTINCT FROM 'plano' AS incluir_partes,
               fondo IS DISTINCT FROM 'satelital' AS incluir_cuerpos,
               -- Satelital de lejos usa la capa de piezas para verse igual que de cerca.
               (fondo = 'satelital' AND z < 16) AS lejos
          FROM (SELECT ST_TileEnvelope(z, x, y, margin => 1.0 / 64) AS consulta) s
    ), visibles AS MATERIALIZED (
        SELECT p.predio_id, p.uuid_publico::text AS id, p.clave_catastral, p.uso, p.estado,
               p.estado_fisico, p.tipo_predio, p.tipo_registro, p.superficie_m2, p.superficie_calc_m2,
               p.geom, p.tramo_frente_id
          FROM limites l
         CROSS JOIN LATERAL (
            SELECT p.* FROM cartografia.predio p
             WHERE z >= 13 AND p.estado <> 'baja' AND p.geom && l.sobre_4326
               AND (z >= 15 OR (p.superficie_calc_m2 >= CASE z WHEN 13 THEN 400 ELSE 175 END
                   AND p.estado_fisico IS DISTINCT FROM 'baldio'
                   AND (p.estado_fisico IS NOT NULL OR p.tipo_predio <> 'rural')))
             ORDER BY CASE WHEN z < 16 THEN p.superficie_calc_m2 END DESC NULLS LAST,
                      CASE WHEN z < 16 THEN p.predio_id END
             LIMIT CASE z WHEN 13 THEN 3000 WHEN 14 THEN 2000 WHEN 15 THEN 750 END
         ) p
    ), recortados AS MATERIALIZED (
        SELECT p.*, ST_AsMVTGeom(ST_Transform(
                   CASE WHEN z < 17 AND ST_NPoints(p.geom) > 5
                        THEN ST_SimplifyPreserveTopology(p.geom, CASE z WHEN 13 THEN 0.00004 WHEN 14 THEN 0.00003
                                                                       WHEN 15 THEN 0.00002 ELSE 0.000005 END)
                        ELSE p.geom END, 3857), l.env, l.extension, l.extension / 64, true) AS mvt
          FROM visibles p CROSS JOIN limites l
    ), modelos AS MATERIALIZED (
        SELECT p.*, v.categoria, v.niveles, v.variante,
               (z >= 17 OR v.categoria IN ('escuela', 'comercio', 'edificio') OR
                   (v.categoria = 'casa' AND p.superficie_calc_m2 >= 90)) AS detalle
          FROM recortados p
         CROSS JOIN LATERAL cartografia.clasificacion_3d(p.estado_fisico, p.tipo_predio, p.uso, p.tipo_registro,
                           p.superficie_m2, abs(hashtext(p.id)::bigint)) v
         WHERE ST_Dimension(p.mvt) = 2 AND NOT ST_IsEmpty(p.mvt)
    ), predios AS (
        SELECT v.mvt AS geom, v.id, v.clave_catastral, v.uso::text AS uso, v.estado::text AS estado,
               v.categoria, v.niveles, v.variante FROM modelos v
    ), cache AS MATERIALIZED (
        SELECT c.* FROM limites l
         CROSS JOIN LATERAL cartografia.leer_piezas_3d(l.consulta, (
            SELECT array_agg(v.predio_id) FROM modelos v
             WHERE (z >= 16 OR l.lejos) AND v.categoria <> 'baldio'
               AND (v.categoria = 'escuela' OR v.superficie_m2 > 5000 OR v.superficie_calc_m2 > 5000)
         )) c
         -- Los conjuntos precalculados pesan poco: se mandan completos en todo zoom para que no cambien al acercarse.
         WHERE c.parte = 'plano' OR (l.incluir_partes AND c.nivel = 'alto')
    ), planos_cache AS MATERIALIZED (
        SELECT predio_id, geom, alto FROM cache WHERE parte = 'plano'
    ), sin_cache AS (
        SELECT v.* FROM modelos v CROSS JOIN limites l
         WHERE l.incluir_partes AND z >= 16 AND v.detalle AND v.categoria <> 'baldio'
           AND NOT EXISTS (SELECT 1 FROM planos_cache c WHERE c.predio_id = v.predio_id)
    ), faltantes AS MATERIALIZED (
        SELECT v.* FROM sin_cache v WHERE z >= 18
        UNION ALL
        (SELECT v.* FROM sin_cache v WHERE z BETWEEN 16 AND 17
         -- Limita el trabajo en vivo en los zooms de barrio y prioriza hitos.
         ORDER BY (v.categoria IN ('escuela', 'comercio', 'edificio')) DESC,
                  v.superficie_calc_m2 DESC NULLS LAST, v.predio_id
         LIMIT CASE z WHEN 16 THEN 96 ELSE 128 END)
    ), calles AS MATERIALIZED (
        SELECT c.tramo_id, ST_Transform(c.geom, 32615) AS geom
          FROM (SELECT DISTINCT tramo_frente_id FROM faltantes WHERE tramo_frente_id IS NOT NULL) f
          JOIN cartografia.tramo_calle c ON c.tramo_id = f.tramo_frente_id
    ), cuerpos AS MATERIALIZED (
        SELECT CASE WHEN ST_Dimension(r.geom) = 2 AND NOT ST_IsEmpty(r.geom) THEN r.geom ELSE v.mvt END AS geom,
               v.id, v.categoria, v.variante, v.detalle,
               coalesce(c.alto, CASE WHEN v.categoria = 'escuela' AND v.superficie_m2 >= 15000 THEN 14.0
                    WHEN v.categoria = 'comercio' AND v.superficie_m2 >= 10000 THEN 8.8
                    ELSE cartografia.alto_cuerpo_3d(v.categoria, v.niveles, v.variante) END) AS alto
          FROM modelos v CROSS JOIN limites l
          LEFT JOIN planos_cache c ON c.predio_id = v.predio_id
         CROSS JOIN LATERAL (
            SELECT ST_AsMVTGeom(coalesce(c.geom, CASE WHEN z >= 16 THEN
                CASE WHEN v.superficie_calc_m2 >= 4000 THEN cartografia.huella_cuerpo_3d(v.geom, 17)
                     ELSE ST_Buffer(ST_Transform(v.geom, 3857), -0.75, 'join=mitre') END
                -- De lejos la casa ocupa su lote menos el retiro, como al acercarse.
                WHEN l.lejos THEN ST_Buffer(ST_Transform(v.geom, 3857), -2.0, 'join=mitre')
                END), l.env, l.extension, l.extension / 64, true) AS geom OFFSET 0
         ) r
         WHERE v.categoria <> 'baldio'
           AND (l.incluir_cuerpos OR l.lejos OR (z = 16 AND v.detalle IS NOT TRUE))
           AND NOT (l.lejos AND c.predio_id IS NOT NULL)
    ), plano AS (
        SELECT c.geom, c.id, c.categoria, 0 AS base, c.alto FROM cuerpos c
    ), partes AS (
        SELECT c.geom, c.id, c.categoria, 'cuerpo' AS parte, 0.0::double precision AS base, c.alto,
               CASE WHEN c.categoria = 'obra' THEN 'losa' ELSE 'muro' END AS material, c.variante
          FROM cuerpos c CROSS JOIN limites l WHERE l.lejos OR (z = 16 AND c.detalle IS NOT TRUE)
        UNION ALL
        SELECT v.mvt, v.id, v.categoria, 'cuerpo', 0.0::double precision,
               cartografia.alto_cuerpo_3d(v.categoria, v.niveles, v.variante),
               CASE WHEN v.categoria = 'obra' THEN 'losa' ELSE 'muro' END, v.variante
          FROM modelos v CROSS JOIN limites l
         WHERE l.incluir_partes AND z BETWEEN 16 AND 17 AND v.detalle AND v.categoria <> 'baldio'
           AND NOT EXISTS (SELECT 1 FROM planos_cache c WHERE c.predio_id = v.predio_id)
           AND NOT EXISTS (SELECT 1 FROM faltantes f WHERE f.predio_id = v.predio_id)
        UNION ALL
        SELECT ST_AsMVTGeom(t.geom, l.env, l.extension, l.extension / 64, true) AS geom,
               v.id, v.categoria, t.parte, t.base, t.alto, t.material, t.variante
          FROM cache t JOIN modelos v ON v.predio_id = t.predio_id CROSS JOIN limites l
         WHERE (l.lejos OR (z >= 16 AND v.detalle)) AND v.categoria <> 'baldio' AND t.parte <> 'plano'
        UNION ALL
        SELECT ST_AsMVTGeom(CASE WHEN z < 18 AND ST_NPoints(g.geom) > 12
                                  THEN ST_SimplifyPreserveTopology(g.geom, 0.075) ELSE g.geom END,
                            l.env, l.extension, l.extension / 64, true) AS geom,
               f.id, f.categoria, t.parte, t.base, t.alto, t.material, f.variante
          FROM faltantes f CROSS JOIN limites l
          LEFT JOIN calles c ON c.tramo_id = f.tramo_frente_id
         CROSS JOIN LATERAL cartografia.partes_3d_utm(f.geom, CASE WHEN z < 18 THEN 17 ELSE 18 END,
                                                      f.categoria, f.niveles, f.variante, c.geom) t
         CROSS JOIN LATERAL (SELECT ST_Transform(t.geom, 3857) AS geom OFFSET 0) g
    )
    SELECT CASE WHEN l.incluir_cuerpos THEN coalesce((SELECT ST_AsMVT(p, 'cuerpos', l.extension, 'geom') FROM plano p), ''::bytea)
                ELSE ''::bytea END
        || CASE WHEN z >= 15 THEN coalesce((SELECT ST_AsMVT(p, 'predios', l.extension, 'geom') FROM predios p), ''::bytea)
                ELSE ''::bytea END
        || CASE WHEN l.incluir_partes AND (z >= 16 OR l.lejos)
                THEN coalesce((SELECT ST_AsMVT(p, 'partes', l.extension, 'geom') FROM partes p), ''::bytea)
                ELSE ''::bytea END
      FROM limites l;
$$;

CREATE OR REPLACE FUNCTION cartografia.mvt_predios(z integer, x integer, y integer)
RETURNS bytea LANGUAGE sql STABLE SECURITY INVOKER PARALLEL SAFE AS $$
    SELECT cartografia.mvt_predios(z, x, y, NULL::text);
$$;

-- Retira las firmas sustituidas por esta migración.
DROP FUNCTION IF EXISTS cartografia.partes_3d(cartografia.predio);
DROP FUNCTION IF EXISTS cartografia.conjunto_3d(geometry, geometry, geometry, double precision, double precision, text, smallint, integer);
