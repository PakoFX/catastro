import { z } from 'zod'

// Mismas reglas de forma que los value objects de catastro-core (la API valida dígitos verificadores).
export const curp = z
  .string()
  .trim()
  .toUpperCase()
  .regex(/^[A-Z][AEIOUX][A-Z]{2}\d{6}[HMX][A-Z]{5}[A-Z\d]\d$/, 'La CURP tiene 18 caracteres, por ejemplo PEGA900101MVZRRN09')

export const rfc = z
  .string()
  .trim()
  .toUpperCase()
  .regex(/^[A-ZÑ&]{3,4}\d{6}[A-Z\d]{3}$/, 'El RFC tiene 12 (moral) o 13 (física) caracteres')

export const celular = z
  .string()
  .refine((t) => /^(52)?\d{10}$/.test(t.replace(/\D/g, '')), 'El celular debe tener 10 dígitos')

// Primero se quitan los espacios: al pegar un correo suelen colarse al inicio o al final.
export const correo = z.string().trim().pipe(z.email('Escribe un correo válido, por ejemplo ana@correo.mx'))

/** RF-CTA-10: correo, CURP o RFC. */
export const identificador = z.union([correo, curp, rfc], 'Escribe tu correo, CURP o RFC')

export const codigoTotp = z.string().trim().regex(/^\d{6}$/, 'El código tiene 6 dígitos')

/** Clave catastral de 22 dígitos; acepta espacios o guiones al capturarla. La regla real (verificador) vive en la API. */
export const claveCatastral = z
  .string()
  .transform((v) => v.replace(/[\s-]/g, ''))
  .pipe(z.string().regex(/^\d{22}$/, 'La clave catastral son 22 dígitos'))

/** Folio del recibo oficial como lo arma la base (`REC-` + año + 7 dígitos); acepta minúsculas y espacios. */
export const folioRecibo = z
  .string()
  .trim()
  .toUpperCase()
  .regex(/^REC-\d{4}-\d{7}$/, 'El folio es como REC-2026-0000451')
