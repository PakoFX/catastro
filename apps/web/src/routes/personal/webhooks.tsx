import { useQuery } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarWebhooksQueryOptions } from '@/lib/api/endpoints/pagos/pagos'
import { formatoFecha } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'

const POR_PAGINA = 20

export const Route = createFileRoute('/personal/webhooks')({
  validateSearch: z.object({ pagina: z.coerce.number().int().min(1).catch(1) }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['webhook:leer:todos']),
  head: () => ({ meta: [{ title: 'Webhooks de Openpay · Backoffice Catastro' }] }),
  component: Webhooks,
})

function Webhooks() {
  const { pagina } = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const lista = useQuery(getListarWebhooksQueryOptions({ pagina, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina
        titulo="Webhooks de Openpay"
        descripcion="Avisos recibidos. El estado de cada cargo se vuelve a consultar en Openpay antes de aplicarse; un aviso repetido no se procesa dos veces."
      />
      <MarcoTabla>
        <Table aria-label="Webhooks de Openpay">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Evento</TableHead>
              <TableHead>Cargo en Openpay</TableHead>
              <TableHead>Recibido</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Detalle</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={5} />
            ) : lista.isError ? (
              <FilaMensaje columnas={5} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={5}>Aún no llega ningún aviso de Openpay.</FilaMensaje>
            ) : (
              datos?.elementos.map((w) => (
                <TableRow key={w.id}>
                  <TableCell className="font-mono">{w.tipo}</TableCell>
                  <TableCell className="font-mono">{w.openpay_id}</TableCell>
                  <TableCell>{formatoFecha(w.recibido_en)}</TableCell>
                  <TableCell>
                    {w.error ? (
                      <Chip tono="error" tamano="chico">Con error</Chip>
                    ) : w.procesado_en ? (
                      <Chip tono="exito" tamano="chico">Procesado</Chip>
                    ) : (
                      <Chip tono="aviso" tamano="chico">En cola</Chip>
                    )}
                  </TableCell>
                  <TableCell className="max-w-72 truncate" title={w.error ?? undefined}>
                    {w.error ?? (w.procesado_en ? formatoFecha(w.procesado_en) : '—')}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
        <Paginacion pagina={pagina} porPagina={POR_PAGINA} total={datos?.total ?? 0} nombre="avisos" onCambiar={(p) => navegar({ search: { pagina: p } })} />
      </MarcoTabla>
    </AnchoPagina>
  )
}
