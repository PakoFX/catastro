// Reportes de adeudo, recaudación y trámites (RF-EST-03).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, seccion, pie, guinda, linea, gris

#show: documento.with(titulo: d.titulo)
#set page(flipped: true, margin: (x: 45pt, top: 40pt, bottom: 60pt))

#encabezado(upper(d.titulo), "GENERADO " + d.fecha, d.ejercicio)
#align(center, text(fill: gris, d.subtitulo))
#v(6pt)

#let mosaico(etiqueta, valor) = block(width: 100%, stroke: 0.75pt + linea, inset: 8pt)[
  #text(size: 14pt, weight: "bold", fill: guinda, valor) \ #etiqueta
]
#grid(
  columns: (1fr,) * d.indicadores.len(),
  column-gutter: 8pt,
  ..d.indicadores.map(((etiqueta, valor)) => mosaico(etiqueta, valor)),
)

#seccion("Desglose", table(
  columns: (1fr,) * d.columnas.len(),
  stroke: none,
  inset: (x: 2pt, y: 3pt),
  table.header(..d.columnas.map(c => text(weight: "bold", c))),
  ..d.filas.flatten(),
  table.hline(stroke: 0.75pt + linea),
  ..d.total.map(c => text(weight: "bold", c)),
), aire: 6pt)

#pie[Fuente: Sistema de Catastro Municipal de Coatzacoalcos.]
