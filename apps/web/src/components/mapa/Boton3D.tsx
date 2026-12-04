import type maplibregl from 'maplibre-gl'
import { useEffect, useState } from 'react'

import { INCLINACION_3D } from './vista3d'

/** Inclina la cámara para ver los volúmenes (RF-MAP-07) y la regresa a vista desde arriba. */
export function Boton3D({ mapa }: { mapa?: maplibregl.Map }) {
  const [inclinado, setInclinado] = useState(false)

  useEffect(() => {
    if (!mapa) return
    const leer = () => setInclinado(mapa.getPitch() > INCLINACION_3D)
    leer()
    mapa.on('pitch', leer)
    return () => {
      mapa.off('pitch', leer)
    }
  }, [mapa])

  return (
    <button
      type="button"
      aria-pressed={inclinado}
      aria-label="Vista 3D"
      title={inclinado ? 'Ver desde arriba' : 'Inclinar para ver en 3D'}
      disabled={!mapa}
      onClick={() => mapa?.easeTo({ pitch: inclinado ? 0 : 60, bearing: inclinado ? 0 : mapa.getBearing(), duration: matchMedia('(prefers-reduced-motion: reduce)').matches ? 0 : 800 })}
      className="rounded-sm border border-border bg-background px-3 py-1.5 text-sd font-semibold shadow-sm aria-pressed:bg-primary aria-pressed:text-primary-foreground"
    >
      3D
    </button>
  )
}
