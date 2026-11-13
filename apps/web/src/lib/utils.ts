import { type ClassValue, clsx } from 'clsx'
import { twMerge } from 'tailwind-merge'

/** Mezcla utilidades de Tailwind resolviendo conflictos (la última gana). */
export function cn(...entradas: ClassValue[]) {
  return twMerge(clsx(entradas))
}
