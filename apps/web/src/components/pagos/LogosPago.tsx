import { Lock } from 'lucide-react'

// Los logos van sobre blanco en ambos temas (así los pide cada marca).
const logo = 'rounded-sm bg-white px-2 py-1 object-contain'

/** «Pagos seguros con Openpay»: va junto a cualquier forma de pago. */
export function SelloOpenpay() {
  return (
    <div className="flex flex-col items-start gap-1 border-t pt-3">
      <span className="flex items-center gap-1 text-sd text-muted-foreground">
        <Lock className="size-4 shrink-0" aria-hidden /> Pago seguro con
      </span>
      <img src="/pagos/openpay.webp" alt="Openpay by BBVA" width={144} height={36} className={`${logo} h-10 w-auto`} />
    </div>
  )
}

/** Tarjetas aceptadas, en el formulario de tarjeta. */
export function TarjetasAceptadas() {
  return (
    <div className="flex items-center gap-2 text-sd text-muted-foreground">
      <span>Aceptamos</span>
      <img src="/pagos/visa.webp" alt="Visa" width={40} height={24} className={`${logo} h-7 w-auto`} />
      <img src="/pagos/mastercard.webp" alt="Mastercard" width={32} height={24} className={`${logo} h-7 w-auto`} />
    </div>
  )
}
