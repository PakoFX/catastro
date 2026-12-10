const normalizar = (texto: string) => texto.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().trim()

export function filtrarColonias<T extends { nombre: string }>(colonias: readonly T[], busqueda: string): T[] {
  const termino = normalizar(busqueda)
  return colonias.filter(({ nombre }) => normalizar(nombre).includes(termino)).slice(0, 8)
}
