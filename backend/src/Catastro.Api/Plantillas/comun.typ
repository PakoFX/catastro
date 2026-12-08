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
    stack(dir: ttb, spacing: 2pt, c.descripcion, ..filas.map(f =>
      text(size: 7pt, fill: gris)[#f.at(0): #mono(f.at(1))]
    ))
  }
}

// Logotipo (versión para fondo oscuro) sobre su placa, dependencia, ejercicio y `derecha`
// (folio o formato); título centrado.
#let encabezado(titulo, derecha, ejercicio) = {
  grid(
    columns: (136pt, 1fr, auto),
    column-gutter: 8pt,
    align: horizon,
    block(fill: guinda, inset: (x: 8pt, y: 5pt), radius: 2pt, image("logo.png", width: 100%)),
    text(size: 7.5pt, weight: "bold")[DIRECCIÓN DE CATASTRO MUNICIPAL \ H. AYUNTAMIENTO DE COATZACOALCOS, VER. | EJERCICIO: #ejercicio],
    text(size: 7.5pt, weight: "bold", derecha),
  )
  v(4pt)
  align(center, text(font: "Patria", size: 15pt, fill: guinda, tracking: 0.02em, titulo))
  v(6pt)
}

// «Etiqueta:» en negritas y el valor abajo.
#let dato(etiqueta, valor) = [#text(weight: "bold")[#etiqueta:] \ #valor]

// Título de sección guinda con su franja entre líneas. `aire`: relleno vertical (la cédula,
// que trae más secciones, lo reduce para caber en una hoja).
#let seccion(titulo, cuerpo, aire: 9pt) = {
  v(aire - 3pt)
  pad(left: 13pt, text(size: 10pt, weight: "bold", fill: guinda, titulo))
  v(-2pt)
  block(width: 100%, stroke: (y: 0.75pt + linea), inset: (x: 13pt, y: aire), cuerpo)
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

// Recuadro punteado de firmas: a la izquierda la del Director (la Ed25519 ocupa el lugar
// de la autógrafa), a la derecha `derecha` en blanco para llenarse a mano.
#let firmas(titulo, lugar_fecha, kid, derecha) = {
  v(10pt)
  block(width: 100%, breakable: false, stroke: (paint: linea, thickness: 0.75pt, dash: "dashed"), inset: (x: 15pt, top: 8pt, bottom: 10pt))[
    #align(center, text(weight: "bold", fill: guinda, titulo))
    #align(center, lugar_fecha)
    #v(4pt)
    #grid(
      columns: (1fr, 1fr),
      column-gutter: 30pt,
      align(center + bottom)[
        #text(size: 6.5pt, fill: guinda)[Firmado electrónicamente · Ed25519 · llave #mono(kid)]
        #v(2pt)
        #line(length: 100%, stroke: 0.75pt + rgb("#9A9A9A"))
        #v(-2pt)
        *Director de Catastro · Firma*
      ],
      align(center + bottom)[
        #v(30pt)
        #line(length: 100%, stroke: 0.75pt + rgb("#9A9A9A"))
        #v(-2pt)
        *#derecha*
      ],
    )
  ]
}
