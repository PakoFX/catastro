/** Los números de cada construcción en la captura de la cédula (RF-TRA-11), con las mismas reglas que revisa la API. */
export type NumeroConstruccion = 'anio' | 'area_m2' | 'niveles'

// Lo que se puede ir escribiendo: solo dígitos y, en el área, punto o coma con hasta 2 decimales.
const ESCRIBIBLE: Record<NumeroConstruccion, RegExp> = {
  anio: /^\d{0,4}$/,
  area_m2: /^\d{0,7}([.,]\d{0,2})?$/,
  niveles: /^\d{0,3}$/,
}

export const sePuedeEscribir = (campo: NumeroConstruccion, texto: string) => ESCRIBIBLE[campo].test(texto)

/** El número escrito; `NaN` si está vacío (nunca 0: un campo borrado no es un cero). */
export const aNumero = (texto: string) => (texto === '' ? NaN : Number(texto.replace(',', '.')))

/** Qué le falta al número, o `undefined` si la API lo acepta. */
export function errorNumero(campo: NumeroConstruccion, valor: number, anioActual = new Date().getFullYear()): string | undefined {
  switch (campo) {
    case 'anio':
      return Number.isInteger(valor) && valor >= 1800 && valor <= anioActual ? undefined : `Escribe un año de 1800 a ${anioActual}`
    case 'area_m2':
      return valor > 0 && valor <= 1_000_000 ? undefined : 'Escribe los m²: más de 0 y hasta 1,000,000'
    case 'niveles':
      return Number.isInteger(valor) && valor >= 1 && valor <= 100 ? undefined : 'Escribe de 1 a 100 niveles'
  }
}
