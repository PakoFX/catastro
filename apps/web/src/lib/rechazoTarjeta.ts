/** Openpay responde en inglés; al solicitante se le dice en español qué revisar. */
export function mensajeRechazo(descripcion?: string): string {
  const d = descripcion?.toLowerCase() ?? ''
  if (d.includes('cvv')) return 'Revisa el CVV: son los 3 dígitos al reverso de la tarjeta.'
  if (d.includes('expir')) return 'Revisa la fecha de vencimiento de la tarjeta.'
  if (d.includes('card_number') || d.includes('card number')) return 'Revisa el número de la tarjeta.'
  return 'No se pudo validar la tarjeta. Revisa los datos o usa otra tarjeta.'
}
