// Piezas compartidas por los documentos emitidos (recibo, cédula, constancia).
// Colores de la identidad SND (docs/plantillas/estilo_catastro.tex).

#let guinda = rgb("#9B2247")
#let guinda-osc = rgb("#611232")
#let gris = rgb("#767676")
#let tinta = rgb("#161A1D")

#let encabezado(titulo) = context {
  // Banda guinda con el logotipo (versión para fondo oscuro) a sangre.
  place(top + left, dx: -2cm, dy: 0cm, block(width: 100% + 4cm, height: 2.4cm, fill: guinda, inset: (x: 2cm, y: 0.45cm))[
    #grid(
      columns: (auto, 1fr),
      align: horizon,
      image("logo.png", height: 1.3cm),
      align(right, text(fill: white)[
        #text(font: "Patria", size: 13pt)[Dirección de Catastro] \
        #text(size: 8.5pt)[#titulo]
      ]),
    )
  ])
}

#let pie = context [
  #line(length: 100%, stroke: 0.5pt + gris)
  #set text(size: 7.5pt, fill: gris)
  #grid(
    columns: (1fr, auto),
    [*PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL* \ H. Ayuntamiento de Coatzacoalcos · Palacio Municipal, Centro, Coatzacoalcos, Ver.],
    align(right)[Página #counter(page).display() de #counter(page).final().first()],
  )
]

#let dato(etiqueta, valor) = [
  #text(size: 8pt, fill: gris)[#etiqueta] \
  #text(weight: "bold")[#valor]
]

// QR + explicación de la firma. `d.qr` son los bytes del SVG.
#let bloque-verificacion(d) = block(width: 100%, stroke: 0.5pt + gris, radius: 4pt, inset: 10pt)[
  #grid(
    columns: (auto, 1fr),
    column-gutter: 12pt,
    align: horizon,
    image(d.qr, format: "svg", width: 3cm),
    [
      #text(weight: "bold", fill: guinda)[Documento firmado electrónicamente]
      #set text(size: 8.5pt)
      \ Escanea el código o entra a #link(d.url_verificacion)[#text(fill: guinda)[#d.url_verificacion]] para comprobar que es auténtico y está vigente.
      \ #text(fill: gris)[Firma Ed25519 · llave #raw(d.kid) · folio #d.folio]
    ],
  )
]
