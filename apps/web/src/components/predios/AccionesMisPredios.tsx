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

  if (!puedeAlta && !puedeVincular) return null

  return (
    <details className="absolute top-16 left-3 z-20 lg:inset-auto lg:right-4 lg:bottom-10">
      <summary className="cursor-pointer rounded-lg border border-transparent bg-primary px-4 py-3 text-sm font-semibold text-primary-foreground shadow-md hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-ring">
        Agregar predios
      </summary>
      <div className="absolute top-full left-0 mt-2 grid w-64 gap-2 rounded-lg border bg-card p-3 shadow-md lg:inset-auto lg:right-0 lg:bottom-full lg:mb-2 [&>button]:justify-start">
        {puedeAlta && (
          <>
            <DialogoAlta onSolicitado={onSolicitado} />
            <DialogoCompra onSolicitado={onSolicitado} />
            {rol === 'MOR' && <DialogoAltaDeOtro onSolicitado={onSolicitado} />}
          </>
        )}
        {puedeVincular && <DialogoVincular onVinculado={onVinculado} />}
      </div>
    </details>
  )
}
