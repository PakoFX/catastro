// Acuse de recibo de la solicitud (RF-TRA-03), con las piezas de los demás documentos (comun.typ).
// Datos en `sys.inputs` (ver Dominio/Tramites/Acuse.cs).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, seccion, qr, pie, mono, guinda, linea, gris

#show: documento.with(titulo: "Acuse de recibo " + d.folio)

#encabezado("ACUSE DE RECIBO DE SOLICITUD", "FOLIO " + d.folio, d.ejercicio)

#block(width: 100%, stroke: 0.75pt + linea, inset: (left: 13pt, right: 10pt, y: 10pt), grid(
  columns: (1fr, 1fr, auto),
  row-gutter: 9pt,
  column-gutter: 10pt,
  dato("Folio del trámite", mono(d.tramite)), dato("Trámite solicitado", d.tipo),
  grid.cell(rowspan: 3, qr(d)),
  dato("Recibido", d.recibido), dato("Fecha límite de atención", text(weight: "bold", fill: guinda, d.fecha_limite)),
  grid.cell(colspan: 2, dato("Plazo de respuesta", d.plazo)),
))

#seccion("Solicitante y predio", grid(
  columns: (1fr, 1fr),
  row-gutter: 7pt,
  dato("Solicitante", d.solicitante), dato("CURP o RFC", mono(d.identificador)),
  dato("A nombre de", d.titular), dato("Clave catastral", mono(d.clave)),
  grid.cell(colspan: 2, dato("Ubicación del predio", d.ubicacion)),
))

#seccion("Documentos del expediente", table(
  columns: (1fr, auto),
  stroke: none,
  inset: (x: 0pt, y: 3pt),
  column-gutter: 14pt,
  table.header([*Documento*], [*Se pide*]),
  ..d.requisitos.map(r => (r.nombre, r.se_pide)).flatten(),
))

#seccion("Sello digital", par(justify: true)[
  Este acuse está firmado electrónicamente por la Dirección de Catastro Municipal (Ed25519, llave #mono(d.kid)).
  La firma cubre el folio, la clave catastral y la huella SHA-256 de este PDF: cualquier cambio la invalida.
  #text(fill: gris)[Escanea el código QR para comprobarla en el verificador público.]
])

#pie[Este acuse solo confirma que la solicitud se recibió; no sustituye a la cédula ni a la constancia. Sube los documentos que se piden en Mis trámites antes de la fecha límite.]
