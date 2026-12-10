# ADR-0009 · Vista 3D ilustrativa del mapa

**Estado:** aceptada el 3 dic 2026. Geometría y caché actualizadas el 6 dic 2026 para RF-MAP-07.

## Contexto

El relieve del mapa ayuda a reconocer el uso de los lotes. El padrón ficticio tiene pocas alturas distintas. El modelo anterior levantaba el polígono completo y disponía los salones escolares en una cuadrícula sin relación con el frente del lote.

## Decisión

- La cámara activa el volumen por encima de 20°. El botón «3D» inclina la cámara y permite volver a la vista desde arriba.
- `cartografia.volumen_3d` obtiene la categoría del estado físico, uso, tipo de registro y superficie. El UUID fija los niveles y la variante. Las medidas son ilustrativas.
- `cartografia.partes_3d` usa en UTM 15N el polígono mayor y su envolvente orientada. Toma el frente del tramo asociado si está a 30 m o menos, o a 50 m o menos en lotes de 10 000 m² geométricos o más. Para el comercio individual, elige la arista real más próxima al tramo. Si falta un tramo próximo, la plaza y los conjuntos de proporción mayor a 2.5 toman un lado largo. Los demás toman un lado corto. En lotes angostos o con quiebres se prueba un retiro menor y un cuerpo compacto cuando cabe.
- Las casas tienen patio trasero, pretil o cubierta escalonada y variantes con cochera y tinaco. Los edificios tienen podio, torre y cuarto de máquinas. Los comercios tienen vidrio claro en todo el frente de la planta baja, un toldo de hasta 0.9 m de vuelo a 3 m de altura y una franja de color encima. La industria tiene patio de maniobras y nave con cubierta de lámina. Los bienes públicos tienen explanada y pórtico. La obra tiene plataforma, muros y columnas. El baldío queda plano.
- Las escuelas tienen una barda de 0.3 m sobre el perímetro real, con una apertura de unos 5 m en la cara hacia la calle. Los pabellones de 7.5 m por 18 a 30 m se distribuyen con un retiro de 4 m y separación entre filas. En el mayor espacio libre que admite una cancha se coloca una de 15 por 26 m, con patio y pasillo techado hacia un pabellón cuando caben.
- La clasificación escolar de los lotes de registro no privado usa el intervalo de 1 000 a 50 000 m² registrados. Los predios construidos de uso indefinido con más de 50 000 m² registrados comparten la categoría visual escuela y admiten campus. Se aplican primero las reglas de baldío y obra. El acomodo depende del área geométrica y del lado corto del marco UTM. Campus y fraccionamiento requieren 15 000 m² y lados cortos de 55 y 50 m, respectivamente. La plaza comercial requiere 10 000 m² y 45 m. Las geometrías menores llevan el acomodo individual o escolar.
- Las rejillas siguen el marco orientado y se limitan al lote real, con retiro de 6 m en campus y 4 m en plazas y fraccionamientos. Con menos de 4 000 m² útiles se usa el modelo estándar. Si el interior tiene área suficiente pero la forma impide distribuir edificios, se intenta un cuerpo compacto. Se agrupan huellas por parte, base, altura y material. Cuando el detalle se arma en vivo (sin caché), el tope es de 16 filas por conjunto en z16 y z17, con fragmentos de al menos 8 m², y 40 filas desde z18, con fragmentos de al menos 2 m²; los conjuntos precalculados en `cartografia.pieza_3d` se mandan completos (nivel `alto`, hasta 40 filas) en todo zoom. Se priorizan los edificios y cubiertas.
- El campus usa una cuadrícula con paso de al menos 44 m y hasta 28 celdas por eje. Las celdas y las aulas se recortan contra el interior útil del polígono real. La rejilla admite celdas parciales cuando cabe una huella de al menos 225 m² en alguna de sus dos orientaciones. Se reservan celdas para rectoría, biblioteca, estacionamiento, explanadas y canchas. El escenario de 158 543 m² espera de 6 a 11 edificios de aulas. Se cuentan sus huellas aunque varias estén en una sola fila MVT. La plaza acomoda una o dos tiendas ancla, hasta 10 locales en hileras paralelas a la calle con alas en lotes compactos, una plaza peatonal y un estacionamiento con pasillos marcados. El fraccionamiento distribuye hasta 24 bloques de casas o torres de condominio en manzanas con calles interiores y un parque común.
- Ambos visores muestran la capa `cuerpos` desde z13 al inclinar la cámara. Plano la conserva al acercarse y Satelital pasa a `partes` en z16. Los conjuntos precalculados en `cartografia.pieza_3d` se sirven completos (nivel `alto`) en todo zoom. Para lo que se arma en vivo (sin caché), en z16 el nivel `medio` incluye franjas de vidrio y pretil en torres, piezas de escuelas y comercios y, en casas de al menos 90 m² geométricos, la fachada principal de planta baja, pretil y tinaco donde caben; los demás tipos individuales y las casas menores admiten el nivel `medio` a partir de z17, y en z18 se añaden detalles de plantas superiores y superficies auxiliares. RLS filtra ambos fondos. La capa `predios` sigue desde z15 y «Mis predios» conserva su selección por GeoJSON.

## Caché y tamaño de tesela

- `cartografia.pieza_3d` guarda las piezas en EPSG:3857 y usa el índice B-tree de `(predio_id, nivel)` para leerlas y regenerarlas por lote. Se precalculan las escuelas y campus, las plazas, los fraccionamientos y los demás predios modelables con área registrada o geométrica mayor a 5 000 m². Las plazas y fraccionamientos ya superan ese umbral geométrico. Se excluyen los baldíos y las bajas. Aplicar el porcentaje de lotes mayores a 5 000 m² del GeoJSON de referencia (18 de 1 264) a un padrón de 190 000 da un orden de 2 700 lotes. La proporción del padrón del supervisor y el aporte de las escuelas pequeñas quedan por medir.
- El armado clasifica el lote y prepara su marco, el frente y los recortes una vez. El cuerpo de Plano se guarda una vez con retiro de 0.75 m o huella compacta desde 4 000 m². En la lectura de teselas (`cartografia.mvt_predios`), los conjuntos precalculados (`cartografia.pieza_3d`) se envían siempre en nivel `alto` (completos) en todo zoom; el tope de detalle (96 lotes en z16, 128 en z17) y la simplificación aplican solo a lo que se arma en vivo (sin caché).
  - **Nota (2026-12-09, #271):** `cartografia.pieza_3d` todavía guarda filas de nivel `medio` (generadas al repartir huellas entre `medio` y `alto`, con simplificación de 0.075 m en Web Mercator para piezas de más de 12 vértices) que `cartografia.mvt_predios` no usa; su limpieza queda pendiente para un cambio futuro.
- Las celdas del campus se materializan una vez. `&&` y `ST_Intersects` descartan recortes vacíos y las huellas contenidas pasan directas a la salida. Se prueban primero las celdas más cercanas y las aulas que caben completas. Si faltan aulas se recorre el resto en el mismo orden. La búsqueda de tres aulas en escuelas pequeñas termina con la primera combinación compatible. Para la cancha se prueban ambas orientaciones en el centro, luego se ordenan coordenadas por distancia y se construyen huellas hasta encontrar una que cabe. La generación de caché y teselas desactiva JIT durante cada llamada.
- `mvt_predios` se ejecuta como invocador y materializa los predios que deja pasar la RLS dentro de la envolvente. Llama una vez a `leer_piezas_3d` con la envolvente y los identificadores candidatos. La función también se ejecuta como invocador, fija `search_path` y concede `EXECUTE` a `catastro_app`. La vista exterior tiene barrera de seguridad y aporta el permiso del dueño sobre `pieza_3d`. Su vista interior `security_invoker` aplica la RLS de `cartografia.predio` al rol que llamó. Cruza los identificadores solicitados con esos predios antes de buscar sus piezas por índice. Pasar un ID ajeno directamente a la función o consultar la vista exterior devuelve únicamente filas de predios visibles. `catastro_app` carece de permisos sobre la tabla de caché, que ya no usa RLS propia.
- La fila `plano` permite detectar una caché completa aunque su huella quede fuera del borde de la tesela. La tesela clasifica los lotes recortados. El detalle en vivo se limita a 96 lotes por tesela en z16 y 128 en z17, con prioridad para escuelas, comercios y edificios y luego por área geométrica. Los demás lotes modelables reciben un cuerpo en la capa `partes`. Los conjuntos cacheados conservan sus piezas y desde z18 se genera todo el detalle visible. Los tramos se proyectan una vez por tramo compartido entre los lotes que requieren detalle en vivo. La respuesta HTTP conserva su caché privada.
- El trigger del predio actualiza sus piezas en la misma transacción cuando cambia un dato del modelo, incluida la entrada o salida del conjunto cacheado. Al cambiar la geometría de un tramo, su trigger busca por `tramo_frente_id` y regenera únicamente los predios cacheables que lo usan como frente. Las piezas dependen de ese tramo porque orienta el acceso y las construcciones. Las ediciones que conservan la geometría del tramo y los lotes comunes omiten ese trabajo. `aud_predio` registra las ediciones al origen. La tabla derivada se omite de la bitácora para evitar una entrada por pieza.
- En z13, z14 y z15 se conserva la huella barata con tolerancias de 0.00004°, 0.00003° y 0.00002° y topes de 3 000, 2 000 y 750 lotes por área, respectivamente. Los mínimos geométricos son de 400 m² en z13 y 175 m² en z14. En z15 el tope prioriza áreas sin aplicar un mínimo. El extent es 512 en z13-z14, 1024 en z15 y 4096 desde z16. El margen es de 1/64. En z15 ambas capas comparten la huella recortada.

## Consecuencias

- La caché parcial anterior tomó unos cuatro minutos de migración para 193 lotes; con las canchas resueltas al primer acomodo válido y sin JIT, la carga de esos lotes toma unos 4 s.
- Medido con el Director en una pantalla de 15 teselas del centro: en Satelital el máximo por tesela es de 0.50 s en z13-z15, 0.61 s en z16, 0.70 s en z17 y 0.49 s en z18, con hasta 323 KB por tesela; en Plano, 0.37 s y 284 KB. Las piezas de los conjuntos precalculados se mandan completas en todo zoom para que no cambien al acercarse.

## Verificación local

Los comandos de esta sección se ejecutan en Git Bash desde el worktree del supervisor. Cronometra la migración con `time dotnet run --no-build --project backend/src/Catastro.Api -- migrar` sobre una copia local con los mismos datos y en 0052. Para recargar la 0053 en una base que ya la tiene, usa `time psql_mapa -1 -f - < db/migrations/0053_modelos_3d.sql` tras cargar la función del bloque de abajo. La recarga sustituye la caché y toma bloqueos de escritura sobre predios y tramos.

Ejecuta `psql_mapa -f - < tests/medir-pantalla.sql` para medir 15 teselas alrededor del centro por zoom. Ajusta el rango a z13–z18 y repite con cada fondo. Informa bytes sin compresión, tiempo máximo y suma por zoom. Usa `\timing on` antes del `INSERT INTO cartografia.pieza_3d` de la carga inicial para medir ese paso. El siguiente bloque mide teselas individuales con alcance DIR, incluida la tesela densa `16/15569/29408`. Cada `EXPLAIN` ejecuta la función completa y la consulta anterior mide el tamaño. En el visor, inclina la cámara y comprueba los cuerpos en z13–z15 y las fachadas desde z16.

```bash
psql_mapa() {
  docker exec -i catastro-local-postgis-1 sh -c 'psql -X -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "${POSTGRES_DB:-catastro}" "$@"' psql "$@"
}

psql_mapa <<'SQL'
\timing on
BEGIN;
SET LOCAL ROLE catastro_app;
SELECT set_config('app.rol', 'DIR', true);
SELECT format('SELECT %s AS z, %s AS x, %s AS y, length(cartografia.mvt_predios(%s, %s, %s, %L)) AS bytes',
              z, x, y, z, x, y, CASE WHEN z < 16 THEN 'plano' ELSE 'satelital' END),
       format('EXPLAIN (ANALYZE, BUFFERS) SELECT cartografia.mvt_predios(%s, %s, %s, %L)',
              z, x, y, CASE WHEN z < 16 THEN 'plano' ELSE 'satelital' END)
  FROM (VALUES (13, 1946, 3676), (14, 3893, 7352), (15, 7787, 14704),
               (16, 15569, 29408), (16, 15575, 29408), (17, 31151, 58817)) teselas(z, x, y) ORDER BY z, x, y
\gexec
ROLLBACK;
SQL
```

Como dueño de la base local, cuenta los candidatos y mide ambos niveles sobre los mismos diez lotes de la referencia si tienes sus identificadores. La consulta trae diez candidatos reproducibles si se ejecuta tal cual. Divide el tiempo de ejecución entre los lotes procesados y mide también la recarga completa. Después de la recarga, la última consulta informa el espacio real, incluidos índices y TOAST.

```sql
SELECT count(*) AS predios, count(*) FILTER (WHERE cartografia.candidato_cache_3d(p)) AS candidatos
  FROM cartografia.predio p;

EXPLAIN (ANALYZE, BUFFERS)
WITH muestra AS MATERIALIZED (
    SELECT p AS predio FROM cartografia.predio p
     WHERE cartografia.candidato_cache_3d(p)
     ORDER BY hashint8(p.predio_id), p.predio_id LIMIT 10
)
SELECT count(DISTINCT c.predio_id) AS predios, count(*) AS piezas,
       sum(pg_column_size(c.geom)) AS bytes_geometria
  FROM muestra m CROSS JOIN LATERAL cartografia.piezas_cache_3d(m.predio) c;

SELECT pg_size_pretty(pg_total_relation_size('cartografia.pieza_3d')) AS cache_con_indices;
```

Para medir el lote de 158 543 m², se elige el predio de uso indefinido cuya área geométrica más se aproxima. Comprueba el identificador y las dos superficies que devuelve. Se ejecuta un plan por zoom para la tesela que contiene un punto del predio y se desglosan las piezas en z16 y z18.

```bash
psql_mapa <<'SQL'
BEGIN;
SET LOCAL ROLE catastro_app;
SELECT set_config('app.rol', 'DIR', true);
SELECT predio_id, superficie_m2
  FROM cartografia.predio WHERE uso = 'indefinido' AND superficie_m2 > 50000 AND estado <> 'baja' AND geom IS NOT NULL
 ORDER BY abs(superficie_calc_m2 - 158543) NULLS LAST, predio_id LIMIT 1
\gset lote_
SELECT :lote_predio_id AS predio_id, :lote_superficie_m2 AS superficie_m2;
WITH punto AS (
    SELECT ST_Transform(ST_PointOnSurface(geom), 3857) AS g
      FROM cartografia.predio WHERE predio_id = :lote_predio_id
), mundo AS (
    SELECT ST_TileEnvelope(0, 0, 0) AS g
), teselas AS (
    SELECT z, floor((ST_X(p.g) - ST_XMin(m.g)) * (1 << z) / (ST_XMax(m.g) - ST_XMin(m.g)))::int AS x,
              floor((ST_YMax(m.g) - ST_Y(p.g)) * (1 << z) / (ST_YMax(m.g) - ST_YMin(m.g)))::int AS y
      FROM punto p CROSS JOIN mundo m CROSS JOIN (VALUES (13), (14), (15), (16)) zooms(z)
)
SELECT format('EXPLAIN (ANALYZE, BUFFERS) SELECT cartografia.mvt_predios(%s, %s, %s)', z, x, y)
  FROM teselas ORDER BY z
\gexec
SELECT round(ST_Area(ST_Transform(geom, 32615))::numeric, 2) AS m2_geometricos
  FROM cartografia.predio WHERE predio_id = :lote_predio_id;
SELECT format('EXPLAIN (ANALYZE, BUFFERS) SELECT t.* FROM cartografia.predio p CROSS JOIN LATERAL cartografia.partes_3d(p, %s) t WHERE p.predio_id = %s',
              z, :lote_predio_id)
  FROM (VALUES (16), (18)) zooms(z) ORDER BY z
\gexec
SELECT z, t.parte, count(*) AS piezas
  FROM cartografia.predio p CROSS JOIN (VALUES (16), (18)) zooms(z)
 CROSS JOIN LATERAL cartografia.partes_3d(p, z) t WHERE p.predio_id = :lote_predio_id
 GROUP BY z, t.parte ORDER BY z, t.parte;
ROLLBACK;
SQL
```

Las pruebas esperan de 6 a 11 huellas de aulas en z16–z18 y de 24 a 40 filas en z18 para el campus sintético de 158 543 m². En z18, la plaza sintética de 497 882 m² espera de 32 a 40 filas. La forma y el frente del predio real determinan cuántas piezas caben.

```bash
psql_mapa <<'SQL'
WITH original AS (
    SELECT p FROM cartografia.predio p WHERE p.predio_id = 154524
), muestras(nombre, predio) AS (
    SELECT '154524', p FROM original
    UNION ALL
    SELECT 'rectangular', jsonb_populate_record(p, jsonb_build_object('tramo_frente_id', NULL, 'geom',
        ST_AsEWKT(ST_Multi(ST_Transform(ST_MakeEnvelope(331000, 2001000, 331050, 2001060, 32615), 4326)))))
      FROM original
)
SELECT m.nombre, t.parte, count(*) AS piezas, round(sum(ST_Area(ST_Transform(t.geom, 32615)))::numeric, 2) AS m2
  FROM muestras m CROSS JOIN LATERAL cartografia.partes_3d(m.predio, 18) t
 GROUP BY m.nombre, t.parte ORDER BY m.nombre, t.parte;
SQL
```

```bash
make test
cd apps/web
./node_modules/.bin/playwright test
./node_modules/.bin/vite --port 5175 --strictPort
```

Con la API local en el puerto 8080 y Vite en el 5175, abre una segunda terminal en `apps/web` para guardar las capturas. Inicia sesión con la cuenta de prueba y recorre la casa 092, el comercio 016 y la escuela 154524 en ambos fondos. Inclina con «Vista 3D» y guarda cada vista en z17 y z19. Escribe en la terminal el nombre de cada captura, por ejemplo `escuela-satelital-z19`. Una línea vacía termina la sesión.

```bash
mkdir -p test-results/rf-map-07
node --input-type=module -e '
import { chromium } from "playwright";
import { createInterface } from "node:readline/promises";
const terminal = createInterface({ input: process.stdin, output: process.stdout });
const navegador = await chromium.launch({ headless: false });
try {
  const pagina = await navegador.newPage({ viewport: { width: 1440, height: 1000 } });
  await pagina.goto("http://localhost:5175/ingreso");
  for (;;) {
    const nombre = (await terminal.question("Nombre de la captura (Enter para salir): ")).trim();
    if (!nombre) break;
    if (!/^[a-z0-9-]+$/.test(nombre)) continue;
    await pagina.screenshot({ path: "test-results/rf-map-07/" + nombre + ".png" });
  }
} finally {
  terminal.close();
  await navegador.close();
}'
```
