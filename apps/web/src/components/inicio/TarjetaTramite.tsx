import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import type { ReactNode } from 'react'

import type { TramiteElegible } from '@/components/predios/AvisoTramiteElegido'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { formatoPesos } from '@/lib/formato'
import { inicioTramite } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

/**
 * Tarjeta de un trámite en línea. `monto` llega como texto del API (tarifa vigente); sin él, se muestra un esqueleto.
 * `tipo` viaja a «Mis predios» (`?tipo=`), que avisa qué se eligió y resalta su botón (punto 3 del profe).
 */
export function TarjetaTramite({
  tipo,
  titulo,
  monto,
  vigencia,
  respuesta,
  children,
}: {
  tipo: TramiteElegible
  titulo: string
  monto?: string
  vigencia: string
  respuesta: string
  children: ReactNode
}) {
  const destino = inicioTramite(useQuery(consultaSesion()).data?.data)
  // Los dos botones dicen lo mismo a la vista; el lector de pantalla oye cuál es.
  const texto = (
    <>
      Iniciar trámite<span className="sr-only"> de {titulo.toLowerCase()}</span>
    </>
  )
  return (
    <article className="flex flex-1 basis-80 flex-col gap-4 rounded-xl border bg-card p-6 text-card-foreground shadow-sm">
      <div className="flex items-start justify-between gap-4">
        <h3 className="font-serif text-sh0 font-normal">{titulo}</h3>
        <div className="text-right">
          {monto ? <div className="text-sh0 text-primary">{formatoPesos(monto)}</div> : <Skeleton className="h-8 w-28" />}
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
      {/* Con sesión, directo a elegir el predio con el trámite ya elegido; sin ella, al ingreso y de ahí igual. */}
      <Button asChild className="mt-auto self-start">
        {destino === 'mis-predios' ? (
          <Link to="/mis-predios" search={{ tipo }}>
            {texto}
          </Link>
        ) : destino === 'personal' ? (
          <Link to="/personal">{texto}</Link>
        ) : (
          <Link to="/ingreso" search={{ volver: `/mis-predios?tipo=${tipo}` }}>
            {texto}
          </Link>
        )}
      </Button>
    </article>
  )
}
