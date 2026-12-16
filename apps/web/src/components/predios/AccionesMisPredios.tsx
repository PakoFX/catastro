import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { DialogoAltaDeOtro } from '@/components/predios/PrediosAjenos'
import { Button } from '@/components/ui/button'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/**
 * Acciones generales de «Mis predios»: vincular, dar de alta y cambio de propietario. Cada botón aparece según el
 * permiso y abre su propia pantalla, cómoda en el teléfono.
 */
export function AccionesMisPredios({
  rol,
  permisos,
  onSolicitado,
}: {
  rol: string
  permisos: string[]
  onSolicitado: (t: DetalleTramiteOutput) => void
}) {
  const puedeAlta = permisos.includes('tramite:solicitar:propios')
  const puedeVincular = permisos.includes('predio:vincular:propios')
  // #855: con la identidad probada, los predios del padrón a su nombre ya aparecen solos; vincular es para los de otra persona.
  const probada = useQuery({ ...getMiIdentidadQueryOptions(), enabled: puedeVincular }).data?.data.probada

  if (!puedeAlta && !puedeVincular) return null

  return (
    <details className="absolute top-16 left-3 z-20 lg:inset-auto lg:right-4 lg:bottom-10">
      <summary className="cursor-pointer rounded-lg border border-transparent bg-primary px-4 py-3 text-sm font-semibold text-primary-foreground shadow-md hover:bg-primary/90 focus-visible:outline-2 focus-visible:outline-ring">
        Agregar predios
      </summary>
      {/* #773: el menú no pasa del ancho de la pantalla y los botones bajan de renglón en vez de cortarse. #1128: al
          elegir una opción se cierra; si no, seguía abierto sobre el mapa al regresar. */}
      <div onClick={(e) => { if ((e.target as HTMLElement).closest('a')) e.currentTarget.closest('details')?.removeAttribute('open') }}
        className="absolute top-full left-0 mt-2 grid max-h-[calc(100dvh-13rem)] w-96 max-w-[calc(100vw-1.5rem)] gap-2 overflow-y-auto rounded-lg border bg-card p-3 shadow-md lg:inset-auto lg:right-0 lg:bottom-full lg:mb-2 [&>button]:h-auto [&>button]:min-h-12 [&>button]:justify-start [&>button]:px-4 [&>button]:py-2 [&>button]:text-left [&>button]:whitespace-normal [&>a]:h-auto [&>a]:min-h-12 [&>a]:justify-start [&>a]:px-4 [&>a]:py-2 [&>a]:text-left [&>a]:whitespace-normal">
        {puedeVincular && <>
          <p className="text-sd text-muted-foreground">
            {probada && rol !== 'MOR'
              ? // #959: un ciudadano solo vincula predios a su nombre.
                'Tus predios del padrón ya aparecen solos porque validaste tu identidad. Si falta uno a tu nombre, vincúlalo con el folio de su último recibo predial.'
              : probada
              ? 'Tus predios del padrón ya aparecen solos porque validaste tu identidad. Vincula aquí solo el predio de otra persona: le pediremos que lo acepte desde su cuenta.'
              : 'Si ya está a tu nombre en el padrón, valida tu identidad en «Mi identidad» y aparecerá solo. Si tienes el último recibo predial, vincúlalo ahora con la CURP o RFC del propietario y el folio.'}
          </p>
          <Button asChild><Link to="/mis-predios/vincular">Vincular predio</Link></Button>
        </>}
        {puedeAlta && (
          <>
            <p className="mt-1 text-sd text-muted-foreground">Si aún no está en el padrón, prepara el domicilio, la ubicación y la superficie de la escritura para solicitar el alta.</p>
            <Button variant="outline" asChild><Link to="/mis-predios/alta">Agregar solicitud de predio</Link></Button>
            <p className="mt-1 text-sd text-muted-foreground">Si está registrado a nombre de otra persona y lo adquiriste por compra, donación, herencia o sentencia, ten a la mano la clave catastral de 22 dígitos.</p>
            <Button variant="outline" asChild><Link to="/mis-predios/cambio-propietario">Cambio de propietario</Link></Button>
            {rol === 'MOR' && <>
              <p className="mt-1 text-sd text-muted-foreground">Si representas a otra persona y su predio aún no está registrado, prepara sus datos y el instrumento público o la carta poder notariada.</p>
              <DialogoAltaDeOtro onSolicitado={onSolicitado} />
            </>}
          </>
        )}
      </div>
    </details>
  )
}
