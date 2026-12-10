import 'maplibre-gl/dist/maplibre-gl.css'

import maplibregl from 'maplibre-gl'
import { useEffect, useRef, useState } from 'react'

import { CENTRO, ESTILO, LIMITES, pintarCartografia, verFondo } from '@/components/mapa/estilo'
import { Button } from '@/components/ui/button'
import type { Vertice } from '@/lib/ordenes'
import { colorDeToken, useTemaOscuro } from '@/lib/tema'

export function SelectorPunto({
  value,
  onChange,
  caja,
  ...accesibilidad
}: {
  value: Vertice | null
  onChange: (punto: Vertice | null) => void
  caja?: number[]
  id?: string
  'aria-describedby'?: string
  'aria-invalid'?: boolean
}) {
  // Estado y no ref: dentro del diálogo el contenedor llega después del primer efecto. El ref va después de las
  // props de FormControl, que también traen uno.
  const [nodo, setNodo] = useState<HTMLDivElement | null>(null)
  const marcador = useRef<maplibregl.Marker>(null)
  const [mapa, setMapa] = useState<maplibregl.Map>()
  const [sinMapa, setSinMapa] = useState(false)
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
        scrollZoom: false,
        attributionControl: { compact: true },
      })
    } catch {
      setSinMapa(true)
      return
    }
    m.addControl(new maplibregl.NavigationControl({ showCompass: false }), 'top-right')
    // #523: MapLibre despliega los créditos compactos al llenarlos y, en este mapa de 224 px, tapan la mitad.
    // Se pliegan la primera vez que aparecen; siguen a un clic en la «i».
    const plegarCreditos = () => {
      const creditos = nodo.querySelector('.maplibregl-ctrl-attrib.maplibregl-compact-show')
      if (!creditos) return
      creditos.classList.remove('maplibregl-compact-show')
      m.off('styledata', plegarCreditos)
      m.off('sourcedata', plegarCreditos)
    }
    m.on('styledata', plegarCreditos)
    m.on('sourcedata', plegarCreditos)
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
    verFondo(mapa, 'plano')
    pintarCartografia(mapa, 'plano')
  }, [mapa, oscuro])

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
      <div className="relative h-56 overflow-hidden rounded-md border bg-muted">
        <div {...accesibilidad} ref={setNodo} className="size-full" role="region" aria-label="Mapa para marcar tu terreno" />
        {sinMapa && <p role="status" className="absolute inset-0 grid place-items-center p-4 text-center text-sd">El mapa no está disponible.</p>}
      </div>
      <Button type="button" variant="outline" className="justify-self-start" disabled={!value} onClick={() => onChange(null)}>
        Quitar punto
      </Button>
    </>
  )
}
