// Acuse de recibo de la solicitud (RF-TRA-03), con las piezas de los demás documentos (comun.typ).
// Datos en `sys.inputs` (ver Dominio/Tramites/Acuse.cs).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, seccion, qr, pie, mono, tabla, guinda, gris

#show: documento.with(titulo: "Acuse de recibo " + d.folio)

#encabezado("Acuse de recibo de solicitud", "Folio " + d.folio, d.ejercicio)

#seccion("Datos de la solicitud", grid(
  columns: (1fr, 1fr, auto),
  row-gutter: 8pt,
  column-gutter: 12pt,
  dato("Folio del trámite", mono(d.tramite)), dato("Trámite solicitado", d.tipo),
  grid.cell(rowspan: 3, qr(d)),
  dato("Recibido", d.recibido), dato("Fecha límite de atención", text(weight: "semibold", d.fecha_limite)),
  grid.cell(colspan: 2, dato("Plazo de respuesta", d.plazo)),
))

#seccion("Solicitante y predio", grid(
  columns: (1fr, 1fr),
  row-gutter: 7pt,
  dato("Solicitante", d.solicitante), dato("CURP o RFC", mono(d.identificador)),
  dato("A nombre de", d.titular), dato("Clave catastral", mono(d.clave)),
  grid.cell(colspan: 2, dato("Ubicación del predio", d.ubicacion)),
))

// #986: la constancia de una persona física no pide documentos.
#let sin_documentos = d.requisitos.len() == 0
#seccion("Documentos del expediente", if sin_documentos [Este trámite no pide documentos.] else { tabla(
  // Ancho repartido: con «auto», una condición larga aplasta los nombres y las letras se enciman (#992).
  (4fr, 3fr, 5fr),
  ("Documento", "Al emitir el acuse", "Se pide"),
  d.requisitos.map(r => (r.nombre, r.estado, r.se_pide)),
) })

#seccion("Sello digital", par(justify: true)[
  Este acuse está firmado electrónicamente por la Dirección de Catastro Municipal (Ed25519, llave #mono(d.kid)).
  La firma cubre el folio, la clave catastral y la huella SHA-256 de este PDF: cualquier cambio la invalida.
  #text(fill: gris)[Escanea el código QR para comprobarla en el verificador público.]
])

#pie[Este acuse solo confirma que la solicitud se recibió; no sustituye a la cédula ni a la constancia. #if sin_documentos [Acepta tu solicitud y envíala desde Mis trámites.] else [Sube los documentos que se piden en Mis trámites antes de la fecha límite.]]
