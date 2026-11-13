import { Link } from '@tanstack/react-router'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'

/** Tarjeta de un trámite en línea. `monto` llega como texto (del API) y solo se formatea. */
export function TarjetaTramite({
  titulo,
  monto,
  vigencia,
  respuesta,
  children,
}: {
  titulo: string
  monto: `${number}`
  vigencia: string
  respuesta: string
  children: ReactNode
}) {
  return (
    <article className="flex flex-1 basis-80 flex-col gap-4 rounded-xl border bg-card p-6 text-card-foreground shadow-sm">
      <div className="flex items-start justify-between gap-4">
        <h3 className="font-serif text-sh0 font-normal">{titulo}</h3>
        <div className="text-right">
          <div className="text-sh0 text-primary">{pesos.format(monto)}</div>
          <div className="text-sd text-muted-foreground">pago en línea</div>
        </div>
      </div>
      <dl className="grid grid-cols-[auto_1fr] gap-x-6 gap-y-1 text-b1">
        <dt className="text-muted-foreground">Vigencia</dt>
        <dd>{vigencia}</dd>
        <dt className="text-muted-foreground">Respuesta</dt>
        <dd>{respuesta}</dd>
      </dl>
      <div>
        <p className="mb-2 font-semibold">Necesitas</p>
        <ul className="flex list-disc flex-col gap-1 pl-5 marker:text-primary">{children}</ul>
      </div>
      <Button asChild className="mt-auto self-start">
        <Link to="/ingreso">Iniciar trámite</Link>
      </Button>
    </article>
  )
}

const pesos = new Intl.NumberFormat('es-MX', { style: 'currency', currency: 'MXN' })
