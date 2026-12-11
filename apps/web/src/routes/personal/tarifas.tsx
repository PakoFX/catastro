import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { AccionesTarifa } from '@/components/catalogos/AccionesTarifa'
import { DialogoTarifa } from '@/components/catalogos/DialogoTarifa'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarTarifasQueryKey, getListarTarifasQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { formatoPesos } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE as TRAMITES } from '@/lib/tramites'

const POR_PAGINA = 20

export const Route = createFileRoute('/personal/tarifas')({
  validateSearch: z.object({
    tipo_tramite: z.string().optional().catch(undefined),
    pagina: z.coerce.number().int().min(1).catch(1),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['catalogo:administrar:todos']),
  head: () => ({ meta: [{ title: 'Tarifas · Backoffice Catastro' }] }),
  component: Tarifas,
})

const dia = (f?: string | null) => (f ? new Date(`${f}T12:00:00`).toLocaleDateString('es-MX', { dateStyle: 'medium' }) : 'Sin fin')

function Tarifas() {
  const b = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const queryClient = useQueryClient()
  const lista = useQuery(getListarTarifasQueryOptions({ ...b, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data
  const refrescar = (mensaje = 'Tarifa publicada') => {
    queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarTarifasQueryKey()[0]) })
    toast.success(mensaje)
  }

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Tarifas" descripcion="Cada cambio es una versión nueva con su vigencia. Lo que ya se cobró no se edita; una versión programada se puede cancelar.">
        <Button asChild variant="outline">
          <Link to="/personal/catalogos" search={{}}>Otros catálogos</Link>
        </Button>
        <DialogoTarifa onHecho={() => refrescar()} />
      </EncabezadoPagina>
      <BarraFiltros>
        <FiltroOpciones
          id="f-tramite"
          etiqueta="Trámite"
          valor={b.tipo_tramite}
          opciones={Object.entries(TRAMITES).map(([valor, etiqueta]) => ({ valor, etiqueta }))}
          onCambiar={(tipo_tramite) => navegar({ search: { tipo_tramite, pagina: 1 } })}
        />
      </BarraFiltros>
      <MarcoTabla>
        <Table aria-label="Tarifas">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Trámite</TableHead>
              <TableHead>Concepto</TableHead>
              <TableHead className="text-right">Monto</TableHead>
              <TableHead>Vigente desde</TableHead>
              <TableHead>Hasta</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead className="text-right">
                <span className="sr-only">Acciones</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={7} />
            ) : lista.isError ? (
              <FilaMensaje columnas={7} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={7}>No hay tarifas para este trámite.</FilaMensaje>
            ) : (
              datos?.elementos.map((t) => (
                <TableRow key={t.id}>
                  <TableCell>{TRAMITES[t.tipo_tramite] ?? t.tipo_tramite}</TableCell>
                  <TableCell>{t.concepto}</TableCell>
                  <TableCell className="text-right font-semibold tabular-nums">
                    {t.unidad_cobro === 'MXN' ? formatoPesos(t.monto) : `${t.monto} ${t.unidad_cobro}`}
                  </TableCell>
                  <TableCell>{dia(t.vigencia_desde)}</TableCell>
                  <TableCell>{dia(t.vigencia_hasta)}</TableCell>
                  <TableCell>
                    <Chip tono={t.vigente ? 'exito' : 'neutro'} tamano="chico">
                      {t.vigente ? 'Vigente' : t.vigencia_desde > new Date().toISOString().slice(0, 10) ? 'Programada' : 'Histórica'}
                    </Chip>
                  </TableCell>
                  <TableCell className="text-right">
                    <AccionesTarifa tarifa={t} onHecho={refrescar} />
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
        <Paginacion pagina={b.pagina} porPagina={POR_PAGINA} total={datos?.total ?? 0} nombre="tarifas" onCambiar={(pagina) => navegar({ search: (s) => ({ ...s, pagina }) })} />
      </MarcoTabla>
    </AnchoPagina>
  )
}
