import { Link } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import type { ReactNode } from 'react'

import foto from '@/assets/coatzacoalcos-aereo.webp'

/**
 * Marco de las pantallas de «Agregar predios» (alta, vincular, cambio de propietario): regresar a «Mis predios», el
 * encabezado de la página de trámites y el formulario en una tarjeta de ancho cómodo para leer en el teléfono.
 */
export function PaginaAccionPredio({ titulo, descripcion, children }: { titulo: string; descripcion: ReactNode; children: ReactNode }) {
  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-5 px-4 pt-4 pb-9 sm:gap-8 sm:px-6 sm:pt-5 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-2 sm:gap-3">
        <Link to="/mis-predios"
          className="inline-flex min-h-12 w-fit items-center gap-2 rounded-md text-b1 font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
          <ArrowLeft className="size-5" aria-hidden /> Volver a Mis predios
        </Link>
        <header className="relative isolate overflow-hidden rounded-2xl border-b-4 border-progress bg-brand-wine px-5 py-5 text-white sm:px-8 sm:py-8 lg:px-10">
          <img src={foto} alt="" className="absolute inset-y-0 right-0 -z-20 size-full object-cover object-center opacity-45 sm:w-2/3 sm:opacity-80" />
          <div aria-hidden className="absolute inset-0 -z-10 bg-brand-wine/75 sm:bg-transparent sm:bg-linear-to-r sm:from-brand-wine sm:via-brand-wine sm:to-brand-wine/35" />
          <h1 className="font-serif text-3xl leading-tight font-bold sm:text-h0">{titulo}</h1>
          <p className="mt-2 max-w-2xl text-b1 sm:mt-3">{descripcion}</p>
        </header>
      </div>
      <section aria-label={titulo} className="mx-auto w-full max-w-3xl min-w-0 rounded-2xl border border-border bg-card p-4 shadow-sm sm:p-6 lg:p-8">
        {children}
      </section>
    </div>
  )
}
