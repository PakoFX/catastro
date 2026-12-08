# Cartografía de INEGI

Fuente: INEGI, Marco Geoestadístico 2025 (https://www.inegi.org.mx/inegi/terminos.html).

- `crudo/*.geojson`: el Marco Geoestadístico tal como lo publica INEGI, convertido con `make inegi` (solo se reproyecta a WGS 84 y se dejan los campos que usa el generador).
- `*.geojson` (los que incrusta `Catastro.Datagen`): los mismos datos **movidos** con `make ajustar` (`ajustar.sql`) para que cuadren con la imagen satelital, usando como referencia las calles de OpenStreetMap de `../osm/`. Los atributos no cambian; solo las coordenadas, de 0 a ~23 m.

**Estos archivos ajustados no son datos oficiales de INEGI ni tienen su respaldo.** Al estar ajustados con OpenStreetMap, se distribuyen bajo la Open Database License (ODbL) 1.0, © OpenStreetMap contributors: https://www.openstreetmap.org/copyright. El método completo de la alteración está en `ajustar.sql`.
