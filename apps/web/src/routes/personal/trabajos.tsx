import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { toast } from 'sonner'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableHead, TableHeader, TableRow, TableCell } from '@/components/ui/table'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { interpretarError } from '@/lib/api/cliente'
import {
  getListarTrabajosQueryKey,
  getListarTrabajosQueryOptions,
  getResumenTrabajosQueryOptions,
  useDescartarTrabajo,
  useReintentarTrabajo,
} from '@/lib/api/endpoints/trabajos/trabajos'
import { EstadoTrabajo } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'

const POR_PAGINA = 20
const busqueda = z.object({
  estado: EstadoTrabajo.catch('fallido'),
  pagina: z.coerce.number().int().min(1).catch(1),
})

export const Route = createFileRoute('/personal/trabajos')({
  validateSearch: busqueda,
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['trabajo:administrar:todos']),
  head: () => ({ meta: [{ title: 'Trabajos en cola · Backoffice Catastro' }] }),
  component: Trabajos,
})

const ESTADOS = [
  { valor: 'fallido', etiqueta: 'Fallidos', tono: 'error' },
  { valor: 'pendiente', etiqueta: 'Pendientes', tono: 'aviso' },
  { valor: 'en_curso', etiqueta: 'En curso', tono: 'info' },
  { valor: 'terminado', etiqueta: 'Terminados', tono: 'exito' },
  { valor: 'descartado', etiqueta: 'Descartados', tono: 'neutro' },
] as const

const TIPOS: Record<string, string> = {
  enviar_correo: 'Enviar correo',
  consultar_cargo: 'Consultar cargo en Openpay',
  validar_documento: 'Validar documento',
}

const HORA = new Intl.DateTimeFormat('es-MX', { hour: '2-digit', minute: '2-digit', second: '2-digit', timeZone: 'America/Mexico_City' })

function Trabajos() {
  const { estado, pagina } = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const queryClient = useQueryClient()
  const resumen = useQuery(getResumenTrabajosQueryOptions())
  const lista = useQuery(getListarTrabajosQueryOptions({ estado, pagina, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const reintentar = useReintentarTrabajo()
  const descartar = useDescartarTrabajo()
  const base = getListarTrabajosQueryKey()[0]
  // Lista y resumen comparten prefijo de URL: se refrescan juntos.
  const refrescar = () => queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(base) })

  async function alReintentar(id: number) {
    try {
      await reintentar.mutateAsync({ id })
      toast.success(`El trabajo #${id} vuelve a la cola`)
    } catch (e) {
      toast.error(interpretarError(e).detalle ?? 'No se pudo reintentar')
    }
    refrescar()
  }

  const datos = lista.data?.data
  // #769: «Actualizar» se nota: se deshabilita mientras consulta y la hora (con segundos) cambia al terminar.
  const actualizando = lista.isFetching || resumen.isFetching
  const actualizado = Math.max(lista.dataUpdatedAt, resumen.dataUpdatedAt)
  const tono = ESTADOS.find((e) => e.valor === estado)?.tono ?? 'neutro'
  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina
        titulo="Trabajos en cola"
        descripcion="Correos, consultas a Openpay y tareas que corren después de cada trámite. Un fallido agotó sus intentos."
      >
        <p className="self-center text-sd text-muted-foreground" aria-live="polite">
          {actualizando ? 'Actualizando…' : actualizado > 0 && `Actualizado a las ${HORA.format(actualizado)}`}
        </p>
        <Button variant="outline" onClick={refrescar} disabled={actualizando}>
          Actualizar
        </Button>
      </EncabezadoPagina>

      <Tabs value={estado} onValueChange={(v) => navegar({ search: { estado: EstadoTrabajo.parse(v), pagina: 1 } })}>
        <TabsList className="h-auto flex-wrap">
          {ESTADOS.map(({ valor, etiqueta }) => (
            <TabsTrigger key={valor} value={valor}>
              {etiqueta}
              <span className="ml-1 tabular-nums text-muted-foreground">{resumen.data?.data[valor] ?? '…'}</span>
            </TabsTrigger>
          ))}
        </TabsList>
      </Tabs>

      <MarcoTabla>
        <Table aria-label="Trabajos en cola">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead className="w-20">#</TableHead>
              <TableHead>Tipo</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead className="text-right">Intentos</TableHead>
              <TableHead>{estado === 'terminado' || estado === 'descartado' ? 'Terminó' : 'Próximo intento'}</TableHead>
              <TableHead>Último error / motivo</TableHead>
              <TableHead className="text-right">Acciones</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={7} />
            ) : lista.isError ? (
              <FilaMensaje columnas={7} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={7}>No hay trabajos {ESTADOS.find((e) => e.valor === estado)?.etiqueta.toLowerCase()}.</FilaMensaje>
            ) : (
              datos?.elementos.map((t) => (
                <TableRow key={t.id}>
                  <TableCell className="font-mono">{t.id}</TableCell>
                  <TableCell>{TIPOS[t.tipo] ?? t.tipo}</TableCell>
                  <TableCell>
                    <Chip tono={tono} tamano="chico">
                      {ESTADOS.find((e) => e.valor === t.estado)?.etiqueta.replace(/s$/, '')}
                    </Chip>
                  </TableCell>
                  <TableCell className="text-right tabular-nums">
                    {t.intentos}/{t.max_intentos}
                  </TableCell>
                  <TableCell>{formatoFecha(t.terminado_en ?? t.ejecutar_en)}</TableCell>
                  <TableCell className="max-w-72 truncate" title={t.motivo_descarte ?? t.ultimo_error ?? undefined}>
                    {t.motivo_descarte ?? t.ultimo_error ?? '—'}
                  </TableCell>
                  <TableCell className="text-right">
                    {t.estado === 'fallido' && (
                      <div className="flex justify-end gap-2">
                        <Button size="sm" onClick={() => alReintentar(t.id)} disabled={reintentar.isPending}>
                          Reintentar
                        </Button>
                        <DialogoMotivo
                          disparador={<Button variant="outline" size="sm">Descartar</Button>}
                          titulo={`Descartar el trabajo #${t.id}`}
                          descripcion="Ya no se reintentará. El motivo y tu usuario quedan en la bitácora."
                          confirmar="Descartar trabajo"
                          minimo={10}
                          accion={(motivo) => descartar.mutateAsync({ id: t.id, data: { motivo } }).then(refrescar)}
                        />
                      </div>
                    )}
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
        <Paginacion
          pagina={pagina}
          porPagina={POR_PAGINA}
          total={datos?.total ?? 0}
          nombre="trabajos"
          onCambiar={(p) => navegar({ search: (s) => ({ ...s, pagina: p }) })}
        />
      </MarcoTabla>
    </AnchoPagina>
  )
}
