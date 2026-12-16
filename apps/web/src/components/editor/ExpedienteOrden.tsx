import { useQuery } from '@tanstack/react-query'
import { ExternalLink, FileText } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { getArchivoDocumentoUrl, getDetalleQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { ESTADOS_DOCUMENTO } from '@/lib/tramites'

/**
 * RF-EDI-01: el croquis, la escritura y el plano del expediente se consultan sin salir del editor.
 * Cada archivo se abre encima del mapa (PDF o imagen) y también en otra pestaña.
 */
export function ExpedienteOrden({ folio }: { folio: string }) {
  const detalle = useQuery(getDetalleQueryOptions(folio))
  const documentos = (detalle.data?.data.requisitos ?? []).flatMap((r) => (r.documento ? [{ nombre: r.nombre, ...r.documento }] : []))

  return (
    <section aria-labelledby="expediente-orden" className="flex flex-col gap-2">
      <h2 id="expediente-orden" className="text-b1 font-semibold">
        Expediente del trámite
      </h2>
      {detalle.isPending ? (
        <Skeleton className="h-16 w-full" />
      ) : !documentos.length ? (
        <p className="text-sd text-muted-foreground">El trámite no tiene documentos.</p>
      ) : (
        <ul className="flex flex-col divide-y divide-border rounded-md border border-border">
          {documentos.map((d) => {
            const url = getArchivoDocumentoUrl(folio, d.id)
            return (
              <li key={d.id} className="flex items-center gap-3 px-3 py-2">
                <FileText className="size-4 shrink-0 text-muted-foreground" aria-hidden />
                <span className="min-w-0 flex-1 text-sd">
                  <span className="block truncate">{d.nombre}</span>
                  <span className="block text-muted-foreground">{ESTADOS_DOCUMENTO[d.estado]?.etiqueta ?? d.estado}</span>
                </span>
                <Dialog>
                  <DialogTrigger asChild>
                    <Button type="button" variant="ghost" size="sm">
                      Ver<span className="sr-only"> {d.nombre}</span>
                    </Button>
                  </DialogTrigger>
                  <DialogContent className="flex h-[85dvh] flex-col sm:max-w-4xl">
                    <DialogHeader>
                      <DialogTitle>{d.nombre}</DialogTitle>
                      <DialogDescription>
                        <a href={url} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 font-semibold text-primary underline">
                          Abrir en otra pestaña <ExternalLink className="size-3.5" aria-hidden />
                        </a>
                      </DialogDescription>
                    </DialogHeader>
                    {d.mime.startsWith('image/') ? (
                      <img src={url} alt={d.nombre} className="min-h-0 flex-1 rounded-md border object-contain" />
                    ) : (
                      <iframe src={url} title={d.nombre} className="min-h-0 w-full flex-1 rounded-md border" />
                    )}
                  </DialogContent>
                </Dialog>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
