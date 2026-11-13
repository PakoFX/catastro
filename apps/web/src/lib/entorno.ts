import { z } from 'zod'

/**
 * Variables de entorno de la web, validadas al arrancar. Solo las `VITE_*`
 * llegan al navegador: aquí nunca va un secreto.
 */
const esquema = z.object({
  /** Origen de la API; las rutas generadas ya traen `/api/v1`. Vacío = mismo origen (en local, proxy de Vite a :8080). */
  VITE_API_URL: z.string().default(''),
  /** Base de Martin (teselas públicas). En local, proxy de Vite a :3001. */
  VITE_MARTIN_URL: z.string().default('/martin'),
  /** Llaves públicas de Openpay (sandbox). Sin ellas no se ofrece pago con tarjeta. */
  VITE_OPENPAY_MERCHANT_ID: z.string().optional(),
  VITE_OPENPAY_PUBLIC_KEY: z.string().optional(),
  MODE: z.enum(['development', 'production', 'test']),
})

export const entorno = esquema.parse(import.meta.env)
