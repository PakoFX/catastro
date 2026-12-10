import { z } from 'zod'

/**
 * MIG-8 (#307): el motivo con que se reasigna, suelta, rechaza o devuelve un caso. La misma regla que la API
 * (`Catastro.Core.Tramites.MotivoCaso`): al menos 10 caracteres y dos palabras, hasta 2000.
 */
export const MOTIVO_CASO = { minimo: 10, palabras: 2, maximo: 2000 } as const

/** Palabras con al menos una letra: «aafwqf» es una; «12345 678» ninguna. */
export function contarPalabras(texto: string) {
  return texto.trim().split(/\s+/).filter((p) => /\p{L}/u.test(p)).length
}

export const motivoCaso = z
  .string()
  .trim()
  .max(MOTIVO_CASO.maximo, `Máximo ${MOTIVO_CASO.maximo} caracteres`)
  .refine((v) => v.length >= MOTIVO_CASO.minimo && contarPalabras(v) >= MOTIVO_CASO.palabras, {
    message: `Explícalo con al menos ${MOTIVO_CASO.palabras} palabras y ${MOTIVO_CASO.minimo} caracteres`,
  })
