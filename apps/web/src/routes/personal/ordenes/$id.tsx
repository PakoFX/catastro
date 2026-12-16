import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute, useBlocker } from '@tanstack/react-router'
import { Fragment, useEffect, useRef, useState } from 'react'
import { z } from 'zod'

import { Chip } from '@/components/datos/Chip'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { AccionesDirector, AccionesEditor, RechazarOrden } from '@/components/editor/AccionesOrden'
import { DialogoImportarTrazo } from '@/components/editor/DialogoImportarTrazo'
import { ExpedienteOrden } from '@/components/editor/ExpedienteOrden'
import { MapaEditor } from '@/components/editor/MapaEditor'
import { PanelCambio } from '@/components/editor/PanelCambio'
import { PanelOposicion } from '@/components/editor/PanelOposicion'
import { PropuestaManzana } from '@/components/editor/PropuestaManzana'
import { ResumenTrazo, TrazoAutorizado } from '@/components/editor/ResumenTrazo'
import { TablaVertices } from '@/components/editor/TablaVertices'
import { PaginaError } from '@/components/errores/PaginaError'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Skeleton } from '@/components/ui/skeleton'
import { Info, PanelRightClose, PanelRightOpen, Scissors, Undo2 } from 'lucide-react'
import { toast } from 'sonner'
import { getDetalleOrdenQueryKey, getDetalleOrdenQueryOptions, getListarOrdenesQueryKey, validarTrazo } from '@/lib/api/endpoints/ordenes/ordenes'
import type { CalleDeclaradaOutput, DetalleOrdenOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'
import { consultaSesion } from '@/lib/sesion'
import { cortarLotes, unirConVecino } from '@/lib/corte'
import { cn } from '@/lib/utils'
import { idDeRuta } from '@/lib/parametros'
import { ROTULO_REFERENCIA, estadoOt, faltaManzanaParaProponer, folioOt, zona, type Vertice } from '@/lib/ordenes'
import { PERMISOS_ORDENES } from '@/lib/roles'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { etiquetaTerreno } from '@/lib/terreno'
import { TIPOS_TRAMITE } from '@/lib/tramites'

export const Route = createFileRoute('/personal/ordenes/$id')({
  validateSearch: z.object({ folio: z.string().regex(/^CAT-\d{4}-\d{6}$/).optional().catch(undefined) }),
  params: { parse: (p) => ({ id: idDeRuta(p.id) }), stringify: (p) => ({ id: String(p.id) }) },
  // #648: el 404 de un id inválido va en el lugar de la pantalla, dentro del marco del personal.
  notFoundComponent: () => <PaginaError codigo="404" />,
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, PERMISOS_ORDENES),
  head: ({ params }) => ({ meta: [{ title: `Orden ${params.id} · Editor cartográfico` }] }),
  component: Orden,
})

function Orden() {
  const { id } = Route.useParams()
  const { folio } = Route.useSearch()
  // El panel de la orden se puede ocultar para dejar todo el ancho al mapa.
  const [conPanel, setConPanel] = useState(true)
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleOrdenQueryOptions(id))
  const permisos = useQuery(consultaSesion()).data?.data.permisos ?? []
  const o = detalle.data?.data
  const [lotes, ponerLotes] = useState<Vertice[][]>([])
  // Subdivisión sin trazo guardado: quien traza empieza con la madre como único lote, lista para cortarla con las tijeras.
  const cortaMadre = !!o && o.tipo === 'subdivision' && !o.falta_para_trazar
    && ['abierta', 'en_trazo'].includes(o.estado) && permisos.includes('predio:trazar:ot')
  const parteMadre = cortaMadre && !o.lotes?.length
  const madre = o ? anilloMadreDe(o) : []
  const inicial = (parteMadre && madre.length >= 3 ? [madre] : (o?.lotes ?? [])) as Vertice[][]
  // Deshacer: cada cambio del trazo (mapa, tabla, importar, descartar) guarda cómo estaba. Se vacía al cambiar de orden o
  // cuando el servidor manda otro trazo (guardado, regresado).
  const historial = useRef<Vertice[][][]>([])
  const [puedeDeshacer, setPuedeDeshacer] = useState(false)
  const vigentes = useRef(lotes)
  vigentes.current = lotes
  const setLotes = (nuevo: Vertice[][] | ((l: Vertice[][]) => Vertice[][])) => {
    const actual = vigentes.current
    const siguiente = typeof nuevo === 'function' ? nuevo(actual) : nuevo
    if (JSON.stringify(siguiente) === JSON.stringify(actual)) return
    historial.current = [...historial.current.slice(-49), actual]
    vigentes.current = siguiente
    setPuedeDeshacer(true)
    ponerLotes(siguiente)
  }
  const deshacer = () => {
    const anterior = historial.current.pop()
    setPuedeDeshacer(historial.current.length > 0)
    if (anterior) ponerLotes(anterior)
  }
  const [manzanaPropuesta, setManzanaPropuesta] = useState<Vertice[] | null>(null)
  const dibujandoManzana = manzanaPropuesta !== null
  // #490: región elegida para la manzana propuesta; su contorno se dibuja en el mapa.
  const [regionManzana, setRegionManzana] = useState<number>()
  useEffect(() => {
    historial.current = []
    setPuedeDeshacer(false)
    ponerLotes(inicial)
  }, [o?.lotes, parteMadre])
  useEffect(() => setManzanaPropuesta(null), [id])
  // #490: centro de lo que se ve en el mapa, para el primer vértice si el ciudadano no marcó punto.
  const centroVista = useRef<Vertice | undefined>(undefined)

  const traza = !!o && permisos.includes('predio:trazar:ot') && ['abierta', 'en_trazo'].includes(o.estado)
  // #1054: el alta no se traza hasta que la visita procede; la API también lo rechaza (409).
  const editable = traza && !o.falta_para_trazar
  // En la fusión la unión ya viene trazada y tiene que medir lo mismo que los predios: se revisa y se confirma, no se dibuja.
  const mueveVertices = editable && o.tipo !== 'fusion'
  const decide = !!o && permisos.includes(o.tipo === 'alta' ? 'movimiento:autorizar:alta' : 'movimiento:autorizar:todos')
  const autoriza = decide && o.estado === 'por_autorizar'
  // #696: el Director también rechaza una OT que sigue abierta o en trazo.
  const rechazaAbierta = decide && ['abierta', 'en_trazo'].includes(o.estado)
  // Validación en vivo (RF-EDI-03): una consulta por cada trazo distinto; la última respuesta se queda mientras llega la nueva.
  // #746: se valida el trazo 250 ms después del último cambio. Con useDeferredValue, mientras el mapa dibujaba por
  // software (teléfono, equipos lentos) el render diferido se reiniciaba sin fin y la validación nunca se pedía.
  const [pendientes, setPendientes] = useState(lotes)
  useEffect(() => {
    const t = setTimeout(() => setPendientes(lotes), 250)
    return () => clearTimeout(t)
  }, [lotes])
  const enVivo = useQuery({
    queryKey: ['validar-trazo', id, pendientes],
    queryFn: ({ signal }) => validarTrazo(id, { poligonos: pendientes }, { signal }),
    enabled: editable && pendientes.length > 0 && pendientes.every((l) => l.length >= 3),
    placeholderData: keepPreviousData,
    staleTime: Infinity,
  })
  const validacion = editable ? (lotes.length ? enVivo.data?.data : null) : o?.validacion
  const validacionActual = pendientes === lotes && !enVivo.isFetching && !enVivo.isPlaceholderData && !enVivo.isError
  const lote = lotes.length === 1 ? lotes[0] : undefined
  const proponeManzana = editable && o?.tipo === 'alta' && permisos.includes('valor:proponer:todos')
  const faltaManzana = !!lote && validacionActual && faltaManzanaParaProponer(validacion)
  // #652: el servidor solo guarda trazos válidos; salir con cambios sin guardar los perdía sin avisar.
  const sinGuardar = editable && JSON.stringify(lotes) !== JSON.stringify(inicial)
  const salida = useBlocker({ shouldBlockFn: () => sinGuardar, enableBeforeUnload: () => sinGuardar, withResolver: true })

  async function actualizar(nuevo: DetalleOrdenOutput) {
    queryClient.setQueryData(getDetalleOrdenQueryKey(id), { ...detalle.data!, data: nuevo })
    await queryClient.invalidateQueries({ queryKey: getDetalleOrdenQueryKey(id) })
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarOrdenesQueryKey()[0]) })
  }

  const regreso = folio ? (
    <EnlaceRegreso to="/personal/bandeja/$folio" params={{ folio }} usarHistorial={false}>Regresar al trámite</EnlaceRegreso>
  ) : (
    <EnlaceRegreso to="/personal/ordenes">Órdenes de trabajo</EnlaceRegreso>
  )
  if (detalle.isError && !o)
    return (
      <div className="flex flex-col gap-4">
        {regreso}
        <ErrorConsulta consulta={detalle} />
      </div>
    )
  if (!o) return <Skeleton className="h-[calc(100dvh-4rem)] w-full" />
  const e = estadoOt(o.estado)
  const terreno = etiquetaTerreno(o.terreno)
  const subdivision = o.tipo === 'subdivision'
  const fusion = o.tipo === 'fusion'
  // Baja y cambio de propietario no se trazan.
  const baja = ['baja', 'cambio_propietario', 'cambio_zona'].includes(o.tipo)
  // #1063: sin trazo que ver, en lugar del mapa van los datos y, al lado, los documentos.
  const cambio = o.tipo === 'cambio_propietario'
  const originales = o.predios.filter((p) => p.estado !== 'en_tramite')
  // Guía punteada: lo que hoy existe (los que se fusionan, la madre); en un alta, nada.
  const referencia = originales.flatMap((p) => p.contorno) as Vertice[][]
  const etiquetasReferencia = fusion && o.estado !== 'cerrada' ? originales.flatMap((p) => p.contorno.map(() => etiquetaLote(p.clave))) : undefined
  const comparados = o.predios.filter((p) => !subdivision || p.rol === 'origen')
  // #1139: si en el alta no se declaró la superficie, no hay contra qué comparar el trazo.
  const referencia_m2 = validacion?.referencia_m2
    ?? (comparados.some((p) => p.superficie_m2 == null) ? null : comparados.reduce((a, p) => a + Number(p.superficie_m2), 0).toFixed(2))
  const claves = o.predios.filter((p) => p.rol === 'resultado' && p.clave).map((p) => p.clave)
  const cortar = (linea: Vertice[]) => {
    const { lotes: nuevos, cortados } = cortarLotes(vigentes.current, linea)
    if (cortados) setLotes(nuevos)
    else toast.error('La línea tiene que entrar al lote y salir de él una sola vez. Empieza y termina fuera del lote.')
  }
  const cambiarLote = (i: number) => (v: Vertice[]) => setLotes((ls) => ls.map((l, j) => (j === i ? v : l)))
  return (
    // Pantalla aparte (el marco del personal no pone barra ni menú aquí): en escritorio, el mapa llena lo que queda de la ventana.
    <div className={cn('flex flex-col gap-2', !cambio && 'lg:h-full')}>
      <Dialog open={salida.status === 'blocked'} onOpenChange={(abierto) => !abierto && salida.reset?.()}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>¿Salir sin guardar el trazo?</DialogTitle>
            <DialogDescription>
              Los cambios al trazo no se han guardado. Si sales, se pierden.
            </DialogDescription>
          </DialogHeader>
          <DialogFooter>
            <Button variant="outline" onClick={() => salida.reset?.()}>Seguir editando</Button>
            <Button variant="destructive" onClick={() => salida.proceed?.()}>Salir sin guardar</Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
      <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
        {regreso}
        <span className="font-mono text-sd font-semibold">{folioOt(o.id, o.abierta_en)}</span>
        {!cambio && (
          <Button variant="ghost" size="sm" className="ml-auto max-lg:hidden" aria-expanded={conPanel} onClick={() => setConPanel((v) => !v)}>
            {conPanel ? <PanelRightClose aria-hidden /> : <PanelRightOpen aria-hidden />} {conPanel ? 'Ocultar panel' : 'Mostrar panel'}
          </Button>
        )}
      </div>
      <div className={cn('grid grid-cols-1 gap-4',
        (conPanel || cambio) && 'lg:grid-cols-[minmax(0,1fr)_minmax(360px,440px)]',
        cambio ? 'items-start' : 'lg:min-h-0 lg:flex-1 lg:grid-rows-[minmax(0,1fr)]')}>
        {!cambio && <MapaEditor
          lotes={manzanaPropuesta ? [manzanaPropuesta] : lotes}
          onCambiar={dibujandoManzana ? (poligonos) => setManzanaPropuesta(poligonos[0] ?? []) : setLotes}
          maximo={subdivision ? 50 : 1}
          referencia={dibujandoManzana ? [...referencia, ...lotes] : referencia}
          etiquetasReferencia={dibujandoManzana ? undefined : etiquetasReferencia}
          rotuloReferencia={fusion && !dibujandoManzana ? 'Predios que se unen' : undefined}
          editable={mueveVertices}
          caja={o.caja_colonia}
          punto={o.punto}
          manzana={dibujandoManzana ? null : validacion?.manzana}
          cercana={dibujandoManzana || validacion?.manzana || validacion?.sector_rural ? null : o.manzana_cercana?.id}
          onCentro={(c) => (centroVista.current = c)}
          region={dibujandoManzana ? regionManzana : null}
          onDeshacer={dibujandoManzana ? undefined : deshacer}
          onCortar={subdivision && editable && !dibujandoManzana ? cortar : undefined}
        >
          <div className="pointer-events-none! flex items-center gap-3 rounded-lg border bg-card px-4 py-2.5 shadow-md">
            <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
            <span className="text-sd">
              {dibujandoManzana ? 'Trazando la manzana propuesta' : baja
                ? 'Sin trazo'
                : o.estado === 'cerrada' && claves.length
                ? `Clave ${claves.join(', ')}`
                : fusion && editable
                ? `Revisando la unión de ${originales.length} predios`
                : validacion?.manzana
                  ? editable ? `Trazando en la manzana ${validacion.manzana}` : `Manzana ${validacion.manzana}`
                  : validacion?.sector_rural ? `Sector rural previsto ${validacion.sector_rural}`
                  // Con un trazo fuera de manzana, la «más cercana al punto» ya no dice nada del trazo.
                  : validacion && lotes.length ? 'El trazo no cae dentro de una manzana'
                  : o.manzana_cercana ? `Manzana más cercana al punto: ${o.manzana_cercana.numero} (a ${o.manzana_cercana.distancia_m} m)`
                  : 'Sin manzana todavía'}
            </span>
          </div>
        </MapaEditor>}
        <aside className={cn(!conPanel && !cambio && 'lg:hidden', 'flex flex-col gap-5 rounded-md border bg-card p-6 *:shrink-0 lg:overflow-y-auto')}>
          <div>
            <p className="text-sd text-muted-foreground">Orden de trabajo</p>
            <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
              <h1 className="font-mono text-h2 whitespace-nowrap">{folioOt(o.id, o.abierta_en)}</h1>
              <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
            </div>
            <p className="text-sd text-muted-foreground">
              {TIPOS_TRAMITE[o.tipo] ?? o.tipo} · {o.titular} · trámite{' '}
              <Link to="/personal/bandeja/$folio" params={{ folio: o.tramite_folio }} className="font-mono text-primary underline">
                {o.tramite_folio}
              </Link>
            </p>
            {o.domicilio && <p className="text-sd">Domicilio declarado: {o.domicilio}</p>}
            {o.calle_declarada && <CalleDeclarada calle={o.calle_declarada} />}
            {terreno && <p className="text-sd">Declaró: {terreno}</p>}
            {o.punto?.length === 2 && <p className="text-sd">El ciudadano marcó su terreno en el mapa</p>}
          </div>
          {o.observaciones && o.estado === 'en_trazo' && (
            <p role="alert" className="rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
              Regresado por el Director: {o.observaciones}
            </p>
          )}
          {/* #1065: «Devuelta al Gestor» sale solo si el Director la devolvió; se dice por qué y qué sigue. */}
          {o.observaciones && o.estado === 'devuelta' && (
            <p role="status" className="rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
              El Director la devolvió al Gestor: {o.observaciones}
              <span className="block">Se podrá autorizar cuando el Gestor la reenvíe.</span>
            </p>
          )}
          {traza && o.falta_para_trazar && (
            <div role="status" className="flex flex-col items-start gap-3 rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
              <p>{o.falta_para_trazar}.</p>
              <Button asChild variant="outline" size="sm">
                <Link to="/personal/bandeja/$folio" params={{ folio: o.tramite_folio }}>Ir al trámite</Link>
              </Button>
            </div>
          )}
          {fusion && editable && lotes.length > 0 && (
            <p role="status" className="flex gap-2 rounded-md border border-info-fg/30 bg-info-bg p-3 text-sd text-info-fg">
              <Info className="size-5 shrink-0" aria-hidden />
              <span>
                La unión ya viene trazada con el contorno de los {originales.length} predios, con los huecos entre ellos ya cerrados. Revisa que coincida con el croquis y confírmala. Si no coincide, devuelve o rechaza el trámite.
              </span>
            </p>
          )}
          {subdivision && editable && (
            // La forma fácil: copiar la madre y cortarla como dice el plano; los lotes comparten bordes y la suma cuadra sola.
            <div role="status" className="flex flex-col items-start gap-2 rounded-md border border-info-fg/30 bg-info-bg p-3 text-sd text-info-fg">
              <div className="flex gap-2">
                <Info className="size-5 shrink-0" aria-hidden />
                <div className="flex flex-col gap-1">
                  <p>Corta el predio en los lotes que marca el plano. Los lotes tienen que cubrir todo el predio original, sin huecos ni encimarse.</p>
                  <p>
                    Usa <Scissors className="inline size-4" aria-label="Cortar lote" /> desde fuera del lote, marca las esquinas del corte (puede ir en escuadra) y termina fuera del otro lado con Enter o doble clic. La línea se queda para que muevas sus vértices; Enter otra vez o «Aplicar corte» parte el lote.
                  </p>
                </div>
              </div>
              {madre.length >= 3 && JSON.stringify(lotes) !== JSON.stringify([madre]) && (
                <Button variant="outline" size="sm" onClick={() => setLotes([madre])}>
                  <Scissors aria-hidden /> Volver a empezar desde el predio madre
                </Button>
              )}
            </div>
          )}
          {baja ? (
            <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 text-b1">
              {o.predios.map((p) => (
                <Fragment key={p.uuid}>
                  <dt className="text-muted-foreground">{o.tipo !== 'baja' ? 'Predio' : o.estado === 'cerrada' ? 'Predio dado de baja' : 'Predio a dar de baja'}</dt>
                  <dd className="text-right font-mono">{formatoClave(p.clave)}</dd>
                  <dt className="text-muted-foreground">Superficie</dt>
                  <dd className="text-right font-mono">{p.superficie_m2} m²</dd>
                </Fragment>
              ))}
            </dl>
          ) : (
            <>
              {(() => {
                const tablas = (manzanaPropuesta ? [manzanaPropuesta] : lotes.length ? lotes : [[]]).map((l, i) => (
                  <TablaVertices
                    key={i}
                    titulo={dibujandoManzana ? 'Vértices de la manzana (WGS84)' : subdivision ? `Lote ${i + 1} · vértices (WGS84)` : 'Vértices (WGS84)'}
                    vertices={l}
                    onCambiar={dibujandoManzana ? setManzanaPropuesta : lotes.length ? cambiarLote(i) : (v) => setLotes([v])}
                    // Con lotes que salieron de partir la madre, quitar uno lo une a su vecino: la madre no queda con huecos.
                    // Partiendo la madre ningún lote se borra: solo se une a su vecino (deshace un corte) y la madre queda cubierta.
                    onQuitar={!subdivision || !lotes.length ? undefined
                      : cortaMadre ? (unirConVecino(lotes, i) ? () => setLotes((ls) => unirConVecino(ls, i)?.lotes ?? ls) : undefined)
                      : () => setLotes((ls) => ls.filter((_, j) => j !== i))}
                    textoQuitar={cortaMadre ? 'Unir al lote vecino' : 'Quitar lote'}
                    editable={editable}
                    inicio={() => primerVertice(o.punto, centroVista.current, o.caja_colonia)}
                  />
                ))
                return fusion ? (
                  editable ? null : (
                    <details className="rounded-md border border-border p-3">
                      <summary className="cursor-pointer rounded-xs text-sd font-semibold">Vértices de la unión</summary>
                      <div className="mt-3 flex flex-col gap-4">{tablas}</div>
                    </details>
                  )
                ) : tablas
              })()}
              {o.estado === 'cerrada' ? (
                <TrazoAutorizado predios={o.predios.filter((p) => p.rol === 'resultado')} />
              ) : (
                <ResumenTrazo
                  validacion={validacion}
                  referencia={referencia_m2}
                  rotulo={ROTULO_REFERENCIA[o.tipo] ?? 'Referencia'}
                  subdivision={subdivision}
                  // #654: quien traza ve que no puede autorizar lo suyo; el Director, qué revisar; los demás, en qué va.
                  aviso={
                    editable
                      ? 'El trazo queda en borrador hasta que el Director lo autorice. No puedes autorizar tus propios trazos.'
                      : autoriza
                        ? 'Revisa el área y las revisiones antes de autorizar el trazo.'
                        : o.estado === 'por_autorizar'
                          ? 'El trazo espera la autorización del Director.'
                          : traza
                          ? 'El trazo se habilita cuando la visita procede.'
                          : 'El trazo sigue en manos de quien lo dibuja.'
                  }
                />
              )}
              {proponeManzana && !dibujandoManzana && (
                <div className="flex flex-wrap gap-2">
                  {o.propuesta_manzana ? (
                    // #490: ya hay una propuesta esperando al Director; no se propone otra.
                    <p role="status" className="w-full rounded-md border border-border bg-muted px-4 py-3 text-b1">
                      Propuesta enviada: {o.propuesta_manzana.descripcion}. Espera la decisión del Director en Zonas y valores.
                    </p>
                  ) : (
                    <Button variant="outline" disabled={!faltaManzana} onClick={() => setManzanaPropuesta(lote ?? [])}>
                      Proponer manzana nueva
                    </Button>
                  )}
                  <Button variant="ghost" disabled={!lote || lote.length < 3 || enVivo.isFetching} onClick={() => void enVivo.refetch()}>
                    Revalidar lote
                  </Button>
                </div>
              )}
              {manzanaPropuesta && lote && (
                <PropuestaManzana
                  id={id}
                  lote={lote}
                  poligono={manzanaPropuesta}
                  onCancelar={() => setManzanaPropuesta(null)}
                  onRegion={setRegionManzana}
                  onEnviada={async (nuevo) => {
                    setManzanaPropuesta(null)
                    await actualizar(nuevo)
                    await queryClient.invalidateQueries({ queryKey: ['validar-trazo', id] })
                  }}
                />
              )}
            </>
          )}
          {o.zona && (
            <p className="text-b1">
              {o.zona.actual === o.zona.propuesta ? (
                <>
                  Zona cambiada a <strong>{zona(o.zona.propuesta)}</strong>
                </>
              ) : (
                <>
                  Zona: <strong>{zona(o.zona.actual)}</strong> → <strong>{zona(o.zona.propuesta)}</strong>
                </>
              )}
              <span className="block text-sd text-muted-foreground">{o.zona.motivo}</span>
            </p>
          )}
          {o.cambio && <PanelCambio cambio={o.cambio} folio={o.tramite_folio} />}
          {o.oposicion && <PanelOposicion orden={o} oposicion={o.oposicion} resuelve={autoriza} onCambio={actualizar} />}
          {editable && o.falta_para_enviar && (
            <p role="status" className="rounded-md border border-warning-fg/30 bg-warning-bg p-3 text-sd text-warning-fg">
              Antes de enviar: {o.falta_para_enviar}. Puedes trazar mientras tanto; el borrador se guarda al enviar.
            </p>
          )}
          {mueveVertices && !dibujandoManzana && (
            <div className="flex flex-wrap gap-2">
              <Button variant="outline" disabled={!puedeDeshacer} onClick={deshacer} title="Ctrl+Z">
                <Undo2 aria-hidden /> Deshacer
              </Button>
              <DialogoImportarTrazo ordenId={o.id} {...(subdivision ? { minLotes: 2, maxLotes: 50 } : { lotesEsperados: 1 })} onAplicar={setLotes} />
            </div>
          )}
          {editable && !dibujandoManzana && (
            <AccionesEditor
              orden={o}
              lotes={lotes}
              listo={!!validacion?.valida && validacionActual}
              onCambio={actualizar}
              onDescartar={() => setLotes(cortaMadre && madre.length >= 3 ? [madre] : [])}
            />
          )}
          {autoriza && <AccionesDirector orden={o} onCambio={actualizar} />}
          {rechazaAbierta && (
            <div className="mt-auto flex flex-wrap gap-3">
              <RechazarOrden orden={o} />
            </div>
          )}
          {/* Al final: llega después que la orden y así no empuja el panel al cargar. */}
          {!baja && (traza || autoriza) && <ExpedienteOrden folio={o.tramite_folio} />}
        </aside>
        {cambio && (
          <div className="rounded-md border bg-card p-6">
            <ExpedienteOrden folio={o.tramite_folio} />
          </div>
        )}
      </div>
    </div>
  )
}

/** Número de lote (posiciones 15 a 17 de la clave catastral de 22 dígitos) para rotular predios en el mapa. */
function etiquetaLote(clave?: string | null): string | undefined {
  return clave && clave.length === 22 ? `Lote ${clave.slice(14, 17)}` : undefined
}

/** El contorno del predio madre de una subdivisión, sin repetir el primer vértice al final. */
function anilloMadreDe(o: DetalleOrdenOutput): Vertice[] {
  const anillo = (o.predios.find((p) => p.rol === 'origen')?.contorno[0] ?? []) as Vertice[]
  const [primero, ultimo] = [anillo[0], anillo[anillo.length - 1]]
  return primero && ultimo && primero[0] === ultimo[0] && primero[1] === ultimo[1] ? anillo.slice(0, -1) : anillo
}

/** #490: el primer vértice va al punto del ciudadano; si no marcó, al centro de lo que se ve (o de su colonia). */
function primerVertice(punto?: number[] | null, vista?: Vertice, caja?: number[] | null): Vertice | undefined {
  if (punto?.length === 2) return [punto[0]!, punto[1]!]
  if (vista) return vista
  if (caja?.length === 4) return [(caja[0]! + caja[2]!) / 2, (caja[1]! + caja[3]!) / 2]
  return undefined
}

/** #506: la calle que eligió el solicitante del catálogo, sus «entre calles» y si da a la misma calle que el trazo. */
function CalleDeclarada({ calle }: { calle: CalleDeclaradaOutput }) {
  const { calle: nombre, entre_calles: entre, calle_del_trazo: delTrazo, coincide } = calle
  return (
    <>
      {nombre && <p className="text-sd">Calle según el mapa: {nombre}</p>}
      {entre.length > 0 && <p className="text-sd">Entre {entre.join(' y ')}</p>}
      {coincide === false && delTrazo && (
        <p role="status" className="mt-1 rounded-md border border-warning-fg/30 bg-warning-bg p-2 text-sd text-warning-fg">
          El lote trazado da a {delTrazo}, no a {nombre}. Revisa el trazo o confírmalo en la visita.
        </p>
      )}
    </>
  )
}
