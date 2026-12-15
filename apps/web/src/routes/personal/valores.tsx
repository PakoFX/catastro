import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { useState } from 'react'
import { toast } from 'sonner'
import { Building2, LandPlot, MapPinned, UtilityPole, Upload } from 'lucide-react'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { DialogoFormulario, type CampoDialogo } from '@/components/datos/DialogoFormulario'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Panel } from '@/components/datos/Panel'
import { DialogoImportarTrazo } from '@/components/editor/DialogoImportarTrazo'
import { MapaPropuestaManzana } from '@/components/mapa/MapaPropuestaManzana'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import {
  getCatalogoValoresQueryOptions,
  getPropuestasValorQueryKey,
  getPropuestasValorQueryOptions,
  useAnularValor,
  useDecidirValor,
  useProponerValor,
} from '@/lib/api/endpoints/administracion/administracion'
import type { CatalogoValoresOutput, PropuestaValorOutput, SolicitudValor } from '@/lib/api/modelos'
import { formatoDia, formatoFecha, hoyLocal } from '@/lib/formato'
import type { Vertice } from '@/lib/ordenes'
import { consultaSesion } from '@/lib/sesion'
import { exigirPermiso } from '@/lib/sesion-guardia'

const ESTADOS = {
  por_autorizar: { etiqueta: 'Por autorizar', tono: 'info' },
  aprobada: { etiqueta: 'Aprobada', tono: 'exito' },
  devuelta: { etiqueta: 'Devuelta', tono: 'aviso' },
  rechazada: { etiqueta: 'Rechazada', tono: 'error' },
  anulada: { etiqueta: 'Anulada', tono: 'neutro' },
} as const

export const Route = createFileRoute('/personal/valores')({
  validateSearch: z.object({ estado: z.enum(['por_autorizar', 'aprobada', 'devuelta', 'rechazada', 'anulada']).optional().catch(undefined) }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['valor:proponer:todos', 'valor:autorizar:todos']),
  head: () => ({ meta: [{ title: 'Zonas y valores · Backoffice Catastro' }] }),
  component: Valores,
})

/** RF-VAL-01: el Gestor propone zonas, manzanas, servicios y valores; el Director decide. */
function Valores() {
  const { estado } = Route.useSearch()
  const navegar = Route.useNavigate()
  const lista = useQuery(getPropuestasValorQueryOptions({ estado }, { query: { placeholderData: (p) => p } }))
  const permisos = useQuery(consultaSesion()).data?.data.permisos ?? []
  const propone = permisos.includes('valor:proponer:todos')
  const autoriza = permisos.includes('valor:autorizar:todos')
  const filas = lista.data?.data
  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Zonas y valores" descripcion="Nada cambia en el padrón ni en los avalúos hasta que el Director aprueba." />
      {propone && <Proponer />}
      <BarraFiltros>
        <FiltroOpciones
          id="estado"
          etiqueta="Estado"
          valor={estado}
          opciones={Object.entries(ESTADOS).map(([valor, e]) => ({ valor, etiqueta: e.etiqueta }))}
          onCambiar={(v) => navegar({ search: { estado: v as keyof typeof ESTADOS | undefined } })}
        />
      </BarraFiltros>
      <MarcoTabla>
        <Table movil="filas" aria-label="Propuestas de valores">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Cambio</TableHead>
              <TableHead>Desde</TableHead>
              <TableHead className="text-right">Predios que cambian</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>
                <span className="sr-only">Acciones</span>
              </TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={5} />
            ) : lista.isError ? (
              <FilaMensaje columnas={5} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : filas?.length === 0 ? (
              <FilaMensaje columnas={5}>No hay propuestas.</FilaMensaje>
            ) : (
              filas?.map((p) => <Fila key={p.id} p={p} autoriza={autoriza} />)
            )}
          </TableBody>
        </Table>
      </MarcoTabla>
    </AnchoPagina>
  )
}

const DECISIONES = [
  { decision: 'aprueba', boton: 'Aprobar', descripcion: 'El cambio se aplica al padrón.', variante: 'default' },
  { decision: 'devuelve', boton: 'Devolver', descripcion: 'El Gestor ve el motivo y puede proponer otra vez.', variante: 'outline' },
  { decision: 'rechaza', boton: 'Rechazar', descripcion: 'Nada cambia.', variante: 'destructive' },
] as const

// Zona, servicio y manzana valen desde el día en que el Director los aprueba (RF-VAL-01).
const SIN_VIGENCIA = new Set(['zona', 'servicio', 'manzana'])

function Fila({ p, autoriza }: { p: PropuestaValorOutput; autoriza: boolean }) {
  const queryClient = useQueryClient()
  const decidir = useDecidirValor()
  const e = ESTADOS[p.estado as keyof typeof ESTADOS] ?? ESTADOS.por_autorizar
  const anular = useAnularValor()
  const decidible = autoriza && p.estado === 'por_autorizar'
  // #696: un valor aprobado que aún no entra en vigor se anula; el que regía antes sigue.
  const anulable = autoriza && p.anulable
  return (
    <TableRow>
      {/* #695: el cambio se parte en renglones para que Estado y los botones del Director quepan sin desplazar. */}
      <TableCell etiquetaMovil="Cambio" className="min-w-64 whitespace-normal">
        <span className="block font-semibold">{p.descripcion}</span>
        {/* El Director compara contra lo que rige hoy antes de decidir. */}
        {p.actual && <span className="block text-sd">Hoy: {p.actual}</span>}
        <span className="block text-sd text-muted-foreground">{p.motivo}</span>
        <span className="block text-sd text-muted-foreground">
          Propuesta {p.propuesta_por ? `por ${p.propuesta_por} ` : ''}el {formatoFecha(p.propuesta_en)}
        </span>
        {p.motivo_decision && <span className="block text-sd">Director: {p.motivo_decision}</span>}
        {p.poligono && p.poligono.length >= 3 && <VerEnMapa p={p} poligono={p.poligono} />}
      </TableCell>
      <TableCell etiquetaMovil="Desde">
        {p.estado === 'por_autorizar' && SIN_VIGENCIA.has(p.tipo) ? 'Al aprobarse' : formatoDia(p.desde)}
      </TableCell>
      <TableCell etiquetaMovil="Predios que cambian" className="tabular-nums sm:text-right">{p.afectados.toLocaleString('es-MX')}</TableCell>
      <TableCell etiquetaMovil="Estado">
        <Chip tono={e.tono} tamano="chico">
          {e.etiqueta}
        </Chip>
      </TableCell>
      <TableCell etiquetaMovil={decidible || anulable ? 'Acciones' : undefined}>
        {anulable && (
          <DialogoMotivo
            disparador={<Button variant="outline">Anular</Button>}
            titulo={`Anular: ${p.descripcion}`}
            descripcion={`Aún no entra en vigor (vale desde el ${formatoDia(p.desde)}). Se descarta y sigue el valor anterior; después el Gestor puede proponer el correcto.`}
            confirmar="Anular"
            variante="destructive"
            minimo={5}
            accion={async (motivo) => {
              await anular.mutateAsync({ id: p.id, data: { motivo } })
              await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
              toast.success('Valor anulado')
            }}
          />
        )}
        {decidible && (
          <div className="flex flex-wrap gap-2">
            {DECISIONES.map((d) => (
              <DialogoMotivo
                key={d.decision}
                disparador={<Button variant={d.variante}>{d.boton}</Button>}
                titulo={`${d.boton}: ${p.descripcion}`}
                descripcion={d.descripcion}
                confirmar={d.boton}
                variante={d.decision === 'rechaza' ? 'destructive' : 'default'}
                minimo={d.decision === 'aprueba' ? undefined : 5}
                accion={async (motivo) => {
                  await decidir.mutateAsync({ id: p.id, data: { decision: d.decision, motivo: motivo || null } })
                  await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
                  toast.success('Decisión guardada')
                }}
              />
            ))}
          </div>
        )}
      </TableCell>
    </TableRow>
  )
}

/** #490: el Director ve la manzana propuesta, el lote que la originó y su región antes de decidir. */
function VerEnMapa({ p, poligono }: { p: PropuestaValorOutput; poligono: number[][] }) {
  return (
    <Dialog>
      <DialogTrigger asChild>
        <Button variant="link" className="h-auto px-0">
          Ver en el mapa
        </Button>
      </DialogTrigger>
      <DialogContent className="sm:max-w-3xl">
        <DialogHeader>
          <DialogTitle>{p.descripcion}</DialogTitle>
          <DialogDescription>{p.motivo}</DialogDescription>
        </DialogHeader>
        <MapaPropuestaManzana poligono={poligono} lote={p.lote} region={p.region_id} />
      </DialogContent>
    </Dialog>
  )
}

const opciones = (l: CatalogoValoresOutput['colonias']) => l.map((o) => ({ valor: String(o.id), etiqueta: o.detalle ? `${o.nombre} (${o.detalle})` : o.nombre }))

function Proponer() {
  const queryClient = useQueryClient()
  const catalogo = useQuery(getCatalogoValoresQueryOptions()).data?.data
  const proponer = useProponerValor()
  if (!catalogo) return null

  async function enviar(data: SolicitudValor) {
    const r = await proponer.mutateAsync({ data })
    await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
    toast.success(`Propuesta enviada: cambia ${r.data.afectados.toLocaleString('es-MX')} predios`)
  }
  const hoy = hoyLocal()
  const motivo: CampoDialogo = { nombre: 'motivo', etiqueta: 'Motivo', tipo: 'area', minimo: 5 }
  const desde: CampoDialogo = { nombre: 'desde', etiqueta: 'Vale desde', tipo: 'date', inicial: hoy }
  const valor: CampoDialogo = { nombre: 'valor_m2', etiqueta: 'Valor por m²' }
  const base = { valor_m2: null, tipo_zona: null, servicio: null, disponible: null, numero: null, poligono: null }
  return (
    <Panel titulo="Proponer un cambio">
      <div className="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
        <DialogoFormulario
          disparador={<Button variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary"><LandPlot aria-hidden className="size-5" />Valor de suelo</Button>}
          titulo="Valor de suelo"
          descripcion="Se aplica a las calles de la colonia."
          confirmar="Proponer"
          campos={[{ nombre: 'objetivo', etiqueta: 'Colonia', tipo: 'buscable', opciones: opciones(catalogo.colonias) }, valor, desde, motivo]}
          accion={(v) => enviar({ ...base, tipo: 'suelo', objetivo: Number(v.objetivo), valor_m2: v.valor_m2!, desde: v.desde!, motivo: v.motivo! })}
        />
        <DialogoFormulario
          disparador={<Button variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary"><Building2 aria-hidden className="size-5" />Valor de construcción</Button>}
          titulo="Valor de construcción"
          descripcion="Se aplica a las construcciones de esa tipología."
          confirmar="Proponer"
          campos={[{ nombre: 'objetivo', etiqueta: 'Tipología', tipo: 'opciones', opciones: opciones(catalogo.tipologias) }, valor, desde, motivo]}
          accion={(v) => enviar({ ...base, tipo: 'construccion', objetivo: Number(v.objetivo), valor_m2: v.valor_m2!, desde: v.desde!, motivo: v.motivo! })}
        />
        <DialogoFormulario
          disparador={<Button variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary"><MapPinned aria-hidden className="size-5" />Zona</Button>}
          titulo="Zona de una región"
          descripcion="Vale desde que se aprueba."
          confirmar="Proponer"
          campos={[
            { nombre: 'objetivo', etiqueta: 'Región', tipo: 'buscable', opciones: opciones(catalogo.regiones) },
            {
              nombre: 'tipo_zona',
              etiqueta: 'Zona',
              tipo: 'opciones',
              opciones: [
                { valor: 'urbana', etiqueta: 'Urbana' },
                { valor: 'suburbana', etiqueta: 'Suburbana' },
                { valor: 'rural', etiqueta: 'Rural' },
              ],
            },
            motivo,
          ]}
          accion={(v) => enviar({ ...base, tipo: 'zona', objetivo: Number(v.objetivo), tipo_zona: v.tipo_zona!, desde: hoy, motivo: v.motivo! })}
        />
        <DialogoFormulario
          disparador={<Button variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary"><UtilityPole aria-hidden className="size-5" />Servicio</Button>}
          titulo="Servicio de una colonia"
          descripcion="Vale desde que se aprueba."
          confirmar="Proponer"
          campos={[
            { nombre: 'objetivo', etiqueta: 'Colonia', tipo: 'buscable', opciones: opciones(catalogo.colonias) },
            {
              nombre: 'servicio',
              etiqueta: 'Servicio',
              tipo: 'opciones',
              opciones: catalogo.servicios.map((s) => ({ valor: s, etiqueta: s.replaceAll('_', ' ') })),
            },
            {
              nombre: 'disponible',
              etiqueta: '¿Lo tiene?',
              tipo: 'opciones',
              opciones: [
                { valor: 'si', etiqueta: 'Sí' },
                { valor: 'no', etiqueta: 'No' },
              ],
            },
            motivo,
          ]}
          accion={(v) =>
            enviar({ ...base, tipo: 'servicio', objetivo: Number(v.objetivo), servicio: v.servicio!, disponible: v.disponible === 'si', desde: hoy, motivo: v.motivo! })
          }
        />
      </div>
      <Manzana enviar={(numero, poligono, m) => enviar({ ...base, tipo: 'manzana', objetivo: null, numero, poligono, desde: hoy, motivo: m })} />
    </Panel>
  )
}

/**
 * La manzana se trae de un archivo KML o CSV (o del cuadro de construcción pegado), con vista previa; el servidor
 * revisa que no se encime ni salga de su región. #696: antes era un `<input type="file">` sin forma de botón.
 */
function Manzana({ enviar }: { enviar: (numero: number, poligono: Vertice[], motivo: string) => Promise<void> }) {
  const [poligono, setPoligono] = useState<Vertice[]>()

  return (
    <div className="flex flex-wrap items-end gap-3">
      <DialogoImportarTrazo lotesEsperados={1} titulo="Importar manzana" onAplicar={(lotes) => setPoligono(lotes[0])}>
        <Button type="button" variant="secondary" className="h-auto min-h-12 max-w-full whitespace-normal">
          <Upload aria-hidden /> Importar manzana (KML o CSV)
        </Button>
      </DialogoImportarTrazo>
      {poligono && (
        <DialogoFormulario
          disparador={<Button variant="outline">Proponer manzana</Button>}
          titulo="Nueva manzana"
          descripcion={`Polígono de ${poligono.length} vértices. La región se deduce del polígono.`}
          confirmar="Proponer"
          campos={[
            { nombre: 'numero', etiqueta: 'Número', tipo: 'number' },
            { nombre: 'motivo', etiqueta: 'Motivo', tipo: 'area', minimo: 5 },
          ]}
          accion={(v) => enviar(Math.trunc(Number(v.numero)), poligono, v.motivo!)}
        />
      )}
    </div>
  )
}
