// Piezas compartidas por los documentos emitidos (recibo, cédula, constancia, orden).
// Formato de docs/prototipo/Doc*.dc.html: carta, texto 8 pt, títulos guinda oscuro.

#let guinda = rgb("#611232")
#let linea = rgb("#CDCCCC")
#let gris = rgb("#555555")
#let leyenda = "PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL"

#let documento(titulo: none, cuerpo) = {
  set document(title: titulo, author: "H. Ayuntamiento de Coatzacoalcos")
  set page(
    paper: "us-letter",
    margin: (x: 65pt, top: 52pt, bottom: 70pt),
    background: place(center + horizon, rotate(-32deg, text(48pt, weight: "bold", fill: guinda.transparentize(95%), tracking: 0.04em)[SIN VALIDEZ OFICIAL])),
  )
  set text(font: "Noto Sans", size: 8pt, fill: black, lang: "es")
  set par(leading: 0.45em)
  cuerpo
}

#let mono(t) = text(font: "Noto Sans Mono", t)

// Logotipo (versión para fondo oscuro) sobre su placa, dependencia, ejercicio y folio; título centrado.
#let encabezado(titulo, folio, ejercicio) = {
  grid(
    columns: (150pt, 1fr, auto),
    column-gutter: 8pt,
    align: horizon,
    block(fill: guinda, inset: (x: 8pt, y: 5pt), radius: 2pt, image("logo.png", width: 100%)),
    text(size: 7.5pt, weight: "bold")[DIRECCIÓN DE CATASTRO MUNICIPAL \ H. AYUNTAMIENTO DE COATZACOALCOS, VER. | EJERCICIO: #ejercicio],
    text(size: 7.5pt, weight: "bold")[FOLIO #folio],
  )
  v(4pt)
  align(center, text(font: "Patria", size: 15pt, fill: guinda, tracking: 0.02em, titulo))
  v(6pt)
}

// «Etiqueta:» en negritas y el valor abajo.
#let dato(etiqueta, valor) = [#text(weight: "bold")[#etiqueta:] \ #valor]

// Título de sección guinda con su franja entre líneas.
#let seccion(titulo, cuerpo) = {
  v(6pt)
  pad(left: 13pt, text(size: 10pt, weight: "bold", fill: guinda, titulo))
  v(-2pt)
  block(width: 100%, stroke: (y: 0.75pt + linea), inset: (x: 13pt, y: 9pt), cuerpo)
}

// QR real con su pie; `d.qr` son los bytes del SVG.
#let qr(d) = block(stroke: 0.75pt + linea, inset: 4pt)[
  #image(d.qr, format: "svg", width: 70pt)
  #v(-4pt)
  #align(center, text(size: 5.6pt, fill: gris)[Verificación · #d.url_verificacion.split("/").last().slice(0, 8)])
]

#let pie(texto) = place(bottom + center, dy: 40pt, block(width: 100%, align(center, text(size: 6pt, weight: "bold")[
  #texto \ #text(fill: guinda, leyenda)
])))
