/** Las ÚNICAS variables del `.env` de la raíz que pasan a la web: las llaves públicas de Openpay. */
export const LLAVES_PUBLICAS_OPENPAY = {
  OPENPAY_MERCHANT_ID: 'VITE_OPENPAY_MERCHANT_ID',
  OPENPAY_PUBLIC_KEY: 'VITE_OPENPAY_PUBLIC_KEY',
} as const

type Variables = Record<string, string | undefined>

/**
 * En local, `make all` toma las llaves del `.env` de la raíz, pero Vite solo expone `VITE_*`: sin esto no aparece
 * el pago con tarjeta. Copia `OPENPAY_MERCHANT_ID` y `OPENPAY_PUBLIC_KEY` a sus `VITE_*` cuando la web no las trae
 * ya (`apps/web/.env.local` o los build args del despliegue mandan). Nunca toca la llave privada.
 */
export function llavesPublicasOpenpay(raiz: Variables, web: Variables): Record<string, string> {
  const faltantes: Record<string, string> = {}
  for (const [origen, destino] of Object.entries(LLAVES_PUBLICAS_OPENPAY)) {
    const valor = raiz[origen]?.trim()
    if (valor && !web[destino]?.trim()) {
      faltantes[destino] = valor
    }
  }
  return faltantes
}
