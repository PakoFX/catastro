# Colonias reales de Coatzacoalcos (datos de origen)

Origen de las colonias reales del mapa (#495). `Catastro.Datagen` los lleva dentro del binario y `ColoniasReales.cs` los carga en `make datos`:

- **Con polígono de OSM:** la colonia es ese contorno, recortado al municipio, y lleva su nombre. Si dos se enciman, el más chico se queda el área común. No se cargan los que no tienen manzanas (afueras u otro municipio, como Ixhuatlán del Sureste).
- **Lo demás:** las manzanas se agrupan por zona, unas 35 por grupo, y cada grupo toma un nombre y un CP reales de SEPOMEX. Primero cuentan los puntos de OSM de la mancha urbana; después, el asentamiento cuyo CP está ubicado más cerca. Su dibujo es aproximado.
- **Limpieza de SEPOMEX:** se quitan los repetidos con el mismo nombre y CP y los tipos que no son colonias (Zona industrial, Equipamiento, Ejido, Ranchería). Los nombres se comparan sin acentos ni prefijos como «Lic.» o «Coatzacoalcos».
- **Crédito:** el mapa muestra «Colonias: © colaboradores de OpenStreetMap (ODbL) y SEPOMEX».

| Archivo | Qué trae | Fuente |
| --- | --- | --- |
| `osm_poligonos.geojson` | 36 polígonos con nombre (`place=neighbourhood/village`, `landuse=residential`), EPSG:4326 | OpenStreetMap, extracto de Geofabrik `mexico-latest.osm.pbf` (10 dic 2026), recortado a la caja -94.56,18.02 / -94.28,18.22 |
| `osm_puntos.geojson` | 31 puntos con nombre (`place=suburb/neighbourhood/hamlet/village`), sobre todo congregaciones de las afueras | Igual que arriba |
| `sepomex.csv` | 163 asentamientos con tipo y código postal, sin geometría | Espejos públicos del catálogo de SEPOMEX (columna `fuente`); no se cotejó con el catálogo oficial |

## Lo que hay que saber

- **Cobertura parcial:** OSM solo tiene contorno de unas 30 colonias de la ciudad (Centro, Puerto México, Petrolera, Las Américas, Adolfo López Mateos, Lázaro Cárdenas, Manuel Ávila Camacho, Playa Sol, Puerto Esmeralda…). El resto de la mancha urbana no tiene polígono en ninguna fuente abierta.
- **La caja de recorte toca otros municipios:** hay que descartar lo que caiga fuera del límite municipal (por ejemplo, Ixhuatlán del Sureste).
- **INEGI no sirve aquí:** la «Delimitación de Colonias y otros Asentamientos Humanos 2025» de Veracruz solo trae 10 municipios (Xalapa, Veracruz, Boca del Río, Tuxpan…); Coatzacoalcos no está.
- **`sepomex.csv` necesita limpieza:** un duplicado («Santa María», 96536, como Colonia y como Fraccionamiento) y tipos que no son colonias (Zona industrial, Equipamiento, Ejido, Ranchería).
- **Licencia:** los datos de OSM son ODbL; donde se muestren hay que poner «© colaboradores de OpenStreetMap».
