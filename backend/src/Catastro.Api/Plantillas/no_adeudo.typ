// Constancia de no adeudo (RF-TRA-02), formato de docs/prototipo/DocNoAdeudo.dc.html.
// Datos en `sys.inputs` (ver dominio/tramites/emision.rs).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, seccion, qr, pie, mono, firmas, guinda, linea

#show: documento.with(titulo: "Constancia de no adeudo " + d.folio)

#encabezado("CONSTANCIA DE NO ADEUDO", "FOLIO " + d.folio, d.ejercicio)

#block(width: 100%, stroke: 0.75pt + linea, inset: (left: 13pt, right: 10pt, y: 10pt), grid(
  columns: (147pt, 1fr, auto),
  row-gutter: 9pt,
  dato("Folio", mono(d.folio)), dato("Clave catastral", mono(d.clave)),
  grid.cell(rowspan: 3, qr(d)),
  dato("Fecha de emisión", d.fecha), dato("Vigente hasta", d.vigente_hasta),
  dato("Trámite", mono(d.tramite)), dato("Recibo que la ampara", mono(d.recibo)),
))

#seccion("Datos del titular y del predio", grid(
  columns: (207pt, 1fr),
  row-gutter: 7pt,
  dato("Nombre completo", d.titular), dato("CURP", mono(d.curp)),
  grid.cell(colspan: 2, dato("Ubicación del predio", d.domicilio)),
  dato("Tipo de registro", d.tipo_registro), dato("Superficie", d.superficie),
))

#seccion("Hace constar", par(justify: true, d.hace_constar))

#seccion("Periodos verificados", table(
  columns: (1fr, 1fr, 1fr, 1fr, 1fr),
  stroke: none,
  inset: (x: 0pt, y: 3pt),
  table.header([*Ejercicio*], [*Bimestres*], [*Importe*], [*Pagado*], [*Saldo*]),
  ..d.periodos.map(p => (p.ejercicio, p.bimestres, mono(p.importe), mono(p.pagado), mono(p.saldo))).flatten(),
))

#firmas("USO EXCLUSIVO DE LA DIRECCIÓN", d.lugar_fecha, d.kid, "Sello de la Dirección")

#pie[Constancia válida por 60 días naturales desde su emisión y solo para el predio descrito. Verifica su autenticidad y vigencia con el código QR.]
