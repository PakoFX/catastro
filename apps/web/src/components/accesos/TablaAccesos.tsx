import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { resultadoAcceso } from '@/components/accesos/motivos'
import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarAccesosQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import type { ListarAccesosParams } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

const POR_PAGINA = 25

/** #768: intentos de inicio de sesión con su resultado, IP y navegador. La cuenta y la IP llevan a sus propios intentos. */
export function TablaAccesos({ filtros, onPagina }: { filtros: ListarAccesosParams & { pagina: number }; onPagina: (p: number) => void }) {
  const lista = useQuery(getListarAccesosQueryOptions({ ...filtros, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data
  return (
    <MarcoTabla>
      <Table aria-label="Intentos de inicio de sesión">
        <TableHeader>
          <TableRow className="hover:bg-transparent">
            <TableHead>Fecha</TableHead>
            <TableHead>Cuenta</TableHead>
            <TableHead>Resultado</TableHead>
            <TableHead>IP</TableHead>
            <TableHead>Navegador</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {lista.isPending ? (
            <FilasCargando columnas={5} />
          ) : lista.isError ? (
            <FilaMensaje columnas={5} error>{interpretarError(lista.error).message}</FilaMensaje>
          ) : datos?.elementos.length === 0 ? (
            <FilaMensaje columnas={5}>Sin intentos con estos filtros.</FilaMensaje>
          ) : (
            datos?.elementos.map((i) => {
              const r = resultadoAcceso(i)
              return (
                <TableRow key={i.id}>
                  <TableCell className="whitespace-nowrap">{formatoFecha(i.fecha)}</TableCell>
                  <TableCell>
                    {i.usuario ? (
                      <Link to="/personal/bitacora" search={{ vista: 'accesos', usuario: i.usuario.id, pagina: 1 }} className="text-primary underline-offset-4 hover:underline">
                        {i.usuario.correo ?? `#${i.usuario.id}`}
                      </Link>
                    ) : (
                      <span className="text-muted-foreground">Sin cuenta</span>
                    )}
                  </TableCell>
                  <TableCell>
                    <Chip tono={r.tono} tamano="chico" title={r.detalle}>{r.etiqueta}</Chip>
                  </TableCell>
                  <TableCell className="font-mono text-sd">
                    {i.ip ? (
                      <Link to="/personal/bitacora" search={{ vista: 'accesos', ip: i.ip, pagina: 1 }} className="text-primary underline-offset-4 hover:underline">
                        {i.ip}
                      </Link>
                    ) : (
                      '—'
                    )}
                  </TableCell>
                  <TableCell className="max-w-64 truncate text-sd text-muted-foreground" title={i.agente ?? undefined}>
                    {i.agente ?? '—'}
                  </TableCell>
                </TableRow>
              )
            })
          )}
        </TableBody>
      </Table>
      <Paginacion pagina={filtros.pagina} porPagina={POR_PAGINA} total={datos?.total ?? 0} nombre="intentos" onCambiar={onPagina} />
    </MarcoTabla>
  )
}
