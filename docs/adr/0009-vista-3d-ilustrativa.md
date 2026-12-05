# ADR-0009 · Vista 3D ilustrativa del mapa

**Estado:** aceptada · 3 dic 2026 (Pako). Cambia RF-MAP-01, que decía «sin 3D».

## Contexto

El mapa se ve plano aunque se incline la cámara, y desde la ficha no se distingue un terreno baldío de una casa, un comercio o un edificio. Pako propuso levantar cada predio en 3D, como en Google Maps, para que la ciudad se lea de un vistazo al inclinarla. El padrón ficticio solo trae construcciones de 1 o 2 niveles, así que las alturas reales saldrían casi todas iguales.

## Decisión

- **Solo al inclinar.** Visto desde arriba (inclinación de 20° o menos) el mapa sigue plano. Al inclinarlo se prende la capa 3D; un botón «3D» inclina y regresa la cámara.
- **El volumen sale del polígono del predio** y solo se le da una altura. No se modelan techos ni construcciones dentro del lote.
- **Categoría** por predio, calculada en la base (`cartografia.volumen_3d`): baldío, casa, edificio, comercio, industria, bien público y obra, a partir del estado físico, el uso, el tipo de registro y la superficie.
- **Altura ilustrativa e inventada por categoría**, fija por predio: sale de un hash de su UUID, así que dos casas pegadas tienen niveles distintos y cada predio se ve igual en cada visita. El baldío queda plano. No es un dato catastral: no se guarda ni se muestra en la ficha.
- **Plano:** bloques de color por categoría con variantes. **Satelital:** la fachada piso por piso (muro del color de la variante, franja de vidrio y losa), hecha con geometría y no con textura: MapLibre escala el patrón de las paredes con el zoom de cada tesela y, con la cámara inclinada, cada tesela trae el suyo, así que las ventanas cambiaban de tamaño al acercar. Cada categoría se reconoce por su fachada: casa con ventana chica y techo de teja, edificio casi todo vidrio con remate oscuro, comercio con aparador en planta baja, toldo y letrero del color del negocio, bien público con ventanas altas; escuela con barda en la orilla del lote y salones sueltos adentro (patios entre filas), calculados en la base (`cartografia.partes_3d`, capa `partes` de la tesela); industria y obra con muro corrido.
- **Dónde:** «Mis predios» y el visor municipal. Las teselas y el GeoJSON de los predios llevan `categoria`, `niveles` y `variante`.

## Consecuencias

- La altura puede no coincidir con las construcciones de la ficha; la ERS (RF-MAP-07) y la interfaz lo dicen.
- Más trabajo de GPU al inclinar en el visor; desde arriba no cambia nada.
- Si un día hay alturas reales (niveles por construcción), solo cambia `cartografia.volumen_3d`.
