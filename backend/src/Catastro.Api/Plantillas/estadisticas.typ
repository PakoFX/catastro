// Reporte de servicios (RF-EST-03), con el estilo de los documentos emitidos.
// Horizontal: la tabla lleva los nueve servicios.
#import sys: inputs as d
#import "comun.typ": documento, encabezado, seccion, pie, mono, guinda, linea, gris

#show: documento.with(titulo: "Servicios por colonia")
#set page(flipped: true, margin: (x: 45pt, top: 40pt, bottom: 60pt))

#encabezado("SERVICIOS POR COLONIA", "GENERADO " + d.fecha, d.ejercicio)
#align(center, text(fill: gris)[Porcentaje de predios activos con cada servicio · #d.filtro])
#v(6pt)

#let mosaico(valor, etiqueta) = block(width: 100%, stroke: 0.75pt + linea, inset: 8pt)[
  #text(size: 14pt, weight: "bold", fill: guinda, valor) \ #etiqueta
]
#grid(
  columns: (1fr,) * 4,
  column-gutter: 8pt,
  mosaico(d.predios, "Predios activos"),
  mosaico(d.total.at(0) + " %", "Con " + lower(d.servicios.at(0))),
  mosaico(d.total.at(3) + " %", "Con " + lower(d.servicios.at(3))),
  mosaico(d.calles_bajo, "Calles con menos de " + d.umbral + " servicios"),
)

#seccion("Cobertura por colonia (%)", table(
  columns: (1fr, 40pt) + (44pt,) * d.servicios.len(),
  stroke: none,
  inset: (x: 2pt, y: 3pt),
  align: (x, _) => if x == 0 { left } else { right },
  table.header([*Colonia*], [*Predios*], ..d.servicios.map(s => text(size: 6.5pt, weight: "bold", s))),
  ..d.colonias.map(c => (c.colonia, mono(c.predios), ..c.porcentajes.map(mono))).flatten(),
  table.hline(stroke: 0.75pt + linea),
  [*Municipio*], mono(d.predios), ..d.total.map(p => text(weight: "bold", mono(p))),
), aire: 6pt)

#seccion("Calles con menos servicios", table(
  columns: (20pt, 1fr, 1fr, 90pt),
  stroke: none,
  inset: (x: 2pt, y: 3pt),
  table.header([*\#*], [*Calle*], [*Colonia*], [*Servicios disponibles*]),
  ..d.calles.enumerate().map(((i, c)) => (str(i + 1), c.calle, c.colonia, c.servicios + " de " + d.total_servicios)).flatten(),
), aire: 6pt)

#pie[Fuente: padrón catastral y servicios por tramo de calle. Una calle «tiene» un servicio si lo tiene la mayoría de sus predios.]
