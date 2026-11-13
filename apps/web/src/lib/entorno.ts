import { z } from 'zod'

/**
 * Variables de entorno de la web, validadas al arrancar. Solo las `VITE_*`
 * llegan al navegador: aquí nunca va un secreto.
 */
const esquema = z.object({
  /** Base de la API. En local el proxy de Vite manda `/api` a :8080. */
  VITE_API_URL: z.string().default('/api/v1'),
  MODE: z.enum(['development', 'production', 'test']),
})

export const entorno = esquema.parse(import.meta.env)
