import { CircleCheck, RefreshCw } from 'lucide-react'

import { Button } from '@/components/ui/button'
import type { PagoTramiteOutput } from '@/lib/api/modelos'

import { EnlaceRecibo } from './EnlaceRecibo'

/**
 * Pago confirmado y su recibo oficial. Si el recibo tarda más que el tope, se deja de preguntar y se ofrece
 * «Volver a consultar». El aviso mide lo que su texto: antes reservaba tres renglones y dejaba un hueco bajo «Pago confirmado.».
 */
export function PagoConfirmado({
  folio,
  tipoTramite,
  recibo,
  reciboEnLista = false,
  esperaAgotada,
  onVolverAConsultar,
}: {
  folio: string
  tipoTramite: string
  recibo: PagoTramiteOutput['recibo']
  reciboEnLista?: boolean
  esperaAgotada: boolean
  onVolverAConsultar: () => void
}) {
  const tarda = esperaAgotada && !recibo
  let mensaje = 'Pago confirmado.'
  if (tipoTramite === 'alta') mensaje = 'Pago confirmado. Consulta el avance del trazo y la autorización de tu plano.'
  if (tipoTramite === 'cedula') mensaje = 'Pago confirmado. El Gestor continúa con la captura de tu cédula.'
  if (tipoTramite === 'no_adeudo') mensaje = 'Pago confirmado. Tu trámite pasa a firma.'
  return (
    <>
      <div data-slot="pago-confirmado" className="flex items-start gap-3 rounded-md bg-success-bg p-4 text-success-fg">
        <CircleCheck aria-hidden className="mt-0.5 size-5 shrink-0" />
        {/* En teléfono el texto más largo ocupa tres renglones: se reservan para que nada brinque al cambiar. */}
        <p role="status" className="max-sm:min-h-[3lh]">{tarda ? 'Tu pago ya quedó. El recibo está tardando.' : mensaje}</p>
      </div>
      {tarda ? (
        <Button variant="outline" className="self-start" onClick={onVolverAConsultar}>
          <RefreshCw aria-hidden /> Volver a consultar
        </Button>
      ) : !reciboEnLista && (
        <EnlaceRecibo folio={folio} recibo={recibo} />
      )}
    </>
  )
}
