import { z } from 'zod'

/**
 * Variables de entorno de la web, validadas al arrancar. Solo las `VITE_*`
 * llegan al navegador: aquí nunca va un secreto.
 */
const esquema = z.object({
  /** Origen de la API; las rutas generadas ya traen `/api/v1`. Vacío = mismo origen (en local, proxy de Vite a :8080). */
  VITE_API_URL: z.string().default(''),
  MODE: z.enum(['development', 'production', 'test']),
})

export const entorno = esquema.parse(import.meta.env)
