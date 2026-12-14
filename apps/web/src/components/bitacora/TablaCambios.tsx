import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarBitacoraQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import type { ListarBitacoraParams } from '@/lib/api/modelos'
import { nombreTabla } from '@/lib/bitacora'
import { formatoFecha } from '@/lib/formato'

const POR_PAGINA = 25

/** Cambios en tablas (triggers) y eventos de dominio. Los campos sensibles llegan como "[protegido]". */
export function TablaCambios({ filtros, onPagina }: { filtros: ListarBitacoraParams & { pagina: number }; onPagina: (p: number) => void }) {
  const lista = useQuery(getListarBitacoraQueryOptions({ ...filtros, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data
  return (
    <MarcoTabla>
      <Table aria-label="Cambios en el sistema">
        <TableHeader>
          <TableRow className="hover:bg-transparent">
            <TableHead>Fecha</TableHead>
            <TableHead>Usuario</TableHead>
            <TableHead>Acción</TableHead>
            <TableHead>Tabla</TableHead>
            <TableHead>Registro</TableHead>
            <TableHead>Cambios</TableHead>
          </TableRow>
        </TableHeader>
        <TableBody>
          {lista.isPending ? (
            <FilasCargando columnas={6} />
          ) : lista.isError ? (
            <FilaMensaje columnas={6} error>{interpretarError(lista.error).message}</FilaMensaje>
          ) : datos?.elementos.length === 0 ? (
            <FilaMensaje columnas={6}>Sin eventos con estos filtros.</FilaMensaje>
          ) : (
            datos?.elementos.map((e) => (
              <TableRow key={e.id} className="align-top">
                <TableCell>{formatoFecha(e.fecha)}</TableCell>
                <TableCell>
                  {e.usuario ? (
                    <Link to="/personal/bitacora" search={{ vista: 'cambios', usuario: e.usuario.id, pagina: 1 }} className="text-primary underline-offset-4 hover:underline">
                      {e.usuario.correo ?? `#${e.usuario.id}`}
                    </Link>
                  ) : (
                    'Sistema'
                  )}
                </TableCell>
                <TableCell className="font-mono">{e.accion}</TableCell>
                <TableCell title={e.entidad}>{nombreTabla(e.entidad)}</TableCell>
                <TableCell className="font-mono">{e.entidad_id}</TableCell>
                <TableCell className="whitespace-normal">
                  {e.cambios.length === 0 ? (
                    '—'
                  ) : (
                    <details>
                      <summary className="cursor-pointer font-semibold text-primary">
                        {e.cambios.length} {e.cambios.length === 1 ? 'campo' : 'campos'}
                      </summary>
                      <dl className="mt-2 grid grid-cols-[auto_1fr] gap-x-3 gap-y-1 font-mono text-xs">
                        {e.cambios.map((c) => (
                          <div key={c.campo} className="contents">
                            <dt className="text-muted-foreground">{c.campo}</dt>
                            <dd className="break-all">
                              {c.anterior != null && <span className="text-error-fg line-through">{c.anterior}</span>}
                              {c.anterior != null && ' → '}
                              {c.nuevo ?? '∅'}
                            </dd>
                          </div>
                        ))}
                      </dl>
                    </details>
                  )}
                </TableCell>
              </TableRow>
            ))
          )}
        </TableBody>
      </Table>
      <Paginacion pagina={filtros.pagina} porPagina={POR_PAGINA} total={datos?.total ?? 0} nombre="eventos" onCambiar={onPagina} />
    </MarcoTabla>
  )
}
