import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarSolicitudesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import type { ListarSolicitudesParams } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

const POR_PAGINA = 25
const tono = (s: number) => (s >= 500 ? 'error' : s >= 400 ? 'aviso' : 'exito')

/** Registro de solicitudes HTTP (middleware): sin IP, agente ni cuerpos. */
export function TablaSolicitudes({ filtros, onPagina }: { filtros: ListarSolicitudesParams & { pagina: number }; onPagina: (p: number) => void }) {
  const lista = useQuery(getListarSolicitudesQueryOptions({ ...filtros, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data
  return (
    <MarcoTabla>
      <Table aria-label="Solicitudes HTTP">
        <TableHeader>
          <TableRow className="hover:bg-transparent">
            <TableHead>Fecha</TableHead>
            <TableHead>Método</TableHead>
            <TableHead>Ruta</TableHead>
            <TableHead>Estado</TableHead>
            <TableHead className="text-right">Duración</TableHead>
            <TableHead>Usuario</TableHead>
            <TableHead>Folio</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {lista.isPending ? (
            <FilasCargando columnas={7} />
          ) : lista.isError ? (
            <FilaMensaje columnas={7} error>{interpretarError(lista.error).message}</FilaMensaje>
          ) : datos?.elementos.length === 0 ? (
            <FilaMensaje columnas={7}>Sin solicitudes con estos filtros.</FilaMensaje>
          ) : (
            datos?.elementos.map((s) => (
              <TableRow key={s.id}>
                <TableCell>{formatoFecha(s.fecha)}</TableCell>
                <TableCell className="font-mono">{s.metodo}</TableCell>
                <TableCell className="font-mono">{s.ruta}</TableCell>
                <TableCell>
                  <Chip tono={tono(s.estado_http)} tamano="chico" className="font-mono">
                    {s.estado_http}
                  </Chip>
                </TableCell>
                <TableCell className="text-right tabular-nums">{s.duracion_ms} ms</TableCell>
                <TableCell>
                  {s.usuario ? (
                    <Link to="/personal/bitacora" search={{ vista: 'solicitudes', usuario: s.usuario.id, pagina: 1 }} className="text-primary underline-offset-4 hover:underline">
                      {s.usuario.correo ?? `#${s.usuario.id}`}
                    </Link>
                  ) : (
                    '—'
                  )}
                </TableCell>
                <TableCell className="font-mono text-xs text-muted-foreground" title={s.request_id}>
                  {s.request_id.slice(0, 8)}
                </TableCell>
              </TableRow>
            ))
          )}
        </TableBody>
      </Table>
      <Paginacion pagina={filtros.pagina} porPagina={POR_PAGINA} total={datos?.total ?? 0} nombre="solicitudes" onCambiar={onPagina} />
    </MarcoTabla>
  )
}
