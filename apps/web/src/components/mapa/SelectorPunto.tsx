import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { plegarCreditos } from '@/components/mapa/creditos'
import { Simbologia } from '@/components/mapa/Simbologia'
import { type Base, CENTRO, ESTILO, LIMITES, pintarCartografia, verFondo } from '@/components/mapa/estilo'
import { Button } from '@/components/ui/button'
import type { Vertice } from '@/lib/ordenes'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

export function SelectorPunto({
  value,
  onChange,
  caja,
  alto = 'h-56',
  ...accesibilidad
}: {
  value: Vertice | null
  onChange: (punto: Vertice | null) => void
  caja?: number[]
  /** Clases de altura del mapa; por omisión 14 rem. */
  alto?: string
  id?: string
  'aria-describedby'?: string
  'aria-invalid'?: boolean
}) {
  // Estado y no ref: el contenedor puede llegar después del primer efecto. El ref va después de las
  // props de FormControl, que también traen uno.
  const [nodo, setNodo] = useState<HTMLDivElement | null>(null)
  const marcador = useRef<maplibregl.Marker>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [sinMapa, setSinMapa] = useState(false)
  // Con el satelital se reconoce el terreno por el techo o el patio, no solo por la manzana.
  const [base, setBase] = useState<Base>('plano')
  const oscuro = useTemaOscuro()
  const avisar = useRef(onChange)
  avisar.current = onChange

  useEffect(() => {
    if (!nodo) return
    let m: maplibregl.Map
    try {
      m = new maplibregl.Map({
        container: nodo,
        style: ESTILO,
        center: CENTRO,
        zoom: 13,
        ...LIMITES,
        // La rueda acerca el mapa, como en cualquier mapa: ya no va en un diálogo chico, tiene su pantalla.
        attributionControl: { compact: true },
      })
    } catch {
      setSinMapa(true)
      return
    }
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    // #523: en el teléfono los créditos tapan buena parte del mapa; se pliegan siempre.
    plegarCreditos(m, Infinity)
    m.on('style.load', () => setMapa(m))
    m.on('click', ({ lngLat }) => {
      if (m.getMaxBounds()?.contains(lngLat)) avisar.current(lngLat.toArray())
    })
    return () => {
      marcador.current?.remove()
      marcador.current = null
      m.remove()
    }
  }, [nodo])

  useEffect(() => {
    if (!mapa) return
    verFondo(mapa, base)
    pintarCartografia(mapa, base)
  }, [mapa, base, oscuro])

  useEffect(() => {
    if (!mapa || caja?.length !== 4) return
    const [oeste, sur, este, norte] = caja
    if (oeste === undefined || sur === undefined || este === undefined || norte === undefined) return
    mapa.fitBounds([[oeste, sur], [este, norte]], { padding: 24, maxZoom: 17, duration: 0 })
  }, [mapa, caja])

  useEffect(() => {
    if (!mapa) return
    if (!value) {
      marcador.current?.remove()
      marcador.current = null
      return
    }
    if (marcador.current) {
      marcador.current.setLngLat(value)
    } else {
      marcador.current = new maplibregl.Marker({ color: colorDeToken('--primary') }).setLngLat(value).addTo(mapa)
      marcador.current.getElement().setAttribute('aria-label', 'Punto de tu terreno')
    }
  }, [mapa, value])

  return (
    <>
      <div className={`relative ${alto} overflow-hidden rounded-md border bg-muted`}>
        <div {...accesibilidad} ref={setNodo} className="size-full" role="region" aria-label="Mapa para marcar tu terreno" />
        {!sinMapa && (
          // El mismo selector de fondo que «Mis predios»; arriba a la izquierda, porque a la derecha van los de acercar.
          <div role="group" aria-label="Fondo del mapa" className="absolute top-2.5 left-2.5 flex overflow-hidden rounded-sm border border-border bg-background shadow-sm">
            {(['plano', 'satelite'] as const).map((b) => (
              <button
                key={b}
                type="button"
                aria-pressed={base === b}
                onClick={() => setBase(b)}
                className="min-h-11 px-3 py-1.5 text-sd font-semibold text-muted-foreground hover:bg-accent hover:text-accent-foreground aria-pressed:bg-primary aria-pressed:text-primary-foreground"
              >
                {b === 'plano' ? 'Plano' : 'Satelital'}
              </button>
            ))}
          </div>
        )}
        {sinMapa && <p role="status" className="absolute inset-0 grid place-items-center p-4 text-center text-sd">El mapa no está disponible.</p>}
      </div>
      {!sinMapa && <Simbologia base={base} vista="punto" />}
      <Button type="button" variant="outline" className="justify-self-start" disabled={!value} onClick={() => onChange(null)}>
        Quitar punto
      </Button>
    </>
  )
}
