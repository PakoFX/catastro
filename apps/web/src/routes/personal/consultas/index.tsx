import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import { ChipConsulta } from '@/components/consultas/Conversacion'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros } from '@/components/datos/Filtro'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { SelectorOpciones } from '@/components/datos/SelectorOpciones'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getConsultasQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoFecha } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/personal/consultas/')({
  validateSearch: z.object({ todas: z.boolean().optional().catch(undefined) }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['tramite:ver:todos']),
  head: () => ({ meta: [{ title: 'Consultas de ciudadanos · Backoffice Catastro' }] }),
  component: Consultas,
})

const habiles = (n: number) => `${n} ${n === 1 ? 'día hábil' : 'días hábiles'}`

/**
 * #923 (RF-CAS-07): las consultas que atiende el Gestor y las libres (el Director y el Administrador ven todas). Primero
 * las que esperan respuesta desde hace más; pasado el plazo de 2 días hábiles salen en alerta.
 */
function Consultas() {
  const { todas } = Route.useSearch()
  const navegar = Route.useNavigate()
  const lista = useQuery(getConsultasQueryOptions({ abiertas: !todas }, { query: { refetchInterval: 30_000 } }))
  const filas = lista.data?.data
  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Consultas de ciudadanos"
        descripcion="Dudas que escribieron los ciudadanos. Contesta en 2 días hábiles como máximo y cierra la consulta cuando quede resuelta." />
      <BarraFiltros>
        <SelectorOpciones id="consultas-cuales" etiqueta="Mostrar" valor={todas ? 'todas' : undefined} todos="Abiertas"
          opciones={[{ valor: 'todas', etiqueta: 'Abiertas y cerradas' }]} className="w-full sm:w-56"
          onCambiar={(v) => navegar({ search: { todas: v === 'todas' || undefined } })} />
      </BarraFiltros>
      <MarcoTabla>
        <Table movil="filas" aria-label="Consultas de ciudadanos">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Espera</TableHead>
              <TableHead>Consulta</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>La atiende</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? <FilasCargando columnas={4} /> : lista.isError ? (
              <FilaMensaje columnas={4} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : filas?.length === 0 ? (
              <FilaMensaje columnas={4}>{todas ? 'No hay consultas.' : 'No hay consultas abiertas.'}</FilaMensaje>
            ) : filas?.map((c) => (
              <TableRow key={c.id}>
                <TableCell etiquetaMovil="Espera" className="whitespace-normal">
                  {c.dias_sin_respuesta != null ? (
                    <span className={`block ${c.atrasada ? 'font-semibold text-destructive' : ''}`}>
                      {c.dias_sin_respuesta <= 0 ? 'Llegó hoy' : `Sin respuesta desde hace ${habiles(c.dias_sin_respuesta)}`}
                    </span>
                  ) : <span className="block text-muted-foreground">—</span>}
                  <span className="block text-sd text-muted-foreground">Último mensaje: {formatoFecha(c.ultimo_en)}</span>
                </TableCell>
                <TableCell etiquetaMovil="Consulta" className="whitespace-normal">
                  <Link to="/personal/consultas/$id" params={{ id: c.id }} className="font-semibold text-primary underline">
                    {c.folio ? `Consulta sobre ${c.folio}` : 'Consulta general'}
                  </Link>
                  {c.folio && <span className="block">{TIPOS_TRAMITE[c.tipo ?? ''] ?? c.tipo}</span>}
                  <span className="block text-sd text-muted-foreground">{c.solicitante}</span>
                </TableCell>
                <TableCell etiquetaMovil="Estado"><ChipConsulta consulta={c} personal /></TableCell>
                <TableCell etiquetaMovil="La atiende" className={c.gestor ? 'whitespace-normal' : 'whitespace-normal text-muted-foreground'}>
                  {c.gestor ?? 'Libre: la toma quien conteste'}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </MarcoTabla>
    </AnchoPagina>
  )
}
