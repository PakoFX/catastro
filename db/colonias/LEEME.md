# Colonias reales de Coatzacoalcos (datos de origen)

`colonias.geojson` trae las 205 colonias del municipio, cada una con su polígono (EPSG:4326), nombre, tipo de asentamiento, código postal y fuente. `Catastro.Datagen` lo lleva dentro del binario y `ColoniasReales.cs` lo carga en `make datos`: recorta cada colonia al municipio y asigna cada manzana a la colonia que la contiene (la que queda fuera, por el ajuste a las calles, va a la más cercana).

| Fuente | Colonias | Qué aporta |
| --- | --- | --- |
| INE, Base Geográfica Digital de Veracruz, capa `COLONIA` (corte de febrero de 2021, municipio 41 del INE) | 195 | Contorno, nombre, tipo y CP. Cubre el 96 % de las manzanas del Marco Geoestadístico 2025. |
| INEGI, Directorio Estadístico Nacional de Unidades Económicas (nombre del asentamiento de cada negocio) + manzanas del Marco Geoestadístico 2025 | 6 | Orillas sin polígono del INE: Complejo Morelos, Mundo Nuevo, Andrés Manuel López Obrador… El contorno es el de sus manzanas. |
| INEGI, localidades del Marco Geoestadístico 2025 | 4 | Congregaciones de las afueras (Allende, La Cangrejera, La Guadalupana). |

Así cubren las 5 463 manzanas sin traslaparse.

## Cómo se armó

1. **INE:** la capa `COLONIA` del archivo `30veracruz.zip` (espejo de datos abiertos en datamx.io; cartografia.ine.mx no respondía), de UTM 14N a EPSG:4326 y recortada al municipio. Si dos colonias se enciman, la más chica se queda el área común.
2. **Huecos:** las manzanas que el INE no cubre toman la colonia de DENUE o la localidad de INEGI que las contiene, sin el área que ya es del INE. Si se llama igual que una colonia del INE vecina (a 50 m o menos), se le suma a esa.
3. **Una colonia por nombre:** las piezas con el mismo nombre que se tocan (o, como «Del Panteón», con el mismo CP) se unen. Quedan con el mismo nombre las que están separadas y tienen otro CP, como «Ejidal».
4. **Nombres:** si el nombre coincide con el catálogo de SEPOMEX de Coatzacoalcos se toma su escritura (con acentos); si no, el del INE en mayúsculas y minúsculas. El catálogo solo se consultó: no se guarda en el repo porque su licencia no permite redistribuirlo.

## Lo que hay que saber

- **Es de 2021:** faltan colonias más nuevas que SEPOMEX sí tiene (El Peñón, Playeros, Las Islas, Sotavento, Rincón Grande…). Cuando cartografia.ine.mx vuelva a responder, el corte más reciente se procesa igual.
- **El INE tiene más que SEPOMEX:** 205 contra los 158 asentamientos del catálogo postal. El INE divide colonias por sección electoral (Benito Juárez Norte y Sur, Rancho Alegre I y II…) y trae unidades habitacionales que SEPOMEX junta.
- **No es oficial del Ayuntamiento:** son delimitaciones del INE para fines electorales. Sirven para ubicar predios, no para resolver límites en disputa.
- **Crédito:** el mapa muestra «Colonias: INE e INEGI».
