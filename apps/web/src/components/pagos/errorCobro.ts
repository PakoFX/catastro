import { interpretarError } from '@/lib/api/cliente'

export function errorCobro(e: unknown) {
  if (e instanceof SyntaxError) {
    return { verificar: true, mensaje: 'El servicio de pagos devolvió una respuesta inesperada. Verifica el intento.' }
  }
  const error = interpretarError(e)
  if (error.tipo === 'cargo-no-enviado') {
    return { verificar: false, mensaje: error.detalle ?? error.message }
  }
  if (error.status === 0) {
    return { verificar: true, mensaje: 'Se perdió la conexión. Verifica si el pago se recibió cuando vuelva la conexión.' }
  }
  if (error.status === -1) {
    return { verificar: true, mensaje: 'El servicio de pagos devolvió una respuesta inesperada. Verifica el intento.' }
  }
  if (error.status >= 500) {
    const detalle = error.detalle ?? 'Verifica el intento cuando vuelva a estar disponible.'
    return { verificar: true, mensaje: `El servicio de pagos no está disponible. ${detalle}` }
  }
  if (error.tipo === 'intento-pago-pendiente') {
    return { verificar: true, mensaje: error.detalle ?? error.message }
  }
  return { verificar: false, mensaje: error.detalle ?? error.message }
}
