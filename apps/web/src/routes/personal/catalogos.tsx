import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute, useNavigate } from '@tanstack/react-router'
import { z } from 'zod'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarCatalogosQueryOptions, getVerCatalogoQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { cn } from '@/lib/utils'

const POR_PAGINA = 25

export const Route = createFileRoute('/personal/catalogos')({
  validateSearch: z.object({
    clave: z.string().optional().catch(undefined),
    pagina: z.coerce.number().int().min(1).optional().catch(undefined),
  }),
  head: () => ({ meta: [{ title: 'Catálogos · Backoffice Catastro' }] }),
  component: Catalogos,
})

// ponytail: catálogos de solo lectura; solo las tarifas se versionan desde la UI.
function Catalogos() {
  const { clave, pagina = 1 } = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const catalogos = useQuery(getListarCatalogosQueryOptions())
  const activo = clave ?? catalogos.data?.data.elementos.find((c) => c.clave !== 'tarifa')?.clave
  const tabla = useQuery({
    ...getVerCatalogoQueryOptions(activo ?? '', { pagina, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }),
    enabled: !!activo,
  })
  const t = tabla.data?.data

  return (
    <div className="mx-auto flex max-w-7xl flex-col gap-6">
      <EncabezadoPagina titulo="Catálogos" descripcion="Valores de referencia del sistema: documentos, requisitos, tipologías, valores unitarios y días inhábiles." />
      <div className="grid gap-6 lg:grid-cols-[16rem_1fr]">
        <nav aria-label="Catálogos" className="flex flex-col gap-1 rounded-xl border bg-card p-2">
          {catalogos.data?.data.elementos.map((c) =>
            c.clave === 'tarifa' ? (
              <Link key={c.clave} to="/personal/tarifas" search={{ pagina: 1 }} className="flex justify-between rounded-lg px-3 py-2 hover:bg-accent">
                {c.nombre} <span className="tabular-nums text-muted-foreground">{c.registros}</span>
              </Link>
            ) : (
              <button
                key={c.clave}
                type="button"
                aria-current={c.clave === activo ? 'true' : undefined}
                onClick={() => navegar({ search: { clave: c.clave } })}
                className={cn('flex justify-between rounded-lg px-3 py-2 text-left hover:bg-accent', c.clave === activo && 'bg-secondary font-semibold text-primary')}
              >
                {c.nombre} <span className="tabular-nums text-muted-foreground">{c.registros}</span>
              </button>
            ),
          )}
        </nav>
        <MarcoTabla>
          <Table>
            <TableHeader>
              <TableRow className="hover:bg-transparent">
                {(t?.columnas ?? ['…']).map((c) => (
                  <TableHead key={c}>{c}</TableHead>
                ))}
              </TableRow>
            </TableHeader>
            <TableBody>
              {tabla.isPending ? (
                <FilasCargando columnas={t?.columnas.length ?? 4} />
              ) : tabla.isError ? (
                <FilaMensaje columnas={1}>{interpretarError(tabla.error).message}</FilaMensaje>
              ) : t?.elementos.length === 0 ? (
                <FilaMensaje columnas={t.columnas.length}>Catálogo vacío.</FilaMensaje>
              ) : (
                t?.elementos.map((fila, i) => (
                  <TableRow key={i}>
                    {fila.map((v, j) => (
                      <TableCell key={j} className="max-w-72 truncate" title={v ?? undefined}>{v ?? '—'}</TableCell>
                    ))}
                  </TableRow>
                ))
              )}
            </TableBody>
          </Table>
          <Paginacion pagina={pagina} porPagina={POR_PAGINA} total={t?.total ?? 0} nombre="registros" onCambiar={(p) => navegar({ search: (s) => ({ ...s, pagina: p }) })} />
        </MarcoTabla>
      </div>
    </div>
  )
}
