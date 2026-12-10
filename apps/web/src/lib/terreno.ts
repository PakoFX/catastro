/** Lo que declara el ciudadano en el alta (#306). Solo orienta: el Gestor lo verifica en la visita. */
export const OPCIONES_TERRENO = [
  { valor: 'baldio', etiqueta: 'Baldío', descripcion: 'Sin construcción' },
  { valor: 'casa_1', etiqueta: 'Casa de 1 piso', descripcion: 'Una sola planta' },
  { valor: 'casa_2', etiqueta: 'Casa de 2 pisos', descripcion: 'Planta baja y un piso arriba' },
  { valor: 'casa_3', etiqueta: 'Casa de 3 pisos o más', descripcion: 'Tres plantas o más' },
  { valor: 'local', etiqueta: 'Local comercial', descripcion: 'Tienda, oficina o negocio' },
  { valor: 'casa_con_local', etiqueta: 'Casa con local', descripcion: 'Vivienda y negocio en el mismo terreno' },
  { valor: 'en_construccion', etiqueta: 'En construcción', descripcion: 'Obra sin terminar' },
  { valor: 'bodega_taller', etiqueta: 'Bodega o taller', descripcion: 'Almacén, taller o nave' },
  { valor: 'otro', etiqueta: 'Otro', descripcion: 'Algo distinto a lo de arriba' },
] as const

export function etiquetaTerreno(valor?: string | null) {
  return OPCIONES_TERRENO.find((opcion) => opcion.valor === valor)?.etiqueta
}
