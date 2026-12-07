import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import type { ReciboPredialOutput } from '@/lib/api/modelos'
import { formatoDia, formatoPesos } from '@/lib/formato'
import { estadoRecibo, formatoMes, formatoPeriodo } from '@/lib/recibos'

const COLUMNAS = 5

/** Historial del predial. `estado` reemplaza el cuerpo mientras carga o si falla. */
export function TablaRecibos({ recibos, estado }: { recibos?: ReciboPredialOutput[]; estado?: 'cargando' | ReactNode }) {
  return (
    <Table
      className="min-w-160 table-fixed"
      contenedor={{
        // En el teléfono la tabla se desplaza de lado: con tabIndex se alcanza y se mueve con las flechas (WCAG 2.1.1).
        tabIndex: 0,
        role: 'region',
        'aria-label': 'Recibos del predial',
        className: 'rounded-md outline-none focus-visible:ring-[3px] focus-visible:ring-ring/50',
      }}
    >
      <TableHeader>
        <TableRow className="hover:bg-transparent">
          <TableHead>Periodo</TableHead>
          <TableHead className="text-right">Importe</TableHead>
          <TableHead>Fecha límite</TableHead>
          <TableHead>Estado</TableHead>
          <TableHead>Pagado</TableHead>
        </TableRow>
      </TableHeader>
      <TableBody>
        {estado === 'cargando' ? (
          <FilasCargando columnas={COLUMNAS} filas={6} />
        ) : estado ? (
          <FilaMensaje columnas={COLUMNAS}>{estado}</FilaMensaje>
        ) : recibos?.length === 0 ? (
          <FilaMensaje columnas={COLUMNAS}>Aún no hay recibos del predial.</FilaMensaje>
        ) : (
          recibos?.map((r) => {
            const e = estadoRecibo(r.estado)
            return (
              <TableRow key={r.periodo_inicio}>
                <TableCell>
                  <span className="block font-semibold capitalize">{formatoMes(r.periodo_fin)}</span>
                  <span className="block text-sd whitespace-nowrap text-muted-foreground">{formatoPeriodo(r.periodo_inicio, r.periodo_fin)}</span>
                </TableCell>
                <TableCell className="text-right font-semibold tabular-nums">{formatoPesos(r.importe)}</TableCell>
                <TableCell className="whitespace-nowrap">{formatoDia(r.fecha_limite)}</TableCell>
                <TableCell>
                  <Chip tono={e.tono} tamano="chico">
                    {e.etiqueta}
                  </Chip>
                </TableCell>
                <TableCell className="whitespace-nowrap">{r.pagado_en ? formatoDia(r.pagado_en) : '—'}</TableCell>
              </TableRow>
            )
          })
        )}
      </TableBody>
    </Table>
  )
}
