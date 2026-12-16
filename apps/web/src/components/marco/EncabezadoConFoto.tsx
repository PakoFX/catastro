import type { ReactNode } from 'react'

import foto from '@/assets/portada-escolleras.webp'

/** Encabezado guinda con la foto de la ciudad a la derecha: el de las fichas de trámites y de «Agregar predios». */
export function EncabezadoConFoto({ titulo, descripcion }: { titulo: string; descripcion: ReactNode }) {
  return (
    <header className="relative isolate overflow-hidden rounded-2xl border-b-4 border-progress bg-brand-wine px-5 py-4 text-white sm:px-8 sm:py-5 lg:px-10">
      <img src={foto} alt="" className="absolute inset-y-0 right-0 -z-20 size-full object-cover object-[75%_center] opacity-45 sm:w-2/3 sm:opacity-80" />
      <div aria-hidden className="absolute inset-0 -z-10 bg-brand-wine/75 sm:bg-transparent sm:bg-linear-to-r sm:from-brand-wine sm:via-brand-wine sm:to-brand-wine/35" />
      <h1 className="font-serif text-3xl leading-tight font-bold sm:text-h1">{titulo}</h1>
      <p className="mt-1 max-w-3xl text-b1 sm:mt-2">{descripcion}</p>
    </header>
  )
}
