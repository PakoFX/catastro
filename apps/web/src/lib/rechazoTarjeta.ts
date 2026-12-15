/** Openpay responde en inglés; al solicitante se le dice en español qué revisar. */
export function mensajeRechazo(descripcion?: string, codigo?: number, estado?: number): string {
  if (estado === 0) return 'No hay conexión con el servicio de pagos.'
  if (estado !== undefined && estado >= 500) return 'El servicio de pagos no está disponible.'
  switch (codigo) {
    case 2004: return 'Revisa el número de la tarjeta.'
    case 2005:
    case 3002: return 'La tarjeta está vencida.'
    case 2006:
    case 2009: return 'Revisa el CVV: son los 3 dígitos al reverso de la tarjeta.'
    case 2010: return 'La autenticación 3D Secure no se completó.'
    case 3001: return 'El banco rechazó la tarjeta.'
    case 3003: return 'La tarjeta no tiene fondos suficientes.'
  }
  const d = descripcion?.toLowerCase() ?? ''
  if (d.includes('cvv')) return 'Revisa el CVV: son los 3 dígitos al reverso de la tarjeta.'
  if (d.includes('expir')) return 'Revisa la fecha de vencimiento de la tarjeta.'
  if (d.includes('card_number') || d.includes('card number')) return 'Revisa el número de la tarjeta.'
  return 'No se pudo validar la tarjeta. Revisa los datos o usa otra tarjeta.'
}

/** Visa empieza con 4; Mastercard, con 51 a 55 o 2221 a 2720. */
function esVisaOMastercard(n: string): boolean {
  const cuatro = Number(n.slice(0, 4))
  return n.startsWith('4') || /^5[1-5]/.test(n) || (cuatro >= 2221 && cuatro <= 2720)
}

/** Dígito verificador (Luhn): detecta casi cualquier número mal tecleado. */
function luhn(n: string): boolean {
  let suma = 0
  for (let i = 0; i < n.length; i++) {
    let d = Number(n[n.length - 1 - i])
    if (i % 2 === 1) d = d * 2 > 9 ? d * 2 - 9 : d * 2
    suma += d
  }
  return suma % 10 === 0
}

/**
 * Qué está mal en el número de tarjeta, o null si está bien. Solo se aceptan Visa y Mastercard (TarjetasAceptadas),
 * que siempre tienen 16 dígitos.
 */
export function problemaNumero(n: string): string | null {
  if (n.length !== 16) return 'Número de tarjeta incompleto: son 16 dígitos'
  if (!esVisaOMastercard(n)) return 'Solo aceptamos Visa y Mastercard'
  if (!luhn(n)) return 'Revisa el número: hay un dígito equivocado'
  return null
}
