// Recibo oficial de pago (RF-PAG-06). Datos en `sys.inputs` (ver infra/pdf.rs).
#import sys: inputs
#import "comun.typ": encabezado, pie, guinda, gris, tinta, dato, bloque-verificacion

#set document(title: "Recibo oficial " + inputs.folio, author: "H. Ayuntamiento de Coatzacoalcos")
#set page(paper: "us-letter", margin: (top: 3.4cm, bottom: 2.6cm, x: 2cm), header: encabezado("Recibo oficial de pago"), footer: pie, background: place(center + horizon, rotate(-35deg, text(46pt, fill: rgb(155, 34, 71, 14), weight: "bold")[PROTOTIPO · SIN VALIDEZ])))
#set text(font: "Noto Sans", size: 10pt, fill: tinta, lang: "es")

#grid(
  columns: (1fr, auto),
  gutter: 1em,
  [
    #text(font: "Patria", size: 20pt, fill: guinda)[Recibo #inputs.folio]
    #v(-0.4em)
    #text(fill: gris)[Pagado el #inputs.fecha]
  ],
  align(right + horizon, box(stroke: 1pt + guinda, inset: 8pt, radius: 4pt)[
    #text(size: 8pt, fill: gris)[Total pagado] \
    #text(size: 18pt, weight: "bold", fill: guinda)[#inputs.total]
  ]),
)

#v(1em)
#grid(
  columns: (1fr, 1fr),
  row-gutter: 0.9em,
  column-gutter: 2em,
  dato("Contribuyente", inputs.contribuyente),
  dato("Trámite", inputs.tramite),
  dato("Clave catastral", inputs.clave),
  dato("Ubicación", inputs.ubicacion),
)

#v(1.2em)
#table(
  columns: (1fr, auto),
  stroke: (x, y) => if y == 0 { none } else { (top: 0.5pt + rgb("#DDDDDD")) },
  fill: (x, y) => if y == 0 { guinda },
  inset: (x: 8pt, y: 6pt),
  align: (x, y) => if x == 1 { right } else { left },
  table.header(text(fill: white, weight: "bold")[Concepto], text(fill: white, weight: "bold")[Importe]),
  ..inputs.conceptos.map(c => (c.descripcion, c.monto)).flatten(),
  table.cell(stroke: (top: 1pt + guinda))[*Total*],
  table.cell(stroke: (top: 1pt + guinda))[*#inputs.total*],
)

#v(1em)
#grid(
  columns: (1fr, 1fr),
  row-gutter: 0.9em,
  column-gutter: 2em,
  dato("Forma de pago", inputs.metodo),
  dato("Operación Openpay", inputs.openpay_id),
  dato("Autorización", inputs.autorizacion),
  dato("Orden de pago", inputs.orden),
)

#v(1fr)
#bloque-verificacion(inputs)
