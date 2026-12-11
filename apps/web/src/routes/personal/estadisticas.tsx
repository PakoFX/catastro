import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { Download, FileText } from 'lucide-react'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { Indicador } from '@/components/datos/Indicador'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { CoberturaColonias } from '@/components/estadisticas/CoberturaColonias'
import { MapaCobertura } from '@/components/estadisticas/MapaCobertura'
import { ReporteAdeudo } from '@/components/estadisticas/ReporteAdeudo'
import { ReporteContribuyentesPredial, type GrupoPredialClave } from '@/components/estadisticas/ReporteContribuyentesPredial'
import { ReporteRecaudacion } from '@/components/estadisticas/ReporteRecaudacion'
import { ReporteTramites } from '@/components/estadisticas/ReporteTramites'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { ZONAS } from '@/lib/ordenes'
import { getEstadisticasCsvUrl, getEstadisticasPdfUrl, getEstadisticasServiciosQueryOptions } from '@/lib/api/endpoints/estadisticas/estadisticas'
import { exigirPermiso } from '@/lib/sesion-guardia'

const USOS = [
  { valor: 'habitacional', etiqueta: 'Habitacional' },
  { valor: 'comercial', etiqueta: 'Comercial' },
  { valor: 'industrial', etiqueta: 'Industrial' },
]
const pestanas = z.enum(['servicios', 'adeudo', 'contribuyentes', 'recaudacion', 'tramites'])
const gruposPredial = z.enum(['al_corriente', 'vencidos', 'un_anio', 'dos_anios', 'cinco_anios'])
const busqueda = z.object({
  pestana: pestanas.optional().catch(undefined),
  zona: z.enum(['urbana', 'suburbana', 'rural']).optional().catch(undefined),
  uso: z.enum(['habitacional', 'comercial', 'industrial']).optional().catch(undefined),
  grupo: gruposPredial.optional().catch(undefined),
})

export const Route = createFileRoute('/personal/estadisticas')({
  validateSearch: busqueda,
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['estadistica:ver:todos']),
  head: () => ({ meta: [{ title: 'Estadísticas · Backoffice Catastro' }] }),
  component: Estadisticas,
})

/** Los cuatro servicios del tablero (prototipo): agua, drenaje, alumbrado y pavimento. */
const TABLERO = 4

function Estadisticas() {
  const { pestana, grupo } = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })

  return (
    <AnchoPagina tipo="datos">
      <Tabs
        className="min-w-0 gap-6"
        value={pestana ?? 'servicios'}
        onValueChange={(valor) => {
          const siguiente = pestanas.parse(valor)
          void navegar({ search: (s) => ({ ...s, pestana: siguiente }) })
        }}
      >
        <TabsList aria-label="Reportes de estadísticas" className="grid w-full grid-cols-2 gap-1 group-data-[orientation=horizontal]/tabs:h-auto sm:w-fit sm:grid-cols-5">
          <TabsTrigger value="servicios" className="min-h-10">Servicios</TabsTrigger>
          <TabsTrigger value="adeudo" className="min-h-10">Adeudo</TabsTrigger>
          <TabsTrigger value="contribuyentes" className="min-h-10">Contribuyentes</TabsTrigger>
          <TabsTrigger value="recaudacion" className="min-h-10">Recaudación</TabsTrigger>
          <TabsTrigger value="tramites" className="min-h-10">Trámites</TabsTrigger>
        </TabsList>
        <TabsContent value="servicios"><Servicios /></TabsContent>
        <TabsContent value="adeudo"><ReporteAdeudo /></TabsContent>
        <TabsContent value="contribuyentes">
          <ReporteContribuyentesPredial
            grupo={grupo}
            onCambiarGrupo={(g?: GrupoPredialClave) => void navegar({ search: (s) => ({ ...s, pestana: 'contribuyentes', grupo: g }) })}
          />
        </TabsContent>
        <TabsContent value="recaudacion"><ReporteRecaudacion /></TabsContent>
        <TabsContent value="tramites"><ReporteTramites /></TabsContent>
      </Tabs>
    </AnchoPagina>
  )
}

function Servicios() {
  const { zona, uso } = Route.useSearch()
  const filtro = { zona, uso }
  const navegar = useNavigate({ from: Route.fullPath })
  const consulta = useQuery(getEstadisticasServiciosQueryOptions(filtro, { query: { placeholderData: keepPreviousData } }))
  const e = consulta.data?.data
  const sinValor = consulta.isError ? '—' : undefined
  const cobertura = (i: number) => (e ? `${Math.round(e.cobertura[i]?.porcentaje ?? 0)} %` : sinValor)
  const filtrar = (cambio: Partial<typeof filtro>) => navegar({ search: (s) => ({ ...s, ...cambio }) })

  return (
    <div className="flex flex-col gap-6">
      <EncabezadoPagina titulo="Servicios por colonia" descripcion="Porcentaje de predios activos con cada servicio · datos ficticios del prototipo">
        <Button variant="outline" asChild>
          <a href={getEstadisticasCsvUrl(filtro)} download>
            <Download aria-hidden /> CSV
          </a>
        </Button>
        <Button variant="outline" asChild>
          <a href={getEstadisticasPdfUrl(filtro)} target="_blank" rel="noreferrer">
            <FileText aria-hidden /> PDF<span className="sr-only"> (se abre en otra pestaña)</span>
          </a>
        </Button>
      </EncabezadoPagina>
      <BarraFiltros>
        <FiltroOpciones id="zona" etiqueta="Zona" valor={filtro.zona} opciones={ZONAS} onCambiar={(v) => filtrar({ zona: v as typeof filtro.zona })} />
        <FiltroOpciones id="uso" etiqueta="Uso" valor={filtro.uso} opciones={USOS} onCambiar={(v) => filtrar({ uso: v as typeof filtro.uso })} />
      </BarraFiltros>
      <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 xl:grid-cols-4">
        <Indicador titulo="Predios activos" valor={e?.predios ?? sinValor} />
        <Indicador titulo={`Con ${e?.cobertura[0]?.nombre.toLowerCase() ?? 'agua potable'}`} valor={cobertura(0)} />
        <Indicador titulo={`Con ${e?.cobertura[3]?.nombre.toLowerCase() ?? 'pavimento'}`} valor={cobertura(3)} />
        <Indicador titulo={`Calles con menos de ${e?.umbral ?? 5} servicios`} valor={e?.calles_bajo_umbral ?? sinValor} />
      </div>
      <CoberturaColonias
        servicios={e?.cobertura.slice(0, TABLERO).map((c) => c.nombre) ?? ['Agua potable', 'Drenaje', 'Alumbrado', 'Pavimento']}
        colonias={e?.colonias.map((c) => ({
          // #653: hay colonias con el mismo nombre (La Esperanza, Francisco Villa…): la clave es su id y, si el nombre
          // se repite, se distinguen por cuántos predios tienen.
          id: String(c.colonia_id ?? 'sin-colonia'),
          colonia: e.colonias.filter((o) => o.colonia === c.colonia).length > 1
            ? `${c.colonia} (${c.predios.toLocaleString('es-MX')} predios)`
            : c.colonia,
          porcentajes: c.porcentajes.slice(0, TABLERO),
        }))}
        error={consulta.isError && <ErrorConsulta consulta={consulta} />}
      />
      <MapaCobertura servicios={e?.cobertura.map((c) => c.nombre) ?? ['Agua potable']} colonias={e?.colonias} />
      <section className="flex flex-col gap-3" aria-labelledby="calles">
        <h2 id="calles" className="text-sh1">
          Calles con menos servicios
        </h2>
        <MarcoTabla>
          {/* En teléfono cada calle es una tarjeta: la columna de servicios ya no se corta. */}
          <Table aria-label="Predios por filtro" movil="filas">
            <TableHeader>
              <TableRow>
                <TableHead className="w-12">#</TableHead>
                <TableHead>Calle</TableHead>
                <TableHead>Colonia</TableHead>
                <TableHead className="text-right">Servicios disponibles</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {consulta.isError ? (
                <FilaMensaje columnas={4} error>No se pudieron cargar las calles.</FilaMensaje>
              ) : !e ? (
                <FilasCargando columnas={4} filas={10} />
              ) : e.calles.length === 0 ? (
                <FilaMensaje columnas={4}>No hay predios con ese filtro.</FilaMensaje>
              ) : (
                e.calles.map((c, i) => (
                  <TableRow key={`${c.calle}·${c.colonia}`}>
                    <TableCell etiquetaMovil="#" className="tabular-nums">{i + 1}</TableCell>
                    <TableCell etiquetaMovil="Calle">{c.calle}</TableCell>
                    <TableCell etiquetaMovil="Colonia">{c.colonia}</TableCell>
                    <TableCell etiquetaMovil="Servicios disponibles" className="tabular-nums sm:text-right">
                      {c.servicios} de {e.total_servicios}
                    </TableCell>
                  </TableRow>
                ))
              )}
            </TableBody>
          </Table>
        </MarcoTabla>
      </section>
    </div>
  )
}
