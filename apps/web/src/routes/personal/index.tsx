import { createFileRoute } from '@tanstack/react-router'
import { Inbox } from 'lucide-react'

import { NOMBRE_ROL } from '@/lib/sesion'

export const Route = createFileRoute('/personal/')({
  head: () => ({ meta: [{ title: 'Bandeja · Backoffice Catastro' }] }),
  component: Bandeja,
})

const INDICADORES = ['Documentos por revisar', 'Trámites vencen esta semana', 'Órdenes de trabajo abiertas', 'Controversias']

// ponytail: sin datos hasta que existan trámites (Fase 6); los indicadores muestran "—", no números inventados.
function Bandeja() {
  const { sesion } = Route.useRouteContext()
  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-8">
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h1 font-normal">Bandeja</h1>
        <p className="text-muted-foreground">{NOMBRE_ROL[sesion.rol] ?? sesion.rol} · trámites asignados a tu área</p>
      </div>
      <ul className="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {INDICADORES.map((titulo) => (
          <li key={titulo} className="flex flex-col gap-1 rounded-xl border bg-card p-5 shadow-sm">
            <span className="text-h2 text-primary" aria-label="sin datos">
              —
            </span>
            <span className="text-sd text-muted-foreground">{titulo}</span>
          </li>
        ))}
      </ul>
      <section className="flex flex-col items-center gap-3 rounded-xl border border-dashed bg-card px-6 py-16 text-center">
        <Inbox className="size-12 text-muted-foreground" aria-hidden />
        <h2 className="text-sh1">Todavía no hay trámites</h2>
        <p className="max-w-md text-muted-foreground">
          Cuando un ciudadano solicite una cédula o una constancia, aparecerá aquí para su revisión.
        </p>
      </section>
    </div>
  )
}
