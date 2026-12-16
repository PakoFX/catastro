/**
 * EVE-14 (RF-MOV-01, RF-EDI-03): superficie que se muestra del predio. Manda la del plano autorizado (calculada del
 * polígono); si no hay plano, la de la escritura. Si las dos difieren más que la tolerancia de los trazos (0.5 % o
 * 1 m², lo que sea mayor), se avisa con las dos y la diferencia (plano − escritura).
 */
export function superficies(escritura?: string | null, plano?: string | null) {
  const centesimos = (m2: string) => Math.round(Number(m2) * 100)
  // #1139: un alta en trámite puede no tener ninguna de las dos.
  if (!plano || !escritura) return { principal: plano ?? escritura, difiere: false as const }
  const diferencia = centesimos(plano) - centesimos(escritura)
  const tolerancia = Math.max(100, Math.round(centesimos(escritura) * 0.005))
  if (Math.abs(diferencia) <= tolerancia) return { principal: plano, difiere: false as const }
  return {
    principal: plano,
    difiere: true as const,
    escritura,
    diferencia: `${diferencia < 0 ? '−' : '+'}${(Math.abs(diferencia) / 100).toFixed(2)}`,
  }
}
