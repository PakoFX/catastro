export const OPCIONES_TERRENO = [
  { valor: 'baldio', etiqueta: 'Baldío' },
  { valor: 'casa_1', etiqueta: 'Casa de 1 piso' },
  { valor: 'casa_2', etiqueta: 'Casa de 2 pisos' },
  { valor: 'casa_3', etiqueta: 'Casa de 3 pisos o más' },
  { valor: 'local', etiqueta: 'Local comercial' },
  { valor: 'casa_con_local', etiqueta: 'Casa con local' },
  { valor: 'en_construccion', etiqueta: 'En construcción' },
  { valor: 'bodega_taller', etiqueta: 'Bodega o taller' },
  { valor: 'otro', etiqueta: 'Otro' },
] as const

export function etiquetaTerreno(valor?: string | null) {
  return OPCIONES_TERRENO.find((opcion) => opcion.valor === valor)?.etiqueta
}
