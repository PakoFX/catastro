import { Link } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import type { ReactNode } from 'react'

import { EncabezadoConFoto } from '@/components/marco/EncabezadoConFoto'

/**
 * Marco de las pantallas de «Agregar predios» (alta, vincular, cambio de propietario): regresar a «Mis predios», el
 * encabezado de la página de trámites, más bajo para que el formulario se vea sin desplazarse, y el formulario en una
 * tarjeta del mismo ancho que el encabezado, para que las orillas coincidan.
 */
export function PaginaAccionPredio({
  titulo,
  descripcion,
  children,
}: {
  titulo: string
  descripcion: ReactNode
  children: ReactNode
}) {
  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-4 px-4 pt-3 pb-9 sm:gap-5 sm:px-6 sm:pt-4 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-1 sm:gap-2">
        <Link to="/mis-predios"
          className="inline-flex min-h-12 w-fit items-center gap-2 rounded-md text-b1 font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
          <ArrowLeft className="size-5" aria-hidden /> Volver a Mis predios
        </Link>
        <EncabezadoConFoto titulo={titulo} descripcion={descripcion} />
      </div>
      <section aria-label={titulo} className="w-full min-w-0 rounded-2xl border border-border bg-card p-4 shadow-sm sm:p-6 lg:p-8">
        {children}
      </section>
    </div>
  )
}
