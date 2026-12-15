// Piezas compartidas por los documentos emitidos (cédula, constancia, acuse, orden y recibo).
// Diseño al estilo de las constancias de gob.mx: letra Montserrat regular en todo el documento, franja
// guinda con el logotipo, barra gris con la dependencia, título centrado sin mayúsculas forzadas y
// secciones con título en barra gris dentro de un recuadro fino. Las plantillas solo usan estas piezas.

#let guinda = rgb("#611232")
#let linea = rgb("#C9C9C9")
#let gris = rgb("#5E5E5E")
#let fondo = rgb("#E6E6E6")
#let fondo-claro = rgb("#F6F6F6")
#let tinta = rgb("#1F1F1F")
#let leyenda = "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL"

#let documento(titulo: none, cuerpo) = {
  set document(title: titulo, author: "H. Ayuntamiento de Coatzacoalcos")
  set page(
    paper: "us-letter",
    margin: (x: 48pt, top: 36pt, bottom: 62pt),
    // Marca de agua gris y discreta: el documento no tiene validez oficial.
    background: place(center + horizon, rotate(-32deg, text(
      font: "Montserrat", 46pt, fill: luma(0).transparentize(95%), tracking: 0.06em,
    )[SIN VALIDEZ OFICIAL])),
  )
  set text(font: "Montserrat", size: 8pt, fill: tinta, lang: "es", number-width: "tabular")
  set par(leading: 0.55em)
  set table(stroke: none)
  cuerpo
}

// Cifras, claves y folios: la misma Montserrat con números de ancho fijo para que las columnas alineen.
// (Antes era una letra monoespaciada, que desentonaba con el resto del documento.)
#let mono(t) = text(number-width: "tabular", t)

#let concepto-desglosado(c) = {
  let d = c.at("desglose_predial", default: none)
  if d == none {
    c.descripcion
  } else {
    let filas = (("Importe base", d.importe_base),)
    filas += (
      ("Recargos", d.recargos),
      ("Descuentos", d.descuentos),
      ("Abonos anteriores", d.abonos_anteriores),
    ).filter(f => f.at(1) != "0.00")
    block(breakable: false, stack(dir: ttb, spacing: 2pt, c.descripcion, ..filas.map(f =>
      text(size: 6.8pt, fill: gris)[#f.at(0): #mono(f.at(1))]
    )))
  }
}

// Franja guinda con el logotipo; barra gris con la dependencia; título centrado; renglón con el
// ejercicio y `derecha` (folio o formato).
#let encabezado(titulo, derecha, ejercicio) = {
  block(width: 100%, fill: guinda, inset: (x: 14pt, y: 7pt), grid(
    columns: (118pt, 1fr),
    align: (left + horizon, right + horizon),
    image("logo.png", width: 100%),
    text(fill: white, size: 7.2pt)[Coatzacoalcos, Veracruz],
  ))
  v(-1pt)
  block(width: 100%, fill: fondo, inset: (x: 12pt, y: 7pt),
    align(center, text(size: 9.6pt)[H. Ayuntamiento de Coatzacoalcos · Dirección de Catastro Municipal]))
  v(8pt)
  align(center, text(size: 11pt, titulo))
  v(3pt)
  grid(
    columns: (1fr, auto),
    text(size: 7pt, fill: gris)[Ejercicio fiscal #ejercicio],
    text(size: 7pt, fill: gris, derecha),
  )
  v(2pt)
}

// Etiqueta en gris con dos puntos y el valor abajo, sin mayúsculas ni negritas.
#let dato(etiqueta, valor) = [#text(size: 6.8pt, fill: gris)[#etiqueta:] \ #valor]

#let resumen-cobro(d) = (
  ([*Subtotal*], mono(d.subtotal)),
  ([*Impuestos*], []),
  ..d.impuestos.map(i => (
    text(i.nombre),
    if i.monto != none { mono(i.monto) } else if i.motivo != none { text("No aplica (" + i.motivo + ")") } else { [No aplica] },
  )),
  ([*Total*], text(size: 10pt, weight: "bold", fill: guinda, mono(d.total))),
)

// Sección: título en barra gris y el contenido en un recuadro fino. `aire`: relleno vertical (la cédula,
// que trae más secciones, lo reduce para caber en una hoja).
#let seccion(titulo, cuerpo, aire: 8pt, partible: false) = {
  v(aire - 1pt)
  block(width: 100%, breakable: partible, spacing: 0pt, {
    block(width: 100%, fill: fondo, stroke: 0.6pt + linea, inset: (x: 8pt, y: 4pt), spacing: 0pt,
      align(center, text(size: 8.4pt, titulo)))
    block(width: 100%, breakable: partible, stroke: (x: 0.6pt + linea, bottom: 0.6pt + linea), inset: (x: 9pt, y: aire - 2pt), spacing: 0pt, cuerpo)
  })
}

// Tabla con encabezado gris claro y renglones separados por una línea fina.
#let tabla(columnas, encabezados, filas, alinear: auto) = table(
  columns: columnas,
  inset: (x: 5pt, y: 4pt),
  align: alinear,
  fill: (_, y) => if y == 0 { fondo-claro },
  stroke: (_, y) => (bottom: if y == 0 { 0.6pt + linea } else { 0.4pt + linea }),
  table.header(..encabezados.map(e => text(size: 7pt, fill: gris, e))),
  ..filas.flatten(),
)

// QR real con su pie; `d.qr` son los bytes del SVG. Debajo va el enlace completo, para copiarlo o teclearlo sin
// escanear: en el PDF se le puede dar clic, o copiarlo y pegarlo en /verificar.
#let qr(d) = box[
  #align(center, image(d.qr, format: "svg", width: 66pt))
  #v(-5pt)
  #align(center, text(size: 4.6pt, fill: gris)[Verifícalo en \ #link(d.url_verificacion, d.url_verificacion)])
]

#let pie(texto) = place(bottom + center, dy: 42pt, block(width: 100%, {
  line(length: 100%, stroke: 0.5pt + linea)
  v(-3pt)
  align(center, text(size: 5.8pt, fill: gris)[#texto \ #text(fill: guinda, leyenda)])
}))

// Firma electrónica del Director (Ed25519) en lugar de la firma y el sello a mano. `derecha`, si no es
// `none`, deja un renglón para lo que sí se llena a mano (el acta de notificación de la cédula). `por`
// cambia quién firmó: la constancia de no adeudo sin adeudo sale sola con la llave del sistema (#1068).
#let firmas(titulo, lugar_fecha, kid, derecha, por: "el Director de Catastro Municipal") = seccion(titulo, aire: 7pt, grid(
  columns: (1fr, if derecha == none { 0pt } else { 1fr }),
  column-gutter: 18pt,
  [
    #lugar_fecha \
    #text(size: 6.8pt, fill: gris)[Firmado electrónicamente por #por · Ed25519 · llave #mono(kid). La firma se comprueba con el código QR en el verificador público.]
  ],
  if derecha != none [
    #v(14pt)
    #line(length: 100%, stroke: 0.6pt + gris)
    #v(-3pt)
    #text(size: 6.8pt, fill: gris, derecha)
  ],
))
