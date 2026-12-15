import { Link } from '@tanstack/react-router'
import { ArrowLeft } from 'lucide-react'
import type { ReactNode } from 'react'

import foto from '@/assets/coatzacoalcos-aereo.webp'

/**
 * Marco de las pantallas de «Agregar predios» (alta, vincular, cambio de propietario): regresar a «Mis predios», el
 * encabezado de la página de trámites, más bajo para que el formulario se vea sin desplazarse, y el formulario en una
 * tarjeta que aprovecha el ancho: el alta (con mapa) usa todo; vincular y cambio de propietario, dos columnas.
 */
export function PaginaAccionPredio({
  titulo,
  descripcion,
  amplia = false,
  children,
}: {
  titulo: string
  descripcion: ReactNode
  /** Sin tope de ancho: la pantalla del alta, con el mapa grande. */
  amplia?: boolean
  children: ReactNode
}) {
  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-4 px-4 pt-3 pb-9 sm:gap-5 sm:px-6 sm:pt-4 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-1 sm:gap-2">
        <Link to="/mis-predios"
          className="inline-flex min-h-12 w-fit items-center gap-2 rounded-md text-b1 font-semibold text-primary underline-offset-4 hover:underline focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring">
          <ArrowLeft className="size-5" aria-hidden /> Volver a Mis predios
        </Link>
        <header className="relative isolate overflow-hidden rounded-2xl border-b-4 border-progress bg-brand-wine px-5 py-4 text-white sm:px-8 sm:py-5 lg:px-10">
          <img src={foto} alt="" className="absolute inset-y-0 right-0 -z-20 size-full object-cover object-center opacity-45 sm:w-2/3 sm:opacity-80" />
          <div aria-hidden className="absolute inset-0 -z-10 bg-brand-wine/75 sm:bg-transparent sm:bg-linear-to-r sm:from-brand-wine sm:via-brand-wine sm:to-brand-wine/35" />
          <h1 className="font-serif text-3xl leading-tight font-bold sm:text-h1">{titulo}</h1>
          <p className="mt-1 max-w-3xl text-b1 sm:mt-2">{descripcion}</p>
        </header>
      </div>
      <section aria-label={titulo} className={`mx-auto w-full min-w-0 ${amplia ? '' : 'max-w-6xl '}rounded-2xl border border-border bg-card p-4 shadow-sm sm:p-6 lg:p-8`}>
        {children}
      </section>
    </div>
  )
}
