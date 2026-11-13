import { type ClassValue, clsx } from 'clsx'
import { extendTailwindMerge } from 'tailwind-merge'

// Los tamaños de theme.css (`text-sd`, `text-cta`…) son font-size; sin esto twMerge los
// confunde con colores y `text-sd text-destructive` pierde el tamaño (y el formulario brinca).
const twMerge = extendTailwindMerge({
  extend: { theme: { text: ['h0', 'h1', 'h2', 'sh0', 'sh1', 'b1', 'cta', 'sd'] } },
})

/** Mezcla utilidades de Tailwind resolviendo conflictos (la última gana). */
export function cn(...entradas: ClassValue[]) {
  return twMerge(clsx(entradas))
}
