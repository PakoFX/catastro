// Cédula catastral DGCV-015 (RF-TRA-05), en el orden de docs/prototipo/DocCedula.dc.html.
// Datos en `sys.inputs` (ver dominio/tramites/emision.rs).
#import sys: inputs as d
#import "comun.typ": documento, encabezado, dato, qr, pie, mono, firmas, guinda, linea
#import "comun.typ": seccion as seccion-comun
#let seccion = seccion-comun.with(aire: 5pt)

#show: documento.with(titulo: "Cédula catastral " + d.folio)

#encabezado("CÉDULA CATASTRAL", "FORMATO DGCV-015", d.ejercicio)

#block(width: 100%, stroke: 0.75pt + linea, inset: (left: 13pt, right: 10pt, y: 10pt), grid(
  columns: (1fr, auto),
  column-gutter: 10pt,
  {
    text(weight: "bold")[Clave catastral:]
    v(-2pt)
    table(
      columns: d.clave.len(),
      stroke: 0.75pt + linea,
      inset: (x: 3pt, y: 3pt),
      align: center,
      ..d.clave.map(c => text(size: 6pt, fill: guinda, weight: "bold", c.at(0))),
      ..d.clave.map(c => mono(c.at(1))),
    )
    v(4pt)
    grid(
      columns: (1fr, 1fr, 1fr),
      dato("Folio", mono(d.folio)), dato("Fecha de emisión", d.fecha), dato("Vigente hasta", d.vigente_hasta),
    )
    v(4pt)
    dato("Se le notifica el valor con motivo de", d.motivo)
  },
  qr(d),
))

#seccion("Propietario o poseedor", grid(
  columns: (1fr, 1fr, 1fr, 1fr),
  dato("Apellido paterno", d.apellido_paterno), dato("Apellido materno", d.apellido_materno),
  dato("Nombre(s)", d.nombres), dato("Destino", d.destino),
))

#seccion("Ubicación del predio", grid(
  columns: (1fr, 1fr, 1fr, 1fr),
  row-gutter: 7pt,
  dato("Calle y número", d.calle), dato("Colonia o fraccionamiento", d.colonia),
  dato("Código postal", d.codigo_postal), dato("Localidad", "Coatzacoalcos"),
  grid.cell(colspan: 4, dato("Domicilio para recibir notificaciones", d.domicilio)),
))

#seccion("Datos del terreno", grid(
  columns: (1fr, 1fr, 1fr, 1fr),
  row-gutter: 7pt,
  dato("Tipo de predio", d.tipo_predio), dato("Tipo de suelo", d.tipo_suelo),
  dato("Tipo de avalúo", d.tipo_avaluo), dato("Superficie", d.superficie),
  grid.cell(colspan: 4, dato("Causas de mérito o demérito", d.coeficientes)),
))

#seccion("Datos de las construcciones", if d.construcciones.len() == 0 [Sin construcciones registradas.] else {
  table(
    columns: (1fr, 30pt, 30pt, 40pt, 36pt, 70pt),
    stroke: none,
    inset: (x: 0pt, y: 3pt),
    table.header([*TIPO*], [*E*], [*T*], [*A*], [*DEM.*], [*ÁREA*]),
    // DEM.: demérito por conservación y edad (RF-TRA-06); los documentos emitidos antes no lo traen.
    ..d.construcciones.map(c => (c.tipo, c.estado, c.terminacion, c.anio, mono(c.at("demerito", default: "—")), mono(c.area))).flatten(),
  )
})

#seccion("Valor catastral", grid(
  columns: (1fr, 1fr, 1fr),
  row-gutter: 7pt,
  dato("Valor del terreno", mono(d.valor_terreno)), dato("Valor de las construcciones", mono(d.valor_construcciones)),
  dato("Valor catastral total", text(size: 10pt, weight: "bold", fill: guinda, mono(d.valor_total))),
  grid.cell(colspan: 3, dato("Fundamento legal", d.fundamento)),
))

#firmas("USO EXCLUSIVO DE LA AUTORIDAD CATASTRAL", d.lugar_fecha, d.kid, "Acta de notificación · Notificador y notificado")

#pie[Cédula válida por 90 días naturales desde su emisión; la cédula más reciente deja sin efecto a las anteriores. Verifica su autenticidad y vigencia con el código QR.]
