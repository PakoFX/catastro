import { useMutation, type UseQueryResult } from '@tanstack/react-query'
import { Download } from 'lucide-react'

import { Chip } from '@/components/datos/Chip'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { reciboTramitePorFolio } from '@/lib/api/endpoints/pagos/pagos'
import type { ReciboDelTramiteDtoOutput } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

function DescargaRecibo({ folio, folioRecibo }: { folio: string; folioRecibo: string }) {
  const descarga = useMutation({
    mutationFn: async () => {
      const { data: pdf } = await reciboTramitePorFolio(encodeURIComponent(folio), encodeURIComponent(folioRecibo))
      if (pdf?.type !== 'application/pdf' || !pdf.size) throw new Error('PDF inválido')
      const url = URL.createObjectURL(pdf)
      const enlace = document.createElement('a')
      enlace.href = url
      enlace.download = `${folioRecibo}.pdf`
      enlace.click()
      setTimeout(() => URL.revokeObjectURL(url), 0)
    },
  })

  return (
    <div className="flex flex-col items-start gap-1">
      <Button variant="outline" disabled={descarga.isPending} onClick={() => descarga.mutate()}>
        <Download aria-hidden />
        {descarga.isPending ? 'Descargando…' : 'Descargar PDF'}
        <span className="sr-only"> {folioRecibo}</span>
      </Button>
      {descarga.isError && (
        <p role="alert" className="text-sd text-destructive">
          {interpretarError(descarga.error).status === 404 ? 'El PDF ya no está disponible.' : 'No se pudo descargar el PDF. Intenta de nuevo.'}
        </p>
      )}
    </div>
  )
}

export function RecibosDelTramite({ folio, consulta }: {
  folio: string
  consulta: UseQueryResult<ReciboDelTramiteDtoOutput[]>
}) {
  return (
    <Panel titulo="Recibos oficiales" className="@container">
      {consulta.isPending ? (
        <Skeleton role="status" aria-label="Cargando recibos oficiales" className="h-20 w-full" />
      ) : consulta.isError ? (
        <ErrorConsulta consulta={consulta} />
      ) : consulta.data.length === 0 ? (
        <p className="flex min-h-20 items-center text-sd text-muted-foreground">Todavía no hay recibos oficiales para este trámite.</p>
      ) : (
        <ul className="divide-y">
          {consulta.data.map((recibo) => (
            <li key={recibo.folio} className="flex flex-col gap-3 py-3 first:pt-0 last:pb-0 @lg:flex-row @lg:items-start @lg:justify-between">
              <div className="min-w-0 space-y-1">
                <div className="flex flex-wrap items-center gap-2">
                  <span className="font-semibold">{recibo.folio}</span>
                  <Chip tono={recibo.estado === 'vigente' ? 'exito' : 'neutro'} tamano="chico" className="capitalize">{recibo.estado}</Chip>
                </div>
                <p className="text-sd text-muted-foreground">
                  {recibo.tipo_recibo} · Emitido el <time dateTime={recibo.emitido_en}>{formatoFecha(recibo.emitido_en)}</time>
                </p>
              </div>
              {recibo.pdf_disponible ? (
                <DescargaRecibo folio={folio} folioRecibo={recibo.folio} />
              ) : (
                <p className="text-sd text-muted-foreground">PDF no disponible</p>
              )}
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
