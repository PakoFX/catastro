import { useSyncExternalStore } from 'react'

/** `true` mientras `<html>` tenga `.dark` (lo aplica la preferencia de tema oscuro). */
export function useTemaOscuro() {
  return useSyncExternalStore(
    (avisar) => {
      const o = new MutationObserver(avisar)
      o.observe(document.documentElement, { attributes: true, attributeFilter: ['class'] })
      return () => o.disconnect()
    },
    () => document.documentElement.classList.contains('dark'),
  )
}

/**
 * Valor `rgb()` de un token de theme.css, para pintar donde no llegan las clases (canvas de MapLibre).
 * Los tokens están en oklch; el canvas los convierte a sRGB.
 */
export function colorDeToken(token: string) {
  const valor = getComputedStyle(document.documentElement).getPropertyValue(token).trim()
  const ctx = document.createElement('canvas').getContext('2d', { willReadFrequently: true })
  if (!ctx || !valor) return '#808080'
  ctx.fillStyle = valor
  ctx.fillRect(0, 0, 1, 1)
  const [r, g, b] = ctx.getImageData(0, 0, 1, 1).data
  return `rgb(${r}, ${g}, ${b})`
}

/** Igual que `colorDeToken` pero en `#rrggbb` (Terra Draw solo acepta hex). */
export function hexDeToken(token: string): `#${string}` {
  const [r, g, b] = colorDeToken(token).match(/\d+/g)?.map(Number) ?? [128, 128, 128]
  return `#${[r, g, b].map((n = 128) => n.toString(16).padStart(2, '0')).join('')}`
}
