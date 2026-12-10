// Orden de pago (RF-PAG-01), formato de docs/prototipo/DocOrdenPago.dc.html.
// No es comprobante: no se firma ni se guarda; se genera al pedirla.
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, seccion, pie, mono, guinda, linea, gris, concepto-desglosado
#let sin_cuenta = d.at("sin_cuenta", default: false)

#show: documento.with(titulo: "Orden de pago " + d.folio)

#encabezado("ORDEN DE PAGO", "FOLIO " + d.folio, d.ejercicio)

#block(width: 100%, stroke: 0.75pt + linea, inset: (left: 13pt, right: 10pt, y: 10pt), grid(
  columns: (147pt, 1fr, auto),
  row-gutter: 9pt,
  grid.cell(colspan: 2, dato("Línea de captura", text(size: 11pt, weight: "bold", fill: guinda, mono(d.linea)))),
  grid.cell(rowspan: 3, block(stroke: 0.75pt + linea, inset: 4pt)[
    #if not sin_cuenta [
      #image(d.qr, format: "svg", width: 70pt)
      #v(-4pt)
      #align(center, text(size: 5.6pt, fill: gris)[Pagar en línea])
    ] else [Orden de ventanilla]
  ]),
  dato("Fecha de emisión", d.emision), dato("Pagar antes de", d.limite),
  grid.cell(colspan: 2, dato("Trámite", mono(d.tramite))),
))

#seccion("Contribuyente", grid(
  columns: (207pt, 1fr),
  row-gutter: 7pt,
  dato("Nombre completo", d.contribuyente), dato("CURP", mono(d.curp)),
  grid.cell(colspan: 2, dato("Clave catastral del predio", mono(d.clave))),
))

#seccion("Conceptos de la orden", table(
  columns: (1fr, auto),
  align: (left, right),
  inset: (x: 6pt, y: 4pt),
  stroke: (bottom: 0.5pt + linea),
  table.header([*Concepto*], [*Importe (MXN)*]),
  ..d.conceptos.map(c => (concepto-desglosado(c), mono(c.importe))).flatten(),
))

#seccion("Información de pago", grid(
  columns: (207pt, 1fr),
  row-gutter: 7pt,
  dato("Monto a pagar", text(size: 10pt, weight: "bold", fill: guinda, d.total + " MXN")),
  dato("Pagar en", if sin_cuenta { "Tiendas de la red Paynet o por transferencia SPEI" } else { "Tiendas de la red Paynet, por transferencia SPEI o con tarjeta en línea" }),
  dato("Referencia para pago en tienda (Paynet)", mono(d.paynet)),
  dato("CLABE para transferencia (SPEI)", mono(d.clabe)),
  grid.cell(colspan: 2, dato("Importante", [
    El pago se refleja en minutos por SPEI y de 24 a 72 horas en tienda.
    #if sin_cuenta [Al confirmarse, solicita al Gestor tu recibo oficial.] else [Al confirmarse recibirás tu recibo oficial por correo.]
    Después de la fecha límite esta orden expira y deberás generar una nueva.
  ])),
))

#v(12pt)
#block(width: 100%, stroke: (paint: linea, thickness: 0.75pt, dash: "dashed"), inset: (x: 15pt, top: 8pt, bottom: 10pt))[
  #align(center, text(weight: "bold", fill: guinda)[USO EXCLUSIVO DE CAJA])
  #v(30pt)
  #grid(
    columns: (1fr, 1fr),
    column-gutter: 30pt,
    ..("Sello de caja", "Firma de recepción").map(t => align(center)[
      #line(length: 100%, stroke: 0.75pt + rgb("#9A9A9A"))
      #v(-2pt)
      *#t*
    ]),
  )
]

#pie[Esta orden no es un comprobante de pago. El comprobante es el recibo oficial que se emite al confirmarse el pago.]
