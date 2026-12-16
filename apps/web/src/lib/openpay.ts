import { z } from 'zod'

import { entorno } from '@/lib/entorno'
import { mensajeRechazo } from '@/lib/rechazoTarjeta'

type OpenPayJs = {
  setId(id: string): void
  setApiKey(key: string): void
  setSandboxMode(on: boolean): void
  deviceData: { setup(): string }
  token: {
    create(card: Record<string, string>, ok: (r: { data: unknown }) => void, error: (r: unknown) => void): void
  }
}
declare global {
  interface Window {
    OpenPay?: OpenPayJs
  }
}

export const tarjetaDisponible = Boolean(entorno.VITE_OPENPAY_MERCHANT_ID && entorno.VITE_OPENPAY_PUBLIC_KEY)

/** Lo que falla al tokenizar en el navegador, antes de llegar a la API. El mensaje ya va listo para mostrarse. */
export class ErrorTarjeta extends Error {}

const script = (src: string) =>
  new Promise<void>((ok, mal) => {
    const s = document.createElement('script')
    s.src = src
    s.onload = () => ok()
    s.onerror = () => mal(new ErrorTarjeta('No se pudo cargar el servicio de pagos. Revisa tu conexión o desactiva el bloqueador de anuncios y vuelve a intentar.'))
    document.head.append(s)
  })

let carga: Promise<OpenPayJs> | undefined
/** Carga Openpay.js una vez, siempre en sandbox (regla del proyecto). */
function openpay(): Promise<OpenPayJs> {
  carga ??= (async () => {
    await script('https://js.openpay.mx/openpay.v1.min.js')
    await script('https://js.openpay.mx/openpay-data.v1.min.js')
    const op = window.OpenPay
    if (!op) throw new ErrorTarjeta('No se pudo cargar el servicio de pagos. Recarga la página y vuelve a intentar.')
    op.setId(entorno.VITE_OPENPAY_MERCHANT_ID ?? '')
    op.setApiKey(entorno.VITE_OPENPAY_PUBLIC_KEY ?? '')
    op.setSandboxMode(true)
    return op
  })()
  carga.catch(() => (carga = undefined))
  return carga
}

const Token = z.object({ id: z.string() })
const ErrorOpenpay = z.object({
  status: z.number().optional(),
  data: z.object({ description: z.string().optional(), error_code: z.number().optional() }).nullish(),
})

export type DatosTarjeta = { holder_name: string; card_number: string; expiration_month: string; expiration_year: string; cvv2: string }

/** Tokeniza en el navegador: la tarjeta va directo a Openpay, a la API solo llega el token. */
export async function tokenizar(tarjeta: DatosTarjeta): Promise<{ source_id: string; device_session_id: string }> {
  const op = await openpay()
  const device_session_id = op.deviceData.setup()
  const data = await new Promise<unknown>((ok, mal) =>
    op.token.create(
      { ...tarjeta },
      (r) => ok(r.data),
      (r) => {
        const error = ErrorOpenpay.safeParse(r).data
        mal(new ErrorTarjeta(mensajeRechazo(error?.data?.description, error?.data?.error_code, error?.status)))
      },
    ),
  )
  const token = Token.safeParse(data)
  if (!token.success) throw new ErrorTarjeta('El servicio de pagos devolvió una respuesta inesperada al validar la tarjeta.')
  return { source_id: token.data.id, device_session_id }
}
