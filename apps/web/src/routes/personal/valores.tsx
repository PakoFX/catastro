import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, Link } from '@tanstack/react-router'
import { toast } from 'sonner'
import { Building2, LandPlot, MapPinned, UtilityPole, Pentagon } from 'lucide-react'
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
  // #1210: el Gestor corrige su propuesta devuelta y la propone de nuevo (la API solo manda `correccion` en ese caso).
  const corregible = p.correccion != null && p.tipo in TIPO_CORREGIBLE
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
      <TableCell etiquetaMovil={decidible || anulable || corregible ? 'Acciones' : undefined}>
        {corregible && p.correccion && <Corregir p={p} c={p.correccion} />}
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

const TIPO_CORREGIBLE = { suelo: true, construccion: true, zona: true, servicio: true } as const
const BOTON_CORREGIR = 'Corregir y proponer de nuevo'

/**
 * #1210: lo devuelto se vuelve a abrir con lo que el Gestor propuso, para que corrija lo que pidió el Director y la mande
 * como una propuesta nueva; la devuelta queda en el historial. Suelo, zona y servicio van a su pantalla con mapa.
 */
function Corregir({ p, c }: { p: PropuestaValorOutput; c: NonNullable<PropuestaValorOutput['correccion']> }) {
  const queryClient = useQueryClient()
  const catalogo = useQuery(getCatalogoValoresQueryOptions()).data?.data
  const proponer = useProponerValor()
  if (p.tipo !== 'construccion') {
    return (
      <Button asChild variant="outline">
        <Link to="/personal/valores/$tipo" params={{ tipo: p.tipo as 'suelo' | 'zona' | 'servicio' }} search={{ corregir: p.id }}>
          {BOTON_CORREGIR}
        </Link>
      </Button>
    )
  }
  if (!catalogo) return null
  const hoy = hoyLocal()
  return (
    <DialogoFormulario
      disparador={<Button variant="outline">{BOTON_CORREGIR}</Button>}
      titulo="Corregir el valor de construcción"
      descripcion={`El Director la devolvió: ${p.motivo_decision ?? 'sin motivo'}. Corrige lo que haga falta; se manda como una propuesta nueva.`}
      confirmar="Proponer"
      campos={[
        { nombre: 'objetivo', etiqueta: 'Tipología', tipo: 'opciones', opciones: opciones(catalogo.tipologias), inicial: String(c.objetivo) },
        { nombre: 'valor_m2', etiqueta: 'Valor por m²', inicial: c.valor_m2 ?? '' },
        { nombre: 'desde', etiqueta: 'Vale desde', tipo: 'date', inicial: p.desde > hoy ? p.desde : hoy },
        { nombre: 'motivo', etiqueta: 'Motivo', tipo: 'area', minimo: 5, inicial: p.motivo },
      ]}
      accion={async (v) => {
        const r = await proponer.mutateAsync({
          data: {
            tipo: 'construccion',
            objetivo: Number(v.objetivo),
            valor_m2: v.valor_m2!,
            desde: v.desde!,
            motivo: v.motivo!,
            tipo_zona: null,
            servicio: null,
            disponible: null,
            numero: null,
            poligono: null,
          },
        })
        await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
        toast.success(`Propuesta enviada: cambia ${r.data.afectados.toLocaleString('es-MX')} predios`)
      }}
    />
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
        <Button asChild variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary">
          <Link to="/personal/valores/$tipo" params={{ tipo: 'suelo' }}>
            <LandPlot aria-hidden className="size-5" />
            Valor de suelo
          </Link>
        </Button>
        <DialogoFormulario
          disparador={<Button variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary"><Building2 aria-hidden className="size-5" />Valor de construcción</Button>}
          titulo="Valor de construcción"
          descripcion="Se aplica a las construcciones de esa tipología."
          confirmar="Proponer"
          campos={[{ nombre: 'objetivo', etiqueta: 'Tipología', tipo: 'opciones', opciones: opciones(catalogo.tipologias) }, valor, desde, motivo]}
          accion={(v) => enviar({ ...base, tipo: 'construccion', objetivo: Number(v.objetivo), valor_m2: v.valor_m2!, desde: v.desde!, motivo: v.motivo! })}
        />
        <Button asChild variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary">
          <Link to="/personal/valores/$tipo" params={{ tipo: 'zona' }}>
            <MapPinned aria-hidden className="size-5" />
            Zona
          </Link>
        </Button>
        <Button asChild variant="outline" className="h-auto min-h-16 justify-start whitespace-normal border border-border bg-card px-4 text-left hover:border-primary">
          <Link to="/personal/valores/$tipo" params={{ tipo: 'servicio' }}>
            <UtilityPole aria-hidden className="size-5" />
            Servicio
          </Link>
        </Button>
      </div>
      <Button asChild variant="secondary" className="h-auto min-h-12 max-w-full whitespace-normal">
        <Link to="/personal/valores/manzana-nueva"><Pentagon aria-hidden /> Crear manzana nueva</Link>
      </Button>
    </Panel>
  )
}
