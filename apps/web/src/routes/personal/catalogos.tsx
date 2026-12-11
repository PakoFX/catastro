import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute, useNavigate } from '@tanstack/react-router'
import { z } from 'zod'

import { AccionesFila, EDITABLES, NuevoRegistro, useDocumentos } from '@/components/catalogos/EdicionCatalogo'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarCatalogosQueryKey, getListarCatalogosQueryOptions, getVerCatalogoQueryKey, getVerCatalogoQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { cn } from '@/lib/utils'

const POR_PAGINA = 25

export const Route = createFileRoute('/personal/catalogos')({
  validateSearch: z.object({
    clave: z.string().optional().catch(undefined),
    pagina: z.coerce.number().int().min(1).optional().catch(undefined),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['catalogo:administrar:todos']),
  head: () => ({ meta: [{ title: 'Catálogos · Backoffice Catastro' }] }),
  component: Catalogos,
})

// ponytail: tabla genérica; solo días inhábiles, tipos de documento y requisitos se editan aquí (tarifas en su pantalla).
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
  const editable = !!activo && EDITABLES.includes(activo)
  const documentos = useDocumentos(activo === 'requisito_tramite')
  const qc = useQueryClient()
  const recargar = () => {
    for (const k of [getVerCatalogoQueryKey('')[0], getListarCatalogosQueryKey()[0]])
      qc.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(k) })
  }
  const columnas = t?.columnas ?? ['…']
  const nCols = columnas.length + (editable ? 1 : 0)

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Catálogos" descripcion="Valores de referencia del sistema: documentos, requisitos, tipologías, valores unitarios y días inhábiles." />
      <div className="grid gap-6 lg:grid-cols-[16rem_1fr]">
        <nav aria-label="Catálogos" className="flex flex-col gap-1 rounded-xl border bg-card p-2">
          {catalogos.isPending && Array.from({ length: 8 }, (_, i) => <Skeleton key={i} className="h-10" />)}
          {catalogos.isError && <ErrorConsulta consulta={catalogos} />}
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
                className={cn('flex justify-between rounded-lg px-3 py-2 text-left hover:bg-accent', c.clave === activo && 'bg-secondary font-semibold text-secondary-foreground')}
              >
                {c.nombre} <span className={cn('tabular-nums', c.clave !== activo && 'text-muted-foreground')}>{c.registros}</span>
              </button>
            ),
          )}
        </nav>
        <div className="flex min-w-0 flex-col gap-3">
        {editable && (
          <div className="flex justify-end">
            <NuevoRegistro catalogo={activo} documentos={documentos.opciones} onHecho={recargar} />
          </div>
        )}
        <MarcoTabla>
          <Table aria-label="Elementos del catálogo">
            <TableHeader>
              <TableRow className="hover:bg-transparent">
                {columnas.map((c) => (
                  <TableHead key={c}>{c === 'tipo_documento_id' ? 'documento' : c}</TableHead>
                ))}
                {editable && <TableHead><span className="sr-only">Acciones</span></TableHead>}
              </TableRow>
            </TableHeader>
            <TableBody>
              {catalogos.isError && !activo ? (
                <FilaMensaje columnas={nCols}>Sin catálogo elegido.</FilaMensaje>
              ) : tabla.isPending ? (
                <FilasCargando columnas={t ? nCols : 4} />
              ) : tabla.isError ? (
                <FilaMensaje columnas={nCols} error>{interpretarError(tabla.error).message}</FilaMensaje>
              ) : t?.elementos.length === 0 ? (
                <FilaMensaje columnas={nCols}>Catálogo vacío.</FilaMensaje>
              ) : (
                t?.elementos.map((fila, i) => {
                  const registro = Object.fromEntries(t.columnas.map((c, j) => [c, fila[j]]))
                  const clave = documentos.clavePorId(registro.tipo_documento_id ?? null)
                  return (
                    <TableRow key={i}>
                      {fila.map((v, j) => {
                        const valor = t.columnas[j] === 'tipo_documento_id' ? clave : v
                        return (
                          <TableCell key={j} className="max-w-72 truncate" title={valor ?? undefined}>{valor ?? '—'}</TableCell>
                        )
                      })}
                      {editable && (
                        <TableCell className="w-0 text-right">
                          <AccionesFila catalogo={activo} fila={registro} clave={clave} documentos={documentos.opciones} onHecho={recargar} />
                        </TableCell>
                      )}
                    </TableRow>
                  )
                })
              )}
            </TableBody>
          </Table>
          <Paginacion pagina={pagina} porPagina={POR_PAGINA} total={t?.total ?? 0} nombre="registros" onCambiar={(p) => navegar({ search: (s) => ({ ...s, pagina: p }) })} />
        </MarcoTabla>
        </div>
      </div>
    </AnchoPagina>
  )
}
