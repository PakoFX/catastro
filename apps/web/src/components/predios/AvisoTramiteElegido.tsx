/** Trámite que se eligió en la portada (`?tipo=`) y el botón que hay que presionar en la ficha. */
export const TRAMITES_ELEGIBLES = {
  cedula: { nombre: 'la cédula catastral', boton: 'Solicitar cédula catastral' },
  no_adeudo: { nombre: 'la constancia de no adeudo', boton: 'Constancia de no adeudo' },
} as const

export type TramiteElegible = keyof typeof TRAMITES_ELEGIBLES

/** Aviso en Mis predios cuando se llega desde «Iniciar trámite» de la portada con el trámite ya elegido. */
export function AvisoTramiteElegido({ tipo }: { tipo: TramiteElegible }) {
  const t = TRAMITES_ELEGIBLES[tipo]
  return (
    <p role="status" className="rounded-sm bg-muted p-3 text-sd">
      Vas a solicitar <strong>{t.nombre}</strong>: elige el predio y presiona «{t.boton}» en su ficha.
    </p>
  )
}
