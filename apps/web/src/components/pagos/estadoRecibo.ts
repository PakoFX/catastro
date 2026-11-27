import type { ErrorApi } from '@/lib/api/cliente'

/** Chip del estado del recibo oficial; sin recibo buscado, un guion neutro del mismo ancho. */
export function chipRecibo(estado?: string): { tono: 'exito' | 'error' | 'neutro'; texto: string } {
  if (estado === 'vigente') return { tono: 'exito', texto: 'Vigente' }
  if (estado === 'cancelado') return { tono: 'error', texto: 'Cancelado' }
  return { tono: 'neutro', texto: '—' }
}

/** Por qué no se pudo mostrar el recibo buscado. */
export function errorBusqueda(error: ErrorApi): string {
  if (error.status === 404) return 'No existe un recibo con ese folio'
  if (error.status === 403) return 'Tu rol no puede cancelar recibos'
  return error.message
}
