export function desgloseDerechos(monto: string) {
  return {
    monto,
    subtotal: monto,
    impuestos: [{ nombre: 'IVA', monto: null, motivo: 'derecho municipal' }],
  }
}
