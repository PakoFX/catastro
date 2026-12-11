import { z } from 'zod'

/** Cuerpo `application/problem+json` (RFC 9457) que manda la API. */
const esquemaProblema = z.object({
  type: z.string(),
  title: z.string(),
  status: z.number(),
  detail: z.string().optional(),
  campos: z.record(z.string(), z.string()).optional(),
})

/** Error de la API ya interpretado. `campos` alimenta `setError` de cada formulario. */
export class ErrorApi extends Error {
  readonly status: number
  readonly tipo: string
  readonly detalle?: string
  readonly campos: Record<string, string>

  constructor(status: number, p: Partial<z.infer<typeof esquemaProblema>> = {}) {
    super(p.title ?? 'Ocurrió un error, intenta de nuevo')
    this.name = 'ErrorApi'
    this.status = status
    this.tipo = p.type ?? 'desconocido'
    this.detalle = p.detail
    this.campos = p.campos ?? {}
  }
}


/** Lo que se le dice a la persona: el detalle del servidor o, si no hay, el título general. */
export function textoError(e: unknown): string {
  const error = interpretarError(e)
  return error.detalle ?? error.message
}

const esquemaErrorGenerado = z.object({ status: z.number(), info: z.unknown() })

/**
 * Convierte lo que lanza un hook generado (o `fetch`) en un `ErrorApi`:
 * 4xx/5xx con problem+json, sin conexión (status 0) o respuesta que no
 * cumplió su esquema Zod (contrato roto, status -1).
 */
export function interpretarError(e: unknown): ErrorApi {
  if (e instanceof ErrorApi) return e
  if (e instanceof z.ZodError) return new ErrorApi(-1, { title: 'La respuesta del servidor no tiene el formato esperado' })
  const generado = esquemaErrorGenerado.safeParse(e)
  if (generado.success) {
    const p = esquemaProblema.safeParse(generado.data.info)
    return new ErrorApi(generado.data.status, p.success ? p.data : {})
  }
  return new ErrorApi(0, { title: 'No hay conexión con el servidor, revisa tu internet' })
}
