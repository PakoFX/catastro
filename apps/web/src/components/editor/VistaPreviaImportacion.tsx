import { CircleAlert, CircleCheck, Info } from 'lucide-react'

import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import type { ValidacionTrazoOutput } from '@/lib/api/modelos'
import { formatoSuperficie } from '@/lib/formato'
import type { ResultadoImportacion } from '@/lib/importar-trazo'

/** Vista previa de polígonos, errores de cliente, avisos y validación del servidor para RF-EDI-06. */
export function VistaPreviaImportacion({
  resultado,
  erroresCliente,
  validandoServidor,
  datosServidor,
  erroresServidor,
  mostrarEstadoServidor,
}: {
  resultado: ResultadoImportacion | null
  erroresCliente: string[]
  validandoServidor: boolean
  datosServidor?: ValidacionTrazoOutput
  erroresServidor: string[]
  mostrarEstadoServidor: boolean
}) {
  const avisos = resultado?.avisos ?? []

  return (
    <div className="flex flex-col gap-3">
      {erroresCliente.length > 0 && (
        <div role="alert" className="flex flex-col gap-1 rounded-md border border-error-fg/30 bg-error-bg p-3 text-sd text-error-fg">
          <p className="flex items-center gap-2 font-semibold">
            <CircleAlert className="size-4 shrink-0" aria-hidden /> Corrige estos errores antes de importar
          </p>
          <ul className="list-disc pl-5">
            {erroresCliente.map((msg, i) => (
              <li key={i}>{msg}</li>
            ))}
          </ul>
        </div>
      )}

      {avisos.length > 0 && (
        <div role="status" className="flex flex-col gap-1 rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
          <p className="flex items-center gap-2 font-semibold">
            <Info className="size-4 shrink-0" aria-hidden /> Avisos
          </p>
          <ul className="list-disc pl-5">
            {avisos.map((msg, i) => (
              <li key={i}>{msg}</li>
            ))}
          </ul>
        </div>
      )}

      {resultado && resultado.poligonos.length > 0 && (
        <div className="flex flex-col gap-2">
          <div className="max-h-52 overflow-auto rounded-md border">
            <Table className="text-sd">
              <TableHeader>
                <TableRow className="hover:bg-transparent">
                  <TableHead>Polígono</TableHead>
                  <TableHead className="text-right">Vértices</TableHead>
                  <TableHead className="text-right">Superficie aprox. (UTM 15N)</TableHead>
                  <TableHead>Traslape</TableHead>
                </TableRow>
              </TableHeader>
              <TableBody>
                {resultado.poligonos.map((pol, i) => {
                  const loteApi = datosServidor?.lotes[i]
                  return (
                    <TableRow key={i}>
                      <TableCell className="font-medium">{pol.nombre}</TableCell>
                      <TableCell className="text-right font-mono">{pol.vertices.length}</TableCell>
                      <TableCell className="text-right font-mono">{formatoSuperficie(pol.superficieM2.toFixed(2))}</TableCell>
                      <TableCell className={loteApi?.traslape ? 'font-mono text-error-fg' : 'text-muted-foreground'}>
                        {loteApi?.traslape ?? '—'}
                      </TableCell>
                    </TableRow>
                  )
                })}
              </TableBody>
            </Table>
          </div>
          <p className="text-sd text-muted-foreground">
            {resultado.poligonos.length} {resultado.poligonos.length === 1 ? 'polígono' : 'polígonos'} · {resultado.totalVertices} vértices en total.
          </p>
        </div>
      )}

      {mostrarEstadoServidor && (
        <div className="min-h-12">
          {validandoServidor ? (
            <p role="status" className="rounded-md border border-info-fg/30 bg-info-bg p-3 text-sd text-info-fg">
              Revisando traslapes y límites en el servidor…
            </p>
          ) : erroresServidor.length > 0 ? (
            <div role="alert" className="flex flex-col gap-1 rounded-md border border-error-fg/30 bg-error-bg p-3 text-sd text-error-fg">
              <p className="flex items-center gap-2 font-semibold">
                <CircleAlert className="size-4 shrink-0" aria-hidden /> Observaciones del servidor
              </p>
              <ul className="list-disc pl-5">
                {erroresServidor.map((msg, i) => (
                  <li key={i}>{msg}</li>
                ))}
              </ul>
              <p>Puedes cargarlo para ajustar los vértices en el mapa; no podrás enviarlo con errores.</p>
            </div>
          ) : datosServidor?.valida ? (
            <p role="status" className="flex items-center gap-2 rounded-md border border-success-fg/30 bg-success-bg p-3 text-sd text-success-fg">
              <CircleCheck className="size-4 shrink-0" aria-hidden />
              Sin traslapes en el servidor{datosServidor.manzana ? ` · manzana ${datosServidor.manzana}` : ''}.
            </p>
          ) : null}
        </div>
      )}
    </div>
  )
}
