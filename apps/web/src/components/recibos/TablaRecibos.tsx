import { Download } from 'lucide-react'
import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { getArchivoReciboUrl } from '@/lib/api/endpoints/recibos/recibos'
import type { ReciboViviendaOutput } from '@/lib/api/modelos'
import { formatoDia, formatoPesos } from '@/lib/formato'
import { ORIGENES, estadoRecibo, formatoMes, formatoPeriodo } from '@/lib/recibos'

const COLUMNAS = 7

/** Historial de recibos de un servicio. `estado` reemplaza el cuerpo mientras carga o si falla. */
export function TablaRecibos({ predio, recibos, estado }: { predio: string; recibos?: ReciboViviendaOutput[]; estado?: 'cargando' | ReactNode }) {
  return (
    <Table>
      <TableHeader>
        <TableRow className="hover:bg-transparent">
          <TableHead>Periodo</TableHead>
          <TableHead className="text-right">Consumo</TableHead>
          <TableHead className="text-right">Importe</TableHead>
          <TableHead>Fecha límite</TableHead>
          <TableHead>Estado</TableHead>
          <TableHead>Origen</TableHead>
          <TableHead>
            <span className="sr-only">Archivo</span>
          </TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {estado === 'cargando' ? (
          <FilasCargando columnas={COLUMNAS} />
        ) : estado ? (
          <FilaMensaje columnas={COLUMNAS}>{estado}</FilaMensaje>
        ) : recibos?.length === 0 ? (
          <FilaMensaje columnas={COLUMNAS}>Aún no hay recibos de este servicio.</FilaMensaje>
        ) : (
          recibos?.map((r) => {
            const e = estadoRecibo(r.estado)
            return (
              <TableRow key={`${r.numero_cuenta}-${r.periodo_inicio}`}>
                <TableCell>
                  <span className="block font-semibold capitalize">{formatoMes(r.periodo_fin)}</span>
                  <span className="block text-sd whitespace-nowrap text-muted-foreground">{formatoPeriodo(r.periodo_inicio, r.periodo_fin)}</span>
                </TableCell>
                <TableCell className="text-right tabular-nums">{r.consumo ? `${r.consumo} ${r.unidad ?? ''}` : '—'}</TableCell>
                <TableCell className="text-right font-semibold tabular-nums">{formatoPesos(r.importe)}</TableCell>
                <TableCell className="whitespace-nowrap">{formatoDia(r.fecha_limite)}</TableCell>
                <TableCell>
                  <Chip tono={e.tono} tamano="chico">
                    {e.etiqueta}
                  </Chip>
                </TableCell>
                <TableCell className="text-sd text-muted-foreground">{ORIGENES[r.origen] ?? r.origen}</TableCell>
                <TableCell className="text-right">
                  {r.con_archivo && r.id != null && (
                    <Button asChild variant="ghost" size="sm">
                      <a href={getArchivoReciboUrl(predio, r.id)} target="_blank" rel="noreferrer">
                        <Download aria-hidden /> Archivo
                        <span className="sr-only"> del recibo de {formatoMes(r.periodo_fin)}</span>
                      </a>
                    </Button>
                  )}
                </TableCell>
              </TableRow>
            )
          })
        )}
      </TableBody>
    </Table>
  )
}
