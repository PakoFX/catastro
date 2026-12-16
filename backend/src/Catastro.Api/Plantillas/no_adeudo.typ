// Constancia de no adeudo (RF-TRA-02), formato de docs/prototipo/DocNoAdeudo.dc.html.
// Datos en `sys.inputs` (ver Dominio/Tramites/Emision.cs).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, seccion, qr, pie, mono, firmas, tabla

#show: documento.with(titulo: "Constancia de no adeudo " + d.folio)

#encabezado("Constancia de no adeudo", "Folio " + d.folio, d.ejercicio)

#seccion("Datos de la constancia", grid(
  columns: (1fr, 1fr, auto),
  row-gutter: 8pt,
  column-gutter: 12pt,
  dato("Folio", mono(d.folio)), dato("Clave catastral", mono(d.clave)),
  grid.cell(rowspan: 3, qr(d)),
  dato("Fecha de emisión", d.fecha), dato("Vigente hasta", d.vigente_hasta),
  dato("Trámite", mono(d.tramite)), dato("Recibo que la ampara", mono(d.recibo)),
))

#seccion("Datos del titular y del predio", grid(
  columns: (1fr, 1fr),
  row-gutter: 7pt,
  dato("Nombre completo", d.titular), dato("CURP", mono(d.curp)),
  grid.cell(colspan: 2, dato("Ubicación del predio", d.domicilio)),
  dato("Tipo de registro", d.tipo_registro), dato("Superficie", d.superficie),
))

#seccion("Hace constar", par(justify: true, d.hace_constar))

#seccion("Periodos verificados", tabla(
  (1fr, 1fr, 1fr, 1fr, 1fr),
  ("Ejercicio", "Bimestres", "Importe", "Pagado", "Saldo"),
  d.periodos.map(p => (p.ejercicio, p.bimestres, mono(p.importe), mono(p.pagado), mono(p.saldo))),
  alinear: (left, left, right, right, right),
))

#firmas("Uso exclusivo de la Dirección", d.lugar_fecha, d.kid, none, por: d.at("firmado_por", default: "el Director de Catastro Municipal"))

#pie[Constancia válida por 60 días naturales desde su emisión y solo para el predio descrito. Verifica su autenticidad y vigencia con el código QR.]
