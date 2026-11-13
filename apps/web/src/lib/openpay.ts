import { z } from 'zod'

import { entorno } from '@/lib/entorno'

type OpenPayJs = {
  setId(id: string): void
  setApiKey(key: string): void
  setSandboxMode(on: boolean): void
  deviceData: { setup(): string }
  token: {
    create(card: Record<string, string>, ok: (r: { data: unknown }) => void, error: (r: { data: unknown }) => void): void
  }
}
declare global {
  interface Window {
    OpenPay?: OpenPayJs
  }
}

export const tarjetaDisponible = Boolean(entorno.VITE_OPENPAY_MERCHANT_ID && entorno.VITE_OPENPAY_PUBLIC_KEY)

const script = (src: string) =>
  new Promise<void>((ok, mal) => {
    const s = document.createElement('script')
    s.src = src
    s.onload = () => ok()
    s.onerror = () => mal(new Error('No se pudo cargar Openpay.js'))
    document.head.append(s)
  })

let carga: Promise<OpenPayJs> | undefined
/** Carga Openpay.js una vez, siempre en sandbox (regla del proyecto). */
function openpay(): Promise<OpenPayJs> {
  carga ??= (async () => {
    await script('https://js.openpay.mx/openpay.v1.min.js')
    await script('https://js.openpay.mx/openpay-data.v1.min.js')
    const op = window.OpenPay
    if (!op) throw new Error('Openpay.js no se inicializó')
    op.setId(entorno.VITE_OPENPAY_MERCHANT_ID ?? '')
    op.setApiKey(entorno.VITE_OPENPAY_PUBLIC_KEY ?? '')
    op.setSandboxMode(true)
    return op
  })()
  carga.catch(() => (carga = undefined))
  return carga
}

const Token = z.object({ id: z.string() })
const ErrorOpenpay = z.object({ description: z.string().optional() })

export type DatosTarjeta = { holder_name: string; card_number: string; expiration_month: string; expiration_year: string; cvv2: string }

/** Tokeniza en el navegador: la tarjeta va directo a Openpay, a la API solo llega el token. */
export async function tokenizar(tarjeta: DatosTarjeta): Promise<{ source_id: string; device_session_id: string }> {
  const op = await openpay()
  const device_session_id = op.deviceData.setup()
  const data = await new Promise<unknown>((ok, mal) =>
    op.token.create(
      { ...tarjeta },
      (r) => ok(r.data),
      (r) => mal(new Error(ErrorOpenpay.safeParse(r.data).data?.description ?? 'Openpay rechazó la tarjeta')),
    ),
  )
  return { source_id: Token.parse(data).id, device_session_id }
}
