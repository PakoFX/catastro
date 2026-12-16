import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, notFound, useNavigate } from '@tanstack/react-router'
import { type ComponentProps, useEffect, useMemo, useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoBuscable, CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { MapaElegirArea } from '@/components/mapa/MapaElegirArea'
import { type CalleElegida, MapaElegirCalle } from '@/components/mapa/MapaElegirCalle'
import { Button } from '@/components/ui/button'
import { Form, FormField, FormItem, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { Textarea } from '@/components/ui/textarea'
import {
  getCallesValorQueryOptions,
  getCatalogoValoresQueryOptions,
  getPropuestasValorQueryKey,
  getPropuestasValorQueryOptions,
  useProponerValor,
} from '@/lib/api/endpoints/administracion/administracion'
import type { SolicitudValor } from '@/lib/api/modelos'
import { CalleBuscada } from '@/lib/api/modelos/calleBuscada.zod'
import { useFormularioUnico } from '@/lib/envio'
import { formatoPesos, hoyLocal } from '@/lib/formato'
import { aplicarErrorApi } from '@/lib/formulario'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { cn } from '@/lib/utils'

/** Lo que se propone en el mapa (RF-VAL-01). El valor de construcción va por tipología y no tiene lugar en el mapa. */
const TIPOS = {
  suelo: {
    titulo: 'Valor de suelo',
    descripcion: 'Elige la colonia en el mapa o en la lista. El valor se aplica a todas sus calles.',
    capa: 'colonias',
    lugar: 'Colonia',
  },
  zona: {
    titulo: 'Zona de una región',
    descripcion: 'Elige la región en el mapa o en la lista. La zona vale desde que el Director la aprueba.',
    capa: 'regiones',
    lugar: 'Región',
  },
  servicio: {
    titulo: 'Servicio de una colonia',
    descripcion: 'Elige la colonia en el mapa o en la lista. El servicio vale desde que el Director lo aprueba.',
    capa: 'colonias',
    lugar: 'Colonia',
  },
} as const
type Tipo = keyof typeof TIPOS

const ZONAS = [
  { valor: 'urbana', etiqueta: 'Urbana' },
  { valor: 'suburbana', etiqueta: 'Suburbana' },
  { valor: 'rural', etiqueta: 'Rural' },
]

export const Route = createFileRoute('/personal/valores_/$tipo')({
  params: {
    parse: ({ tipo }) => {
      if (!(tipo in TIPOS)) throw notFound()
      return { tipo: tipo as Tipo }
    },
    stringify: ({ tipo }) => ({ tipo }),
  },
  // #1210: la propuesta devuelta que se corrige; su contenido llena el formulario.
  validateSearch: z.object({ corregir: z.coerce.number().int().positive().optional().catch(undefined) }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['valor:proponer:todos']),
  head: ({ params }) => ({ meta: [{ title: `${TIPOS[params.tipo].titulo} · Backoffice Catastro` }] }),
  component: ProponerEnMapa,
})

const ALCANCES = [
  ['colonia', 'Colonia completa'],
  ['calle', 'Una calle'],
] as const
type Alcance = (typeof ALCANCES)[number][0]

const texto = z.string().trim().max(2000, 'Máximo 2000 caracteres')
const obligatorio = texto.min(1, 'Este dato es obligatorio')
const esquema = z.object({
  objetivo: texto,
  tramo: texto,
  valor_m2: texto,
  desde: texto,
  tipo_zona: texto,
  servicio: texto,
  disponible: texto,
  motivo: texto.min(5, 'Al menos 5 caracteres'),
})
type Valores = z.infer<typeof esquema>

/** Qué campos pide cada tipo, además del lugar y el motivo. */
const PIDE: Record<Tipo, (keyof Valores)[]> = { suelo: ['valor_m2', 'desde'], zona: ['tipo_zona'], servicio: ['servicio', 'disponible'] }

/**
 * RF-VAL-01: la calle también se busca por su nombre. Cada resultado es la calle dentro de una colonia, como la elige
 * el mapa; al elegirla, el mapa se acerca a ella.
 */
function BuscarCalle({ onElegir }: { onElegir: (calle: CalleElegida, caja: readonly number[]) => void }) {
  const [texto, setTexto] = useState('')
  const [buscar, setBuscar] = useState('')
  useEffect(() => {
    const t = setTimeout(() => setBuscar(texto.trim()), 300)
    return () => clearTimeout(t)
  }, [texto])
  const consulta = useQuery({
    ...getCallesValorQueryOptions({ buscar }),
    enabled: buscar.length >= 3,
    select: (r) => z.array(CalleBuscada).parse(r.data),
  })
  const calles = buscar.length >= 3 ? consulta.data : undefined
  return (
    <div className="flex flex-col gap-1">
      <label htmlFor="buscar-calle" className="text-sd font-medium">Buscar la calle por su nombre</label>
      <Input
        id="buscar-calle"
        type="search"
        autoComplete="off"
        placeholder="Escribe al menos 3 letras"
        value={texto}
        onChange={(e) => setTexto(e.target.value)}
      />
      {consulta.isFetching && buscar.length >= 3 && <p className="text-sd text-muted-foreground">Buscando…</p>}
      {calles && calles.length === 0 && <p className="text-sd text-muted-foreground">No hay calles con ese nombre.</p>}
      {calles && calles.length > 0 && (
        <ul aria-label="Calles encontradas" className="flex max-h-56 flex-col overflow-y-auto rounded-md border">
          {calles.map((c) => (
            <li key={`${c.calle_id}-${c.colonia_id ?? 'sin'}`} className="border-b last:border-b-0">
              <button
                type="button"
                className="flex w-full flex-col items-start px-3 py-2 text-left text-sd hover:bg-muted focus-visible:outline-2"
                onClick={() => {
                  onElegir(
                    {
                      tramoId: c.tramo,
                      calleId: c.calle_id,
                      coloniaId: c.colonia_id ?? null,
                      nombre: c.nombre,
                      colonia: c.colonia ?? null,
                      valorMin: c.valor_min == null ? null : Number(c.valor_min),
                      valorMax: c.valor_max == null ? null : Number(c.valor_max),
                      tramos: c.tramos,
                    },
                    c.caja,
                  )
                  setTexto('')
                }}
              >
                <span className="font-semibold">{c.nombre}</span>
                <span className="text-muted-foreground">{c.colonia ?? 'Sin colonia'}</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}

function tituloCalle(c: CalleElegida) {
  const nombre = /^calle\b/i.test(c.nombre) ? c.nombre : `Calle ${c.nombre}`
  return c.colonia ? `${nombre} · colonia ${c.colonia}` : nombre
}

function textoValorVigente(c: CalleElegida) {
  if (c.valorMin == null || c.valorMax == null) return 'Sin valor vigente'
  const min = formatoPesos(c.valorMin.toFixed(2))
  if (c.valorMin === c.valorMax) return `Valor vigente: ${min} por m²`
  return `Valor vigente: de ${min} a ${formatoPesos(c.valorMax.toFixed(2))} por m²`
}

function ProponerEnMapa() {
  const { tipo } = Route.useParams()
  const { corregir } = Route.useSearch()
  const t = TIPOS[tipo]
  const navegar = useNavigate()
  const queryClient = useQueryClient()
  const catalogo = useQuery(getCatalogoValoresQueryOptions()).data?.data
  const proponer = useProponerValor()
  const hoy = hoyLocal()
  const [alcance, setAlcance] = useState<Alcance>('colonia')
  const [calleElegida, setCalleElegida] = useState<CalleElegida>()
  const [cajaCalle, setCajaCalle] = useState<readonly number[]>()
  const porCalle = tipo === 'suelo' && alcance === 'calle'

  const resolver = useMemo(
    () =>
      zodResolver(
        esquema.superRefine((v, ctx) => {
          if (porCalle) {
            if (!obligatorio.safeParse(v.tramo).success) {
              ctx.addIssue({ code: 'custom', path: ['tramo'], message: 'Elige una calle en el mapa' })
            }
          } else if (!obligatorio.safeParse(v.objetivo).success) {
            ctx.addIssue({ code: 'custom', path: ['objetivo'], message: 'Elige un lugar en el mapa o en la lista' })
          }
          for (const campo of PIDE[tipo]) if (!obligatorio.safeParse(v[campo]).success) ctx.addIssue({ code: 'custom', path: [campo], message: 'Este dato es obligatorio' })
        }),
      ),
    [tipo, porCalle],
  )
  const form = useForm<Valores>({
    resolver,
    mode: 'onTouched',
    defaultValues: { objetivo: '', tramo: '', valor_m2: '', desde: hoy, tipo_zona: '', servicio: '', disponible: '', motivo: '' },
  })
  const unaVez = useFormularioUnico()

  // #1210: lo que el Gestor propuso y el Director le devolvió; se llena una sola vez para no borrar lo que corrija.
  const devueltas = useQuery({ ...getPropuestasValorQueryOptions({ estado: 'devuelta' }), enabled: corregir != null }).data?.data
  const original = devueltas?.find((p) => p.id === corregir && p.tipo === tipo && p.correccion != null)
  const llenado = useRef(false)
  useEffect(() => {
    const c = original?.correccion
    if (!original || !c || llenado.current) return
    llenado.current = true
    if (c.calle) {
      setAlcance('calle')
      setCalleElegida({
        tramoId: c.calle.tramo,
        calleId: c.calle.calle_id,
        coloniaId: c.calle.colonia_id ?? null,
        nombre: c.calle.nombre,
        colonia: c.calle.colonia ?? null,
        valorMin: c.calle.valor_min == null ? null : Number(c.calle.valor_min),
        valorMax: c.calle.valor_max == null ? null : Number(c.calle.valor_max),
        tramos: c.calle.tramos,
      })
      setCajaCalle(c.calle.caja)
    }
    form.reset({
      objetivo: String(c.objetivo),
      tramo: c.calle ? String(c.calle.tramo) : '',
      valor_m2: c.valor_m2 ?? '',
      // Si la fecha ya pasó, se propone desde hoy (no se acepta una fecha anterior).
      desde: original.desde > hoy ? original.desde : hoy,
      tipo_zona: c.tipo_zona ?? '',
      servicio: c.servicio ?? '',
      disponible: c.disponible == null ? '' : c.disponible ? 'si' : 'no',
      motivo: original.motivo,
    })
  }, [original, form, hoy])

  const lugares = catalogo ? (t.capa === 'colonias' ? catalogo.colonias : catalogo.regiones) : []
  const opciones = lugares.map((o) => ({ valor: String(o.id), etiqueta: o.nombre }))
  const objetivo = form.watch('objetivo')
  const elegido = objetivo ? Number(objetivo) : undefined
  const lugar = lugares.find((o) => o.id === elegido)

  function cambiarAlcance(siguiente: Alcance) {
    setAlcance(siguiente)
    form.clearErrors(['objetivo', 'tramo'])
    form.clearErrors('root')
  }

  async function enviar(v: Valores) {
    const base = { valor_m2: null, tipo_zona: null, servicio: null, disponible: null, numero: null, poligono: null, objetivo: Number(v.objetivo), motivo: v.motivo }
    const data: SolicitudValor =
      tipo === 'suelo'
        ? porCalle
          ? { ...base, objetivo: null, tramo: Number(v.tramo), tipo, valor_m2: v.valor_m2, desde: v.desde }
          : { ...base, tipo, valor_m2: v.valor_m2, desde: v.desde }
        : tipo === 'zona'
          ? { ...base, tipo, tipo_zona: v.tipo_zona, desde: hoy }
          : { ...base, tipo, servicio: v.servicio, disponible: v.disponible === 'si', desde: hoy }
    try {
      const r = await proponer.mutateAsync({ data })
      await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
      toast.success(`Propuesta enviada: cambia ${r.data.afectados.toLocaleString('es-MX')} predios`)
      await navegar({ to: '/personal/valores' })
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    // Pantalla aparte, como el editor (el marco del personal no pone barra ni menú aquí): en escritorio, el mapa llena la ventana.
    <div className="flex flex-col gap-2 lg:h-full">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
        <EnlaceRegreso to="/personal/valores" usarHistorial={false}>Regresar a Zonas y valores</EnlaceRegreso>
      </div>
      <div className="grid grid-cols-1 gap-4 lg:min-h-0 lg:flex-1 lg:grid-cols-[minmax(0,1fr)_minmax(360px,440px)] lg:grid-rows-[minmax(0,1fr)]">
        {porCalle ? (
          <MapaElegirCalle
            className="lg:h-full"
            elegida={calleElegida}
            caja={cajaCalle}
            onElegir={(calle) => {
              setCalleElegida(calle)
              form.setValue('tramo', String(calle.tramoId), { shouldValidate: true, shouldTouch: true })
            }}
            etiqueta="Mapa para elegir la calle. Acércate y haz clic sobre una calle."
          >
            <p className="rounded-lg border bg-card px-4 py-2.5 text-sd shadow-md">
              {calleElegida
                ? `Calle: ${calleElegida.nombre}${calleElegida.colonia ? ` · ${calleElegida.colonia}` : ''}`
                : 'Elige una calle con un clic'}
            </p>
          </MapaElegirCalle>
        ) : (
          <MapaElegirArea
            className="lg:h-full"
            capa={t.capa}
            elegido={elegido}
            onElegir={(id) => form.setValue('objetivo', String(id), { shouldValidate: true, shouldTouch: true })}
            etiqueta={`Mapa para elegir la ${t.lugar.toLowerCase()}. También puedes elegirla en la lista «${t.lugar}».`}
          >
            <p className="rounded-lg border bg-card px-4 py-2.5 text-sd shadow-md">
              {lugar ? `${t.lugar}: ${lugar.nombre}` : `Elige la ${t.lugar.toLowerCase()} con un clic`}
            </p>
          </MapaElegirArea>
        )}
        <aside className="flex flex-col gap-5 rounded-md border bg-card p-6 *:shrink-0 lg:overflow-y-auto">
          <div className="flex flex-col gap-1">
            <p className="text-sd text-muted-foreground">Propuesta para el Director</p>
            <h1 className="text-h2">{original ? `Corregir: ${t.titulo.toLowerCase()}` : t.titulo}</h1>
            <p className="text-sd text-muted-foreground">
              {porCalle
                ? 'Acércate en el mapa y elige una calle. El valor se aplica a todos sus tramos dentro de esa colonia.'
                : t.descripcion}
            </p>
            {original && (
              <p role="status" className="mt-2 rounded-lg bg-warning-bg px-3 py-2 text-sd text-warning-fg">
                <span className="font-semibold">El Director la devolvió:</span> {original.motivo_decision ?? 'sin motivo'}. Corrige lo que haga
                falta; se manda como una propuesta nueva y la devuelta queda en el historial.
              </p>
            )}
          </div>
          {tipo === 'suelo' && (
            <fieldset className="flex flex-col gap-1.5">
              <legend className="text-sd font-medium">Alcance</legend>
              <div className="grid grid-cols-2 gap-1 rounded-lg bg-muted p-1">
                {ALCANCES.map(([valor, etiqueta]) => {
                  const activo = alcance === valor
                  return (
                    <label
                      key={valor}
                      className={cn(
                        'flex min-h-10 cursor-pointer items-center justify-center gap-2 rounded-md px-3 py-1.5 text-center text-sd font-medium transition-colors',
                        'has-[:focus-visible]:ring-[3px] has-[:focus-visible]:ring-ring/50 has-[:focus-visible]:outline-1 has-[:focus-visible]:outline-ring',
                        activo
                          ? 'bg-background text-foreground shadow-[inset_0_0_0_1px_var(--primary)]'
                          : 'text-muted-foreground hover:text-foreground',
                      )}
                    >
                      <input
                        type="radio"
                        name="alcance"
                        value={valor}
                        checked={activo}
                        onChange={() => cambiarAlcance(valor)}
                        className="size-4 shrink-0 accent-primary"
                      />
                      <span>{etiqueta}</span>
                    </label>
                  )
                })}
              </div>
            </fieldset>
          )}
          {!catalogo ? (
            <p className="text-muted-foreground">Cargando…</p>
          ) : (
            <Form {...form}>
              <form onSubmit={unaVez(form.handleSubmit(enviar))} noValidate className="flex min-w-0 flex-col gap-2 [&>*]:min-w-0">
                {porCalle ? (
                  <FormField
                    control={form.control}
                    name="tramo"
                    render={({ fieldState }) => (
                      <FormItem>
                        <p className={cn('text-sd font-medium', fieldState.error && 'text-destructive')}>Calle</p>
                        <div
                          role="status"
                          className={cn(
                            'flex min-h-18 flex-col justify-center gap-0.5 rounded-md border bg-muted/40 px-3 py-2.5 text-sd',
                            fieldState.error ? 'border-destructive' : 'border-border',
                          )}
                        >
                          {calleElegida ? (
                            <>
                              <span className="font-semibold text-foreground">{tituloCalle(calleElegida)}</span>
                              <span className="text-muted-foreground">
                                {textoValorVigente(calleElegida)} · {calleElegida.tramos === 1 ? '1 tramo' : `${calleElegida.tramos} tramos`}
                              </span>
                            </>
                          ) : (
                            <span className="text-muted-foreground">Búscala por su nombre abajo, o acércate en el mapa y haz clic en ella.</span>
                          )}
                        </div>
                        <FormMessage />
                        {/* #1206: con la calle elegida no se sigue buscando; «Cambiar de calle» quita la elección y vuelve el buscador. */}
                        {calleElegida ? (
                          <Button
                            type="button"
                            variant="outline"
                            className="self-start"
                            onClick={() => {
                              setCalleElegida(undefined)
                              setCajaCalle(undefined)
                              form.setValue('tramo', '', { shouldTouch: true })
                            }}
                          >
                            Cambiar de calle
                          </Button>
                        ) : (
                          <BuscarCalle
                            onElegir={(calle, caja) => {
                              setCalleElegida(calle)
                              setCajaCalle(caja)
                              form.setValue('tramo', String(calle.tramoId), { shouldValidate: true, shouldTouch: true })
                            }}
                          />
                        )}
                      </FormItem>
                    )}
                  />
                ) : (
                  <CampoBuscable control={form.control} name="objetivo" etiqueta={t.lugar} opciones={opciones} />
                )}
                {tipo === 'zona' && lugar?.detalle && (
                  <p className="text-sd text-muted-foreground">Hoy es zona {lugar.detalle}.</p>
                )}
                {tipo === 'suelo' && (
                  <>
                    <Campo control={form.control} name="valor_m2" etiqueta="Valor por m²" type="number" step="any" />
                    <Campo control={form.control} name="desde" etiqueta="Vale desde" type="date" />
                  </>
                )}
                {tipo === 'zona' && <CampoOpciones control={form.control} name="tipo_zona" etiqueta="Zona" opciones={ZONAS} />}
                {tipo === 'servicio' && (
                  <>
                    <CampoOpciones
                      control={form.control}
                      name="servicio"
                      etiqueta="Servicio"
                      opciones={catalogo.servicios.map((s) => ({ valor: s, etiqueta: s.replaceAll('_', ' ') }))}
                    />
                    <CampoOpciones
                      control={form.control}
                      name="disponible"
                      etiqueta="¿Lo tiene?"
                      opciones={[
                        { valor: 'si', etiqueta: 'Sí' },
                        { valor: 'no', etiqueta: 'No' },
                      ]}
                    />
                  </>
                )}
                <Campo control={form.control} name="motivo" etiqueta="Motivo">
                  {(p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} />}
                </Campo>
                <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
                <div className="flex flex-wrap justify-end gap-3 pt-2">
                  <Button type="button" variant="outline" onClick={() => void navegar({ to: '/personal/valores' })}>
                    Cancelar
                  </Button>
                  <Button type="submit" disabled={form.formState.isSubmitting}>
                    Proponer
                  </Button>
                </div>
              </form>
            </Form>
          )}
        </aside>
      </div>
    </div>
  )
}
