import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { AccionesConcepto, diaTarifa } from '@/components/catalogos/AccionesTarifa'
import { DialogoTarifa } from '@/components/catalogos/DialogoTarifa'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getConceptosTarifaQueryOptions, getListarTarifasQueryKey } from '@/lib/api/endpoints/administracion/administracion'
import type { ConceptoTarifaFila } from '@/lib/api/modelos/conceptoTarifaFila.zod'
import { formatoPesos } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE as TRAMITES } from '@/lib/tramites'

export const Route = createFileRoute('/personal/tarifas')({
  validateSearch: z.object({
    tipo_tramite: z.string().optional().catch(undefined),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['catalogo:administrar:todos']),
  head: () => ({ meta: [{ title: 'Tarifas · Backoffice Catastro' }] }),
  component: Tarifas,
})

/** #860: qué pasa después con el precio: el cambio programado o el día en que se deja de cobrar. */
function Proximo({ c }: { c: ConceptoTarifaFila }) {
  if (c.programada) return <>Cambia a {formatoPesos(c.programada.monto)} el {diaTarifa(c.programada.vigencia_desde)}</>
  if (c.ultimo_dia) return <>Se deja de cobrar después del {diaTarifa(c.ultimo_dia)}</>
  return <span className="text-muted-foreground">Sin cambios programados</span>
}

function Tarifas() {
  const b = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const queryClient = useQueryClient()
  const lista = useQuery(getConceptosTarifaQueryOptions(b, { query: { placeholderData: (p) => p } }))
  const conceptos = lista.data?.data.elementos
  const refrescar = (mensaje = 'Concepto publicado') => {
    // La lista por concepto y los historiales comparten el prefijo …/api/v1/tarifas.
    queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarTarifasQueryKey()[0]) })
    toast.success(mensaje)
  }

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina
        titulo="Tarifas"
        descripcion="Un renglón por concepto con el precio de hoy. Cambiar el precio guarda el anterior en el historial; un cambio que todavía no empieza se puede corregir o cancelar."
      >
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
          onCambiar={(tipo_tramite) => navegar({ search: { tipo_tramite } })}
        />
      </BarraFiltros>
      <MarcoTabla>
        <Table aria-label="Tarifas">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Trámite</TableHead>
              <TableHead>Concepto</TableHead>
              <TableHead className="text-right">Precio de hoy</TableHead>
              <TableHead>Desde</TableHead>
              <TableHead>Próximo cambio</TableHead>
              <TableHead className="text-right">
                <span className="sr-only">Acciones</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={6} />
            ) : lista.isError ? (
              <FilaMensaje columnas={6} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : conceptos?.length === 0 ? (
              <FilaMensaje columnas={6}>No hay tarifas para este trámite.</FilaMensaje>
            ) : (
              conceptos?.map((c) => (
                <TableRow key={`${c.tipo_tramite}|${c.concepto}`}>
                  <TableCell>{TRAMITES[c.tipo_tramite] ?? c.tipo_tramite}</TableCell>
                  <TableCell>{c.concepto}</TableCell>
                  <TableCell className="text-right font-semibold tabular-nums">
                    {c.vigente ? (
                      formatoPesos(c.vigente.monto)
                    ) : (
                      <Chip tono="aviso" tamano="chico">Sin precio hoy</Chip>
                    )}
                  </TableCell>
                  <TableCell>{c.vigente ? diaTarifa(c.vigente.vigencia_desde) : '—'}</TableCell>
                  <TableCell>
                    <Proximo c={c} />
                  </TableCell>
                  <TableCell className="text-right">
                    <AccionesConcepto concepto={c} onHecho={refrescar} />
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </MarcoTabla>
    </AnchoPagina>
  )
}
