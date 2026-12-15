/** Partes opcionales del domicilio (#984): manzana y lote de la colonia, edificio o torre y departamento o interior. */
export type DetalleDomicilio = { interior?: string; manzana?: string; lote?: string; edificio?: string }

/** El domicilio que se guarda: la calle (del mapa o escrita), el número y, si hay, manzana, lote, edificio e interior. */
export function componerDomicilio(calle: string, numero: string, sinNumero: boolean, d: DetalleDomicilio = {}) {
  const exterior = sinNumero ? 'S/N' : numero.trim()
  const con = (prefijo: string, valor?: string) => (valor?.trim() ? `${prefijo} ${valor.trim()}` : '')
  return [calle.trim(), exterior, con('Mz', d.manzana), con('Lt', d.lote), con('edif.', d.edificio), con('int.', d.interior)]
    .filter(Boolean)
    .join(' ')
}
