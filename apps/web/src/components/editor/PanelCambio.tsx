import { useQuery } from '@tanstack/react-query'
import type { ReactNode } from 'react'

import { getDetalleQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { CambioOrdenOutput, PersonaOrdenOutput } from '@/lib/api/modelos'
import { MOTIVOS_CAMBIO } from '@/lib/ordenes'

/** #1063 (RF-MOV-11): lo que el Director revisa antes de autorizar un cambio de propietario. */
export function PanelCambio({ cambio: c, folio }: { cambio: CambioOrdenOutput; folio: string }) {
  // La misma consulta del expediente: el renglón del Gestor está desde el principio y solo cambia su valor.
  const gestor = useQuery(getDetalleQueryOptions(folio)).data?.data.gestor
  const parte = Number(c.porcentaje)
  return (
    <section aria-labelledby="cambio" className="flex flex-col gap-3">
      <h2 id="cambio" className="text-sh1 font-semibold">
        Qué se pide
      </h2>
      <dl className="grid gap-x-6 gap-y-3 text-b1 sm:grid-cols-2">
        <Dato nombre="Motivo">{c.motivo ? (MOTIVOS_CAMBIO[c.motivo] ?? c.motivo) : '—'}</Dato>
        <Dato nombre="Parte que recibe">{parte} %</Dato>
        <Dato nombre="Transmite">
          {c.transmite ? (
            <Persona persona={c.transmite} />
          ) : parte < 100 ? (
            <span className="text-warning-fg">Los datos que dio el solicitante no son de un dueño vigente</span>
          ) : (
            'El solicitante no lo indicó'
          )}
        </Dato>
        <Dato nombre="Recibe">
          <Persona persona={c.recibe} />
        </Dato>
        <Dato nombre={c.duenos.length === 1 ? 'Dueño actual' : 'Dueños actuales'}>
          {c.duenos.length ? (
            <ul className="flex flex-col gap-2">
              {c.duenos.map((d, i) => (
                <li key={i}>
                  <Persona persona={d} />
                </li>
              ))}
            </ul>
          ) : (
            'Sin dueño registrado'
          )}
        </Dato>
        <Dato nombre="Gestor del trámite">{gestor || '—'}</Dato>
      </dl>
    </section>
  )
}

function Dato({ nombre, children }: { nombre: string; children: ReactNode }) {
  return (
    <div className="min-w-0">
      <dt className="text-sd text-muted-foreground">{nombre}</dt>
      <dd className="font-semibold wrap-anywhere">{children}</dd>
    </div>
  )
}

function Persona({ persona: p }: { persona: PersonaOrdenOutput }) {
  return (
    <>
      {p.nombre}
      {p.porcentaje && <span className="whitespace-nowrap"> · {Number(p.porcentaje)} %</span>}
      <span className="block font-mono text-sd font-normal text-muted-foreground">{p.identificador ?? 'Sin CURP ni RFC'}</span>
    </>
  )
}
