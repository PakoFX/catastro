import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { FileText, ShieldCheck } from 'lucide-react'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { getDocumentoEmitidoQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoDia } from '@/lib/formato'
import { cn } from '@/lib/utils'

const NOMBRE: Record<string, string> = { cedula: 'cédula', no_adeudo: 'constancia' }
const ESTADO: Record<string, { etiqueta: string; tono: 'exito' | 'aviso' | 'error' }> = {
  vigente: { etiqueta: 'Vigente', tono: 'exito' },
  vencido: { etiqueta: 'Vencido', tono: 'aviso' },
  sustituido: { etiqueta: 'Sustituido', tono: 'aviso' },
  cancelado: { etiqueta: 'Cancelado', tono: 'error' },
}

/**
 * RF-TRA-08: la cédula o constancia firmada de un trámite emitido. Mientras el worker la
 * genera se consulta cada 3 s; el aviso ocupa lo mismo que el contenido final.
 */
export function DocumentoEmitido({ folio, tipo, audiencia = 'solicitante' }: { folio: string; tipo: string; audiencia?: 'solicitante' | 'personal' }) {
  const doc = useQuery({
    ...getDocumentoEmitidoQueryOptions(folio),
    retry: false,
    refetchInterval: (q) => (q.state.status === 'success' ? false : 3000),
  }).data?.data
  const nombre = NOMBRE[tipo] ?? 'documento'
  const estado = doc ? (ESTADO[doc.estado] ?? ESTADO.vigente) : undefined

  return (
    <Panel titulo={audiencia === 'personal' ? 'Documento emitido' : `Tu ${nombre}`}>
      {/* Misma estructura mientras se genera y ya lista: dos renglones y un chip. */}
      <div role="status" className="flex items-center justify-between gap-3">
        <div className="flex min-h-[3lh] flex-col justify-center text-sd">
          <span className={cn(doc && 'font-mono')}>{doc ? doc.folio : `Generando y firmando ${audiencia === 'personal' ? 'el documento' : `tu ${nombre}`}…`}</span>
          <span className="text-muted-foreground">
            {!doc ? 'Tarda unos segundos.' : doc.vigente_hasta ? `Vigente hasta ${formatoDia(doc.vigente_hasta)}` : 'Sin vencimiento'}
          </span>
        </div>
        <Chip tono={estado?.tono ?? 'info'} tamano="chico">
          {estado?.etiqueta ?? 'En proceso'}
        </Chip>
      </div>
      <div className="flex flex-col gap-2">
        <Button asChild={!!doc} disabled={!doc}>
          {doc ? (
            <a href={`/api/v1/tramites/${encodeURIComponent(folio)}/documento-emitido/pdf`} target="_blank" rel="noreferrer">
              <FileText aria-hidden /> Descargar {nombre}
              <span className="sr-only"> (PDF, se abre en otra pestaña)</span>
            </a>
          ) : (
            <>
              <FileText aria-hidden /> Descargar {nombre}
            </>
          )}
        </Button>
        <Button variant="outline" asChild={!!doc} disabled={!doc}>
          {doc ? (
            <Link to="/v/$uuid" params={{ uuid: doc.uuid }}>
              <ShieldCheck aria-hidden /> Verificar autenticidad
            </Link>
          ) : (
            <>
              <ShieldCheck aria-hidden /> Verificar autenticidad
            </>
          )}
        </Button>
      </div>
    </Panel>
  )
}
