import { Pause, Play } from 'lucide-react'
import { useEffect, useState } from 'react'

import escolleras from '@/assets/portada-escolleras.webp'
import aerea from '@/assets/coatzacoalcos-aereo.webp'
import faro from '@/assets/banner-tramites-faro.webp'
import escollera from '@/assets/banner-ayuda-escollera.webp'
import ciudad from '@/assets/banner-verificar-coatzacoalcos.webp'
import { useConsultaMedios } from '@/lib/pantalla'
import { cn } from '@/lib/utils'

/** #1145: fotos de Coatzacoalcos detrás de la portada. La primera es la que se carga de inmediato. */
const FOTOS = [
  { src: escolleras, nombre: 'Las escolleras desde el aire', posicion: 'object-[70%_center]' },
  { src: aerea, nombre: 'Coatzacoalcos desde el aire', posicion: 'object-[center_55%]' },
  { src: faro, nombre: 'El faro de la escollera al atardecer', posicion: 'object-center' },
  { src: escollera, nombre: 'La punta de la escollera', posicion: 'object-center' },
  { src: ciudad, nombre: 'Coatzacoalcos y su río', posicion: 'object-[center_60%]' },
] as const

const CADA_MS = 7000

/**
 * Pasa sola cada 7 s, con un botón para pausar y puntos para elegir foto. Con «reducir movimiento» empieza en pausa.
 * Las demás fotos se piden hasta que la primera ya se ve, para no hacer más lenta la portada.
 */
export function CarruselPortada() {
  const reducir = useConsultaMedios('(prefers-reduced-motion: reduce)')
  const [actual, setActual] = useState(0)
  const [pausado, setPausado] = useState<boolean | null>(null)
  const [primeraLista, setPrimeraLista] = useState(false)
  const detenido = pausado ?? reducir

  useEffect(() => {
    if (detenido || !primeraLista) return
    const t = window.setInterval(() => setActual((i) => (i + 1) % FOTOS.length), CADA_MS)
    return () => window.clearInterval(t)
  }, [detenido, primeraLista])

  return (
    <>
      {FOTOS.map((f, i) =>
        i === 0 || primeraLista ? (
          <img
            key={f.src}
            src={f.src}
            alt=""
            aria-hidden
            fetchPriority={i === 0 ? 'high' : 'low'}
            onLoad={i === 0 ? () => setPrimeraLista(true) : undefined}
            className={cn(
              'absolute inset-0 -z-20 size-full object-cover transition-opacity duration-1000 motion-reduce:transition-none',
              f.posicion,
              i === actual ? 'opacity-100' : 'opacity-0',
            )}
          />
        ) : null,
      )}
      <div className="absolute top-4 right-4 z-10 flex items-center gap-3 rounded-full bg-black/35 px-3 py-1.5 backdrop-blur-sm sm:right-6">
        <div className="flex items-center gap-1.5" role="group" aria-label="Fotos de la portada">
          {FOTOS.map((f, i) => (
            <button
              key={f.src}
              type="button"
              onClick={() => setActual(i)}
              aria-label={f.nombre}
              aria-current={i === actual}
              className="grid size-6 place-items-center rounded-full focus-visible:outline-2 focus-visible:outline-white"
            >
              <span className={cn('block size-2 rounded-full bg-white/50 transition-all', i === actual && 'w-5 bg-white')} />
            </button>
          ))}
        </div>
        <button
          type="button"
          onClick={() => setPausado(!detenido)}
          aria-label={detenido ? 'Pasar las fotos' : 'Pausar las fotos'}
          className="grid size-8 place-items-center rounded-full text-white hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-white"
        >
          {detenido ? <Play className="size-4" aria-hidden /> : <Pause className="size-4" aria-hidden />}
        </button>
      </div>
    </>
  )
}
