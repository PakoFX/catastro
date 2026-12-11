import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { DialogoProponerClasificacion, TablaClasificaciones } from '@/components/predios/Clasificaciones'
import { TablaVinculaciones } from '@/components/predios/TablaVinculaciones'
import { DialogoAltaExenta } from '@/components/predios/PrediosAjenos'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarOrdenesQueryOptions } from '@/lib/api/endpoints/ordenes/ordenes'
import { formatoFecha } from '@/lib/formato'
import { consultaSesion } from '@/lib/sesion'
import { ESTADOS_OT, estadoOt, folioOt } from '@/lib/ordenes'
import { PERMISOS_LISTA_ORDENES } from '@/lib/roles'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/personal/ordenes/')({
  validateSearch: z.object({ estado: z.string().optional().catch(undefined) }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, PERMISOS_LISTA_ORDENES),
  head: () => ({ meta: [{ title: 'Órdenes de trabajo · Backoffice Catastro' }] }),
  component: Ordenes,
})

// ponytail: sin paginación; las OT abiertas son pocas. Paginar si el histórico (cerradas) crece.
function Ordenes() {
  const { estado } = Route.useSearch()
  const navegar = Route.useNavigate()
  const lista = useQuery(getListarOrdenesQueryOptions({ estado }, { query: { placeholderData: (p) => p } }))
  const ordenes = lista.data?.data
  const permisos = useQuery(consultaSesion()).data?.data.permisos
  const abre = permisos?.includes('movimiento:abrir:exento')
  const autoriza = permisos?.includes('movimiento:autorizar:exento')
  const validaIdentidad = permisos?.includes('identidad:validar:todos')

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Órdenes de trabajo" descripcion="Altas por trazar y movimientos por autorizar, de la más vieja a la más nueva.">
        {abre && <DialogoProponerClasificacion />}
        {abre && <DialogoAltaExenta onAbierta={(t) => navegar({ to: '/personal/bandeja/$folio', params: { folio: t.folio } })} />}
      </EncabezadoPagina>
      <BarraFiltros>
        <FiltroOpciones
          id="estado"
          etiqueta="Estado"
          valor={estado}
          opciones={Object.entries(ESTADOS_OT).map(([valor, e]) => ({ valor, etiqueta: e.etiqueta }))}
          onCambiar={(v) => navegar({ search: { estado: v } })}
        />
      </BarraFiltros>
      <MarcoTabla>
        <Table movil="filas" aria-label="Órdenes de trabajo">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Orden</TableHead>
              <TableHead>Trámite</TableHead>
              <TableHead>Titular</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Abierta</TableHead>
              <TableHead>Editor</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={6} />
            ) : lista.isError ? (
              <FilaMensaje columnas={6} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : ordenes?.length === 0 ? (
              <FilaMensaje columnas={6}>No hay órdenes con este filtro.</FilaMensaje>
            ) : (
              ordenes?.map((o) => {
                const e = estadoOt(o.estado)
                return (
                  <TableRow key={o.id}>
                    <TableCell etiquetaMovil="Orden">
                      <Link to="/personal/ordenes/$id" params={{ id: o.id }} className="font-mono font-semibold text-primary underline">
                        {folioOt(o.id, o.abierta_en)}
                      </Link>
                      <span className="block text-sd text-muted-foreground">{TIPOS_TRAMITE[o.tipo] ?? o.tipo}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Trámite" className="font-mono">{o.tramite_folio}</TableCell>
                    <TableCell etiquetaMovil="Titular">{o.titular}</TableCell>
                    <TableCell etiquetaMovil="Estado">
                      <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
                    </TableCell>
                    <TableCell etiquetaMovil="Abierta">{formatoFecha(o.abierta_en)}</TableCell>
                    <TableCell etiquetaMovil="Editor">{o.editor ?? '—'}</TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </MarcoTabla>
      {(abre || autoriza) && <TablaClasificaciones decide={Boolean(autoriza)} />}
      {validaIdentidad && <TablaVinculaciones />}
    </AnchoPagina>
  )
}
