import type maplibregl from 'maplibre-gl'

/** Hasta este ancho MapLibre ya usa la «i» compacta: los créditos no caben en un renglón. */
const ANCHO_CHICO = 640

/**
 * #523 y #649: MapLibre despliega los créditos compactos al llenarlos y no los pliega hasta que se arrastra el mapa;
 * en un mapa angosto tapan buena parte de él. Se pliegan la primera vez que aparecen si el mapa mide `ancho` o menos;
 * siguen a un clic en la «i».
 */
export function plegarCreditos(m: maplibregl.Map, ancho = ANCHO_CHICO) {
  const plegar = () => {
    const creditos = m.getContainer().querySelector('.maplibregl-ctrl-attrib.maplibregl-compact-show')
    if (!creditos) return
    if (m.getContainer().clientWidth <= ancho) creditos.classList.remove('maplibregl-compact-show')
    m.off('styledata', plegar)
    m.off('sourcedata', plegar)
  }
  m.on('styledata', plegar)
  m.on('sourcedata', plegar)
}
