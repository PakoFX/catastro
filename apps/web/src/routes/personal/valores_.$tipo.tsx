import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, notFound, useNavigate } from '@tanstack/react-router'
import { type ComponentProps, useMemo } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoBuscable, CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { MapaElegirArea } from '@/components/mapa/MapaElegirArea'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { getCatalogoValoresQueryOptions, getPropuestasValorQueryKey, useProponerValor } from '@/lib/api/endpoints/administracion/administracion'
import type { SolicitudValor } from '@/lib/api/modelos'
import { useFormularioUnico } from '@/lib/envio'
import { hoyLocal } from '@/lib/formato'
import { aplicarErrorApi } from '@/lib/formulario'
import { exigirPermiso } from '@/lib/sesion-guardia'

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
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['valor:proponer:todos']),
  head: ({ params }) => ({ meta: [{ title: `${TIPOS[params.tipo].titulo} · Backoffice Catastro` }] }),
  component: ProponerEnMapa,
})

const texto = z.string().trim().max(2000, 'Máximo 2000 caracteres')
const obligatorio = texto.min(1, 'Este dato es obligatorio')
const esquema = z.object({
  objetivo: texto.min(1, 'Elige un lugar en el mapa o en la lista'),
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

function ProponerEnMapa() {
  const { tipo } = Route.useParams()
  const t = TIPOS[tipo]
  const navegar = useNavigate()
  const queryClient = useQueryClient()
  const catalogo = useQuery(getCatalogoValoresQueryOptions()).data?.data
  const proponer = useProponerValor()
  const hoy = hoyLocal()

  const resolver = useMemo(
    () =>
      zodResolver(
        esquema.superRefine((v, ctx) => {
          for (const campo of PIDE[tipo]) if (!obligatorio.safeParse(v[campo]).success) ctx.addIssue({ code: 'custom', path: [campo], message: 'Este dato es obligatorio' })
        }),
      ),
    [tipo],
  )
  const form = useForm<Valores>({
    resolver,
    mode: 'onTouched',
    defaultValues: { objetivo: '', valor_m2: '', desde: hoy, tipo_zona: '', servicio: '', disponible: '', motivo: '' },
  })
  const unaVez = useFormularioUnico()

  const lugares = catalogo ? (t.capa === 'colonias' ? catalogo.colonias : catalogo.regiones) : []
  const opciones = lugares.map((o) => ({ valor: String(o.id), etiqueta: o.nombre }))
  const objetivo = form.watch('objetivo')
  const elegido = objetivo ? Number(objetivo) : undefined
  const lugar = lugares.find((o) => o.id === elegido)

  async function enviar(v: Valores) {
    const base = { valor_m2: null, tipo_zona: null, servicio: null, disponible: null, numero: null, poligono: null, objetivo: Number(v.objetivo), motivo: v.motivo }
    const data: SolicitudValor =
      tipo === 'suelo'
        ? { ...base, tipo, valor_m2: v.valor_m2, desde: v.desde }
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
        <aside className="flex flex-col gap-5 rounded-md border bg-card p-6 *:shrink-0 lg:overflow-y-auto">
          <div className="flex flex-col gap-1">
            <p className="text-sd text-muted-foreground">Propuesta para el Director</p>
            <h1 className="text-h2">{t.titulo}</h1>
            <p className="text-sd text-muted-foreground">{t.descripcion}</p>
          </div>
          {!catalogo ? (
            <p className="text-muted-foreground">Cargando…</p>
          ) : (
            <Form {...form}>
              <form onSubmit={unaVez(form.handleSubmit(enviar))} noValidate className="flex min-w-0 flex-col gap-2 [&>*]:min-w-0">
                <CampoBuscable control={form.control} name="objetivo" etiqueta={t.lugar} opciones={opciones} />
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
