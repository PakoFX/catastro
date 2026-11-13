import { z } from 'zod'

/** Ajustes de accesibilidad del visitante (solo en su navegador). */
const esquema = z.object({
  texto: z.enum(['normal', 'grande', 'muy-grande']).catch('normal'),
  tema: z.enum(['claro', 'oscuro']).catch('claro'),
})
export type Preferencias = z.infer<typeof esquema>

const CLAVE = 'catastro.preferencias'
const TAMANOS = { normal: '100%', grande: '112.5%', 'muy-grande': '125%' } as const

export function leerPreferencias(): Preferencias {
  let guardado: unknown = {}
  try {
    guardado = JSON.parse(localStorage.getItem(CLAVE) ?? '{}')
  } catch {
    // Almacenamiento bloqueado o dato corrupto: se usan los valores por omisión.
  }
  const p = esquema.safeParse(guardado)
  const oscuroSistema = window.matchMedia?.('(prefers-color-scheme: dark)').matches
  return p.success ? p.data : { texto: 'normal', tema: oscuroSistema ? 'oscuro' : 'claro' }
}

export function aplicarPreferencias(p: Preferencias) {
  const raiz = document.documentElement
  raiz.style.fontSize = TAMANOS[p.texto]
  raiz.classList.toggle('dark', p.tema === 'oscuro')
  try {
    localStorage.setItem(CLAVE, JSON.stringify(p))
  } catch {
    // Sin almacenamiento: el ajuste dura lo que dure la pestaña.
  }
}
