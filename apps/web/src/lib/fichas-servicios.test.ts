import { expect, test } from 'vitest'

import { FICHAS_SERVICIOS } from './fichas-servicios'

// #636: los documentos salen del catálogo (GET /tramites/requisitos), incluida la representación de predios ajenos
// (KAT-368, ahora la carta poder del catálogo: e2e/fichas-servicios.spec.ts). La ficha solo agrega lo que no es documento.
test('#636 · las fichas no repiten documentos a mano: ni el recibo predial, que el sistema consulta solo', () => {
  for (const ficha of Object.values(FICHAS_SERVICIOS)) {
    expect(ficha.requisitos.join(' ')).not.toMatch(/recibo de predial|Escritura|Identificación oficial/i)
  }
})
