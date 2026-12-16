import type { ReactNode } from 'react'

import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { EncabezadoConFoto } from '@/components/marco/EncabezadoConFoto'
import { textoVolver, usePaginaAnterior } from '@/lib/pagina-anterior'

/**
 * Marco de las pantallas de «Agregar predios» (alta, vincular, cambio de propietario) y de los movimientos (fusión,
 * subdivisión, baja): regresar a la página de la que se llegó, el encabezado de la página de trámites, más bajo para
 * que el formulario se vea sin desplazarse, y el formulario en una tarjeta del mismo ancho que el encabezado, para que
 * las orillas coincidan.
 */
export function PaginaAccionPredio({
  titulo,
  descripcion,
  predioTramites,
  children,
}: {
  titulo: string
  descripcion: ReactNode
  /**
   * Si la pantalla trabaja sobre un predio (fusión, subdivisión, baja), abierta directo regresa a «Trámites del
   * predio» de ese predio en lugar de a «Mis predios».
   */
  predioTramites?: string
  children: ReactNode
}) {
  const anterior = usePaginaAnterior()
  const clase = 'min-h-12 gap-2 rounded-md text-b1 underline-offset-4 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring [&>svg]:size-5'

  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-4 px-4 pt-3 pb-9 sm:gap-5 sm:px-6 sm:pt-4 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-1 sm:gap-2">
        {/* Regresa con el historial a la página de la que se llegó y dice cuál; abierta directo, usa el respaldo. */}
        {predioTramites ? (
          <EnlaceRegreso to="/mis-predios/tramites" search={{ predio: predioTramites }}
            textoRegreso={textoVolver(anterior) ?? 'Regresar'} className={clase}>
            Volver a Trámites del predio
          </EnlaceRegreso>
        ) : (
          <EnlaceRegreso to="/mis-predios" textoRegreso={textoVolver(anterior) ?? 'Regresar'} className={clase}>
            Volver a Mis predios
          </EnlaceRegreso>
        )}
        <EncabezadoConFoto titulo={titulo} descripcion={descripcion} />
      </div>
      <section aria-label={titulo} className="w-full min-w-0 rounded-2xl border border-border bg-card p-4 shadow-sm sm:p-6 lg:p-8">
        {children}
      </section>
    </div>
  )
}
