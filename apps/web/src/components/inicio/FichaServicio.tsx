import type { LucideIcon } from 'lucide-react'
import type { ReactNode } from 'react'

import escudo from '@/assets/ficha-escudo.webp'
import motivo from '@/assets/ficha-motivo-coatza.webp'
import roseton from '@/assets/ficha-roseton.webp'
import { cn } from '@/lib/utils'

const motivos = { escudo, motivo, roseton }

export function FichaServicio({ titulo, descripcion, icono: Icono, foto, fondo, enlace }: {
  titulo: string
  descripcion: string
  icono: LucideIcon
  foto: string
  fondo: keyof typeof motivos
  enlace: ReactNode
}) {
  const dorado = fondo === 'escudo'

  return (
    <article className="grid lg:grid-cols-2">
      <div className={cn(
        'relative isolate grid min-h-[24rem] place-items-center overflow-hidden px-6 py-10 text-white sm:px-12 lg:min-h-[clamp(24rem,24.2vw,32rem)]',
        dorado ? 'bg-ficha-dorado dark:bg-(--snd-dorado-950)' : 'bg-ficha-guinda lg:order-last dark:bg-(--snd-pguinda-950)',
      )}>
        <img src={motivos[fondo]} alt="" loading="lazy" className={cn(
          'pointer-events-none absolute top-1/2 -z-10 max-w-none -translate-y-1/2 grayscale contrast-[4] invert mix-blend-multiply dark:opacity-10 dark:invert-0 dark:mix-blend-screen',
          dorado ? 'right-[75%] w-[clamp(19rem,19vw,24rem)] opacity-25' : 'left-[60%] w-[clamp(25rem,35vw,42rem)] opacity-30',
        )} />
        <div className="mx-auto flex w-full max-w-[37rem] flex-col gap-3">
          <Icono aria-hidden className="mx-auto mb-1 size-20 sm:size-28" strokeWidth={1} />
          <h3 className="text-[clamp(1.65rem,2vw,2rem)] leading-tight font-bold">{titulo}</h3>
          <p className="text-[1.5rem] leading-[1.12]">{descripcion}</p>
          <div className={cn(
            'mt-1 self-center [&>a]:inline-flex [&>a]:h-11 [&>a]:w-47 [&>a]:items-center [&>a]:justify-center [&>a]:rounded-[10px] [&>a]:text-lg [&>a]:font-medium [&>a]:transition-colors [&>a]:focus-visible:outline-2 [&>a]:focus-visible:outline-offset-4 [&>a]:focus-visible:outline-white dark:[&>a]:bg-(--snd-dorado-300) dark:[&>a]:text-ink dark:[&>a]:text-shadow-none dark:[&>a:hover]:bg-(--snd-dorado-400)',
            dorado ? '[&>a]:bg-ficha-boton-guinda [&>a:hover]:bg-brand-wine' : '[&>a]:bg-ficha-dorado [&>a]:text-shadow-[0_1px_2px_var(--snd-dorado-900)] [&>a:hover]:bg-ficha-dorado/90',
          )}>
            {enlace}
          </div>
        </div>
      </div>
      <div className="relative aspect-[2/1] bg-ficha-guinda lg:aspect-auto dark:bg-(--snd-pguinda-950)">
        <img src={foto} alt="" loading="lazy" className="absolute inset-0 size-full object-cover dark:brightness-75" />
      </div>
    </article>
  )
}
