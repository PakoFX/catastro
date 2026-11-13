import { FileText } from 'lucide-react'

import { Chip } from '@/components/datos/Chip'
import type { RequisitoTramiteOutput } from '@/lib/api/modelos'

/** Documentos que pide el trámite (RF-DOC-01). La carga llega con la revisión de documentos. */
export function Requisitos({ requisitos }: { requisitos: RequisitoTramiteOutput[] }) {
  return (
    <ul className="flex flex-col divide-y divide-border">
      {requisitos.map((r) => (
        <li key={r.clave} className="flex items-start gap-3 py-3">
          <FileText className="mt-0.5 size-5 shrink-0 text-muted-foreground" aria-hidden />
          <div className="flex-1">
            <p className="text-b1">{r.nombre}</p>
            {r.condicion && <p className="text-sd text-muted-foreground">{r.condicion}</p>}
          </div>
          <Chip tono={r.obligatorio ? 'aviso' : 'neutro'} tamano="chico">
            {r.obligatorio ? 'Obligatorio' : 'Opcional'}
          </Chip>
        </li>
      ))}
    </ul>
  )
}
