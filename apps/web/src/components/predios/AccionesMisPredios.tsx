import { DialogoAlta } from '@/components/predios/DialogoAlta'
import { DialogoCompra } from '@/components/predios/DialogoCompra'
import { DialogoVincular } from '@/components/predios/DialogoVincular'
import { DialogoAltaDeOtro } from '@/components/predios/PrediosAjenos'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'

/** Acciones generales de «Mis predios»: dar de alta, comprar y vincular. Cada botón aparece según el permiso. */
export function AccionesMisPredios({
  rol,
  permisos,
  onSolicitado,
  onVinculado,
}: {
  rol: string
  permisos: string[]
  onSolicitado: (t: DetalleTramiteOutput) => void
  onVinculado: (p: MiPredioOutput) => void
}) {
  const puedeAlta = permisos.includes('tramite:solicitar:propios')
  const puedeVincular = permisos.includes('predio:vincular:propios')

  return (
    <div className="flex flex-wrap gap-3">
      {puedeAlta && (
        <>
          <DialogoAlta onSolicitado={onSolicitado} />
          <DialogoCompra onSolicitado={onSolicitado} />
          {rol === 'MOR' && <DialogoAltaDeOtro onSolicitado={onSolicitado} />}
        </>
      )}
      {puedeVincular && <DialogoVincular onVinculado={onVinculado} />}
    </div>
  )
}
