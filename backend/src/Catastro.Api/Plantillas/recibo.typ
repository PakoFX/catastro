// Recibo oficial de pago (RF-PAG-06), formato de docs/prototipo/DocRecibo.dc.html.
// Datos en `sys.inputs` (ver infra/pdf.rs).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, seccion, qr, pie, mono, guinda, linea, concepto-desglosado, resumen-cobro

#show: documento.with(titulo: "Recibo oficial " + d.folio)

#encabezado("RECIBO OFICIAL DE PAGO", "FOLIO " + d.folio, d.ejercicio)

#block(width: 100%, stroke: 0.75pt + linea, inset: (left: 13pt, right: 10pt, y: 10pt), grid(
  columns: (147pt, 1fr, auto),
  row-gutter: 9pt,
  dato("Folio", mono(d.folio)), dato("Tipo de recibo", "Derechos catastrales"),
  grid.cell(rowspan: 4, qr(d)),
  dato("Fecha y hora de pago", d.fecha), dato("Trámite", mono(d.tramite)),
  dato("Importe pagado", text(size: 10pt, weight: "bold", fill: guinda, d.total)), dato("Estado", d.estado),
  grid.cell(colspan: 2, dato("Clave catastral", mono(d.clave))),
))

#seccion("Contribuyente", grid(
  columns: (207pt, 1fr),
  row-gutter: 7pt,
  dato("Nombre completo", d.contribuyente), dato("CURP", mono(d.curp)),
  grid.cell(colspan: 2, dato("Domicilio", d.domicilio)),
))

#seccion("Conceptos", {
  table(
    columns: (1fr, 110pt, auto),
    stroke: none,
    align: (left, left, right),
    inset: (x: 0pt, y: 4pt),
    table.header([*Concepto*], [*Clave de tarifa*], [*Importe*]),
    ..d.conceptos.map(c => (concepto-desglosado(c), mono(c.clave), mono(c.importe))).flatten(),
    table.hline(stroke: 0.75pt + linea),
    ..resumen-cobro(d).map(((etiqueta, valor)) => (table.cell(colspan: 2, etiqueta), valor)).flatten(),
  )
  dato("Importe con letra", d.con_letra)
}, partible: true)

#seccion("Forma de pago", grid(
  columns: (207pt, 1fr),
  row-gutter: 7pt,
  dato("Forma de pago (catálogo SAT)", d.forma_pago), dato("Procesado por", "Openpay (ambiente sandbox)"),
  dato("Número de operación", mono(d.operacion)), dato("Autorización", mono(d.autorizacion)),
  grid.cell(colspan: 2, dato("Observaciones", d.observaciones)),
))

#v(12pt)
#block(width: 100%, stroke: (paint: linea, thickness: 0.75pt, dash: "dashed"), inset: (x: 15pt, top: 8pt, bottom: 10pt))[
  #align(center, text(weight: "bold", fill: guinda)[USO EXCLUSIVO DE TESORERÍA Y CATASTRO])
  #v(4pt)
  #grid(
    columns: (1fr, 1fr),
    column-gutter: 30pt,
    // La firma electrónica Ed25519 ocupa el lugar de la autógrafa.
    align(center + bottom)[
      #text(size: 6.5pt, fill: guinda)[Firmado electrónicamente · Ed25519 · llave #mono(d.kid)]
      #v(2pt)
      #line(length: 100%, stroke: 0.75pt + rgb("#9A9A9A"))
      #v(-2pt)
      *Firma y sello de la Dirección de Catastro*
    ],
    align(center + bottom)[
      #v(30pt)
      #line(length: 100%, stroke: 0.75pt + rgb("#9A9A9A"))
      #v(-2pt)
      *Cancelación · Autoridad y motivo*
    ],
  )
]

#pie[Este recibo es válido con la firma y el sello de la Dirección de Catastro. Su cancelación solo procede con justificación registrada en la bitácora. Verifique su autenticidad en #d.url_verificacion]
