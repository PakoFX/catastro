import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState } from 'react'

import { DialogoAlta } from '@/components/predios/DialogoAlta'
import { DialogoCompra } from '@/components/predios/DialogoCompra'
import { DialogoVincular } from '@/components/predios/DialogoVincular'
import { DialogoAltaDeOtro } from '@/components/predios/PrediosAjenos'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import type { DetalleTramiteOutput, MiPredioOutput } from '@/lib/api/modelos'
import type { AccionPredio } from '@/lib/asistente'

/** Acciones generales de «Mis predios»: dar de alta, comprar y vincular. Cada botón aparece según el permiso. */
export function AccionesMisPredios({
  rol,
  permisos,
  abrir,
  onAbierta,
  onSolicitado,
  onVinculado,
}: {
  rol: string
  permisos: string[]
  /** #955: la acción que llega del asistente y se abre sola, una vez. */
  abrir?: AccionPredio
  onAbierta?: () => void
  onSolicitado: (t: DetalleTramiteOutput) => void
  onVinculado: (p: MiPredioOutput) => void
}) {
  // Se guarda y se quita de la URL: recargar o regresar no la vuelve a abrir. Cada pedido lleva su número para
  // abrir el diálogo también cuando la persona ya estaba en «Mis predios» (el asistente solo cambia la URL).
  const [pedida, setPedida] = useState(abrir ? { accion: abrir, n: 1 } : undefined)
  const montado = useRef(false)
  useEffect(() => {
    if (abrir && montado.current) setPedida((p) => ({ accion: abrir, n: (p?.n ?? 0) + 1 }))
    montado.current = true
    if (abrir) onAbierta?.()
  }, [abrir, onAbierta])
  const abre = (accion: AccionPredio) => ({ key: pedida?.accion === accion ? pedida.n : 0, abiertoAlInicio: pedida?.accion === accion })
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
      {/* #773: el menú no pasa del ancho de la pantalla y los botones bajan de renglón en vez de cortarse. */}
      <div className="absolute top-full left-0 mt-2 grid max-h-[calc(100dvh-13rem)] w-96 max-w-[calc(100vw-1.5rem)] gap-2 overflow-y-auto rounded-lg border bg-card p-3 shadow-md lg:inset-auto lg:right-0 lg:bottom-full lg:mb-2 [&>button]:h-auto [&>button]:min-h-12 [&>button]:justify-start [&>button]:px-4 [&>button]:py-2 [&>button]:text-left [&>button]:whitespace-normal">
        {puedeVincular && <>
          <p className="text-sd text-muted-foreground">
            {probada && rol !== 'MOR'
              ? // #959: un ciudadano solo vincula predios a su nombre.
                'Tus predios del padrón ya aparecen solos porque validaste tu identidad. Si falta uno a tu nombre, vincúlalo con tu CURP o RFC y el folio de su último recibo predial.'
              : probada
              ? 'Tus predios del padrón ya aparecen solos porque validaste tu identidad. Vincula aquí solo el predio de otra persona: le pediremos que lo acepte desde su cuenta.'
              : 'Si ya está a tu nombre en el padrón, valida tu identidad en «Mi identidad» y aparecerá solo. Si tienes el último recibo predial, vincúlalo ahora con la CURP o RFC del propietario y el folio.'}
          </p>
          <DialogoVincular probada={probada} ajenos={rol === 'MOR'} {...abre('vincular')} onVinculado={onVinculado} />
        </>}
        {puedeAlta && (
          <>
            <p className="mt-1 text-sd text-muted-foreground">Si aún no está en el padrón, prepara el domicilio, la ubicación y la superficie de la escritura para solicitar el alta.</p>
            <DialogoAlta {...abre('alta')} onSolicitado={onSolicitado} />
            <p className="mt-1 text-sd text-muted-foreground">Si está registrado a nombre de otra persona y lo adquiriste por compra, donación, herencia o sentencia, ten a la mano la clave catastral de 22 dígitos.</p>
            <DialogoCompra {...abre('compra')} onSolicitado={onSolicitado} />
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
