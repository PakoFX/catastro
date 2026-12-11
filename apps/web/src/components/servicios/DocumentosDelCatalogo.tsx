import { useQuery } from '@tanstack/react-query'

import { Skeleton } from '@/components/ui/skeleton'
import { getRequisitosServicioQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { RequisitoServicio } from '@/lib/api/modelos'

/**
 * #636 (RF-DOC-01): los documentos que el catálogo pide hoy para un tipo de trámite, como renglones de una lista.
 * Si el Administrador cambia un requisito, la ficha y la Ayuda lo dicen igual que el expediente. `extra` = renglones
 * que no son documentos (p. ej. «el predio debe estar al corriente»).
 */
export function DocumentosDelCatalogo({ tipo, extra = [], className }: { tipo: string; extra?: string[]; className?: string }) {
  const documentos = useQuery(getRequisitosServicioQueryOptions({ tipo }))
  if (documentos.isPending) {
    return (
      <div className="grid gap-2" aria-busy="true">
        <Skeleton className="h-5 w-3/4" />
        <Skeleton className="h-5 w-2/3" />
        <Skeleton className="h-5 w-1/2" />
      </div>
    )
  }
  return (
    <ul className={className}>
      {documentos.data?.data.map((r) => (
        <li key={r.nombre + (r.para ?? '')}>
          <span>{textoRequisito(r)}</span>
          {r.condicion && <span className="block text-sd text-muted-foreground">{r.condicion}</span>}
        </li>
      ))}
      {documentos.isError && <li>Los documentos que se piden aparecen al iniciar el trámite.</li>}
      {extra.map((e) => <li key={e}>{e}</li>)}
    </ul>
  )
}

/** «Escritura o título de propiedad», con para quién y si es opcional. */
function textoRequisito(r: RequisitoServicio) {
  const para = r.para === 'fisica' ? ', para personas físicas' : r.para === 'moral' ? ', para personas morales' : ''
  return `${r.nombre}${para}${r.obligatorio ? '' : ' (opcional)'}.`
}
