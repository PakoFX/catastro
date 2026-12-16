import type { ParsedLocation } from '@tanstack/react-router'
import { expect, test } from 'vitest'

import { anotarDesdeDondeLlego, paginaAnteriorDe, textoVolver } from './pagina-anterior'

let llaves = 0
const pagina = (pathname: string, indice: number, llave = `llave-${++llaves}`) =>
  ({ pathname, state: { __TSR_key: llave, __TSR_index: indice } }) as unknown as ParsedLocation
const anterior = (p: ParsedLocation) => paginaAnteriorDe(p.state.__TSR_key)

test('#1046 · un enlace anota la página de la que se llegó', () => {
  const misTramites = pagina('/mis-tramites', 0)
  const tramites = pagina('/mis-predios/tramites', 1)
  anotarDesdeDondeLlego(misTramites, tramites)
  expect(anterior(tramites)).toBe('/mis-tramites')
})

test('#1046 · cambiar de predio o de filtro en la misma página conserva de dónde se llegó', () => {
  const inicio = pagina('/', 0)
  const tramites = pagina('/mis-predios/tramites', 1)
  anotarDesdeDondeLlego(inicio, tramites)
  const otroPredio = pagina('/mis-predios/tramites', 1)
  anotarDesdeDondeLlego(tramites, otroPredio)
  expect(anterior(otroPredio)).toBe('/')
})

test('#1046 · ir atrás no cambia de dónde se llegó', () => {
  const misPredios = pagina('/mis-predios', 0)
  const tramites = pagina('/mis-predios/tramites', 1)
  anotarDesdeDondeLlego(misPredios, tramites)
  const detalle = pagina('/mis-tramites/CAT-1', 2)
  anotarDesdeDondeLlego(tramites, detalle)
  anotarDesdeDondeLlego(detalle, pagina('/mis-predios/tramites', 1, tramites.state.__TSR_key))
  expect(anterior(tramites)).toBe('/mis-predios')
})

test('#1046 · una entrada que se abrió al recargar o ir atrás sin anotar no inventa de dónde se llegó', () => {
  const detalle = pagina('/mis-tramites/CAT-1', 3)
  const tramites = pagina('/mis-predios/tramites', 2)
  anotarDesdeDondeLlego(detalle, tramites)
  expect(anterior(tramites)).toBeUndefined()
})

test('#1046 · textoVolver nombra las páginas del ciudadano y calla las demás', () => {
  expect(textoVolver('/')).toBe('Volver al inicio')
  expect(textoVolver('/mis-predios')).toBe('Volver a Mis predios')
  expect(textoVolver('/mis-predios/tramites')).toBe('Volver a Trámites del predio')
  expect(textoVolver('/mis-tramites')).toBe('Volver a Mis trámites')
  expect(textoVolver('/mis-tramites/CAT-2026-000001')).toBe('Volver al trámite')
  expect(textoVolver('/servicios/cedula')).toBe('Volver a la información del trámite')
  expect(textoVolver('/personal/bandeja')).toBeUndefined()
  expect(textoVolver(undefined)).toBeUndefined()
})
