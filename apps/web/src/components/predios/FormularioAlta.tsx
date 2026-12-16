import { zodResolver } from '@hookform/resolvers/zod'
import { type ReactNode, useEffect, useRef, useState } from 'react'
import { type Control, useForm, useFormContext, useWatch } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoCasilla, CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LIMITES } from '@/components/mapa/estilo'
import { SelectorPunto } from '@/components/mapa/SelectorPunto'
import { OpcionesTerreno } from '@/components/predios/OpcionesTerreno'
import { SelectorColonia } from '@/components/predios/SelectorColonia'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useCallesCercanas, useColoniaEnPunto, useColonias, useManzanaEnPunto } from '@/lib/api/endpoints/mapa/mapa'
import { useSolicitarAlta } from '@/lib/api/endpoints/ordenes/ordenes'
import { interpretarError } from '@/lib/api/cliente'
import type { CalleCercanaOutput, DetalleTramiteOutput } from '@/lib/api/modelos'
import { componerDomicilio } from '@/lib/domicilio'
import { useFormularioUnico } from '@/lib/envio'
import { aplicarErrorApi } from '@/lib/formulario'
import { OPCIONES_TERRENO } from '@/lib/terreno'

const [[oeste, sur], [este, norte]] = LIMITES.maxBounds
const SIN_DECLARAR = 'sin_declarar'
const SIN_CALLE = 'sin_calle'
const CAMPOS_CALLE = ['calle_id', 'entre_1', 'entre_2'] as const
type CampoCalle = (typeof CAMPOS_CALLE)[number]
/** Número exterior: lleva al menos un dígito (12, 12-A, 1200 B, Mz 3 Lt 5). Sin número se marca aparte. */
const NUMERO = /^(?=.*\d)[\p{L}\d][\p{L}\d .#/-]{0,19}$/u
const INTERIOR = /^[\p{L}\d][\p{L}\d .#/-]{0,9}$/u
const EDIFICIO = /^[\p{L}\d][\p{L}\d .#/-]{0,29}$/u
const letras = (t: string) => [...t].filter((c) => /[\p{L}\p{N}]/u.test(c)).length
const idCalle = z.number().int().nullable()
const FUERA = 'Ese punto está fuera del municipio de Coatzacoalcos (en el mar o en otro municipio). Marca tu terreno dentro del límite municipal.'

const esquema = z
  .object({
    tipo_predio: z.enum(['urbano', 'suburbano', 'rural'], 'Elige el tipo de predio'),
    // #1139: opcional; quien no la sabe la deja vacía y se mide en la visita. Se acepta la coma decimal («120,5») y se manda con punto, como la espera la API.
    superficie_m2: z
      .string()
      .trim()
      .transform((v) => v.replace(',', '.'))
      .pipe(
        z
          .string()
          .regex(/^(\d{1,8}(\.\d{1,2})?)?$/, 'Escribe los m² de tu escritura, solo con números y hasta 2 decimales (p. ej. 120.5)')
          .refine((v) => v === '' || Number(v) > 0, 'La superficie debe ser mayor a cero')
          .refine((v) => Number(v) <= 10_000_000, 'Máximo 10,000,000 m²'),
      ),
    terreno: z.enum([SIN_DECLARAR, ...OPCIONES_TERRENO.map(({ valor }) => valor)]),
    punto: z
      .tuple([
        z.number().min(oeste, 'Elige un punto dentro del municipio').max(este, 'Elige un punto dentro del municipio'),
        z.number().min(sur, 'Elige un punto dentro del municipio').max(norte, 'Elige un punto dentro del municipio'),
      ])
      .nullable(),
    sin_punto: z.boolean(),
    // #1139: lo que dijo el mapa del punto. No se envía: decide si se puede seguir y si la colonia puede faltar.
    ubicacion: z.enum(['pendiente', 'con_colonia', 'sin_colonia', 'fuera']),
    colonia_id: z.number().int().nullable(),
    calle_id: idCalle,
    calle_escrita: z.string().trim().max(120, 'Máximo 120 caracteres'),
    numero: z.string().trim(),
    sin_numero: z.boolean(),
    interior: z.string().trim(),
    manzana: z.string().trim(),
    lote: z.string().trim(),
    edificio: z.string().trim(),
    entre_1: idCalle,
    entre_2: idCalle,
  })
  .superRefine((v, ctx) => {
    const falta = (path: string, message: string) => ctx.addIssue({ code: 'custom', path: [path], message })
    if (!v.sin_punto && v.punto == null) falta('punto', 'Toca el mapa donde está tu terreno, o marca «No puedo marcarlo en el mapa»')
    const conPunto = !v.sin_punto && v.punto != null
    if (conPunto && v.ubicacion === 'fuera') falta('punto', FUERA)
    else if (v.colonia_id == null && !(conPunto && v.ubicacion === 'sin_colonia'))
      falta('colonia_id', conPunto ? 'Todavía no sabemos en qué colonia cae tu punto: espera un momento o elígela de la lista' : 'Elige la colonia')
    if (v.calle_id == null && letras(v.calle_escrita) < 3) falta('calle_escrita', 'Escribe el nombre de tu calle')
    if (!v.sin_numero && !NUMERO.test(v.numero)) falta('numero', 'Escribe el número, p. ej. 12, 12-A o Mz 3 Lt 5; si no tiene, marca «Sin número»')
    if (v.interior && !INTERIOR.test(v.interior)) falta('interior', 'Hasta 10 letras o números, p. ej. 3 o B')
    if (v.manzana && !INTERIOR.test(v.manzana)) falta('manzana', 'Hasta 10 letras o números, p. ej. 3 o 12-B')
    if (v.lote && !INTERIOR.test(v.lote)) falta('lote', 'Hasta 10 letras o números, p. ej. 5')
    if (v.edificio && !EDIFICIO.test(v.edificio)) falta('edificio', 'Hasta 30 letras o números, p. ej. Torre B')
    const calles = [v.calle_id, v.entre_1, v.entre_2].filter((x) => x != null)
    if (new Set(calles).size !== calles.length) falta('entre_2', 'Elige calles distintas')
  })

type Formulario = z.input<typeof esquema>

function unaPorNombre(calles: CalleCercanaOutput[]) {
  const vistas = new Set<string>()
  return [...calles].sort((a, b) => a.distancia_m - b.distancia_m).filter(({ nombre, tipo_vialidad }) => {
    const llave = `${tipo_vialidad} ${nombre}`.toLocaleLowerCase('es')
    if (vistas.has(llave)) return false
    vistas.add(llave)
    return true
  })
}

/**
 * RF-MOV-01: el ciudadano pide el alta de un predio que aún no aparece en el padrón. El mapa va primero: el punto
 * llena la colonia y ofrece las calles cercanas, así la calle no se escribe dos veces. Quien no sabe ubicarlo lo dice
 * y escribe la colonia y la calle. Va en su propia pantalla (/mis-predios/alta), cómoda en el teléfono.
 */
export function FormularioAlta({
  onSolicitado,
  onCancelar,
}: {
  onSolicitado: (t: DetalleTramiteOutput) => void
  onCancelar: () => void
}) {
  const alta = useSolicitarAlta()
  const colonias = useColonias()
  const form = useForm<Formulario>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: {
      tipo_predio: 'urbano',
      superficie_m2: '',
      terreno: SIN_DECLARAR,
      punto: null,
      sin_punto: false,
      ubicacion: 'pendiente',
      colonia_id: null,
      calle_id: null,
      calle_escrita: '',
      numero: '',
      sin_numero: false,
      interior: '',
      manzana: '',
      lote: '',
      edificio: '',
      entre_1: null,
      entre_2: null,
    },
  })
  const [coloniaId, punto, sinPunto, calleId, sinNumero] = useWatch({
    control: form.control,
    name: ['colonia_id', 'punto', 'sin_punto', 'calle_id', 'sin_numero'],
  })
  const opciones = colonias.data?.data ?? []
  const colonia = opciones.find(({ id }) => id === coloniaId)
  // Solo la colonia elegida a mano acerca el mapa: la que llega del punto no debe moverlo bajo el dedo.
  const [caja, setCaja] = useState<number[]>()
  const [lng, lat] = punto ?? [0, 0]
  const delPunto = useColoniaEnPunto({ lng, lat }, { query: { enabled: punto != null, retry: false, staleTime: Infinity } })
  const calles = useCallesCercanas({ lng, lat }, { query: { enabled: punto != null, staleTime: Infinity } })
  const manzanaPunto = useManzanaEnPunto({ lng, lat }, { query: { enabled: punto != null && !sinPunto, retry: false, staleTime: Infinity } })
  // La última manzana que pusimos del mapa: si la persona escribió otra, ya no se toca.
  const manzanaPuesta = useRef('')
  // Una calle larga tiene varios registros con el mismo nombre: se ofrece una vez, la más cercana.
  const lista = punto && !calles.isError ? unaPorNombre(calles.data?.data ?? []) : []
  const [aviso, setAviso] = useState<string>()
  // #987: lo que la persona eligió a mano (también «la escribo» o «sin especificar»); al mover el punto no se cambia sin avisar.
  const aMano = useRef(new Map<CampoCalle, number | null>())
  const [avisoCalles, setAvisoCalles] = useState<string>()
  // Cada marca cuenta, aunque caiga en las mismas coordenadas; mientras se buscan sus calles no hay lista.
  const [marcas, setMarcas] = useState(0)
  const idsCercanas = punto && !sinPunto && !calles.isPending ? lista.map((c) => c.id).join(',') : null

  const idDelPunto = delPunto.data?.data.id
  // #1139: 422 = fuera del municipio; 404 = dentro, pero sin colonia en el mapa (rural o sin catalogar).
  const falla = delPunto.isError ? interpretarError(delPunto.error).status : undefined
  // La última colonia que pusimos del mapa: si el punto nuevo no cae en ninguna, se quita; la elegida a mano se queda.
  const coloniaPuesta = useRef<number>(null)
  useEffect(() => {
    form.setValue('ubicacion', idDelPunto != null ? 'con_colonia' : falla === 422 ? 'fuera' : falla === 404 ? 'sin_colonia' : 'pendiente')
    if (idDelPunto != null || falla !== undefined) void form.trigger('punto')
    if (idDelPunto != null) {
      const antes = form.getValues('colonia_id')
      form.setValue('colonia_id', idDelPunto, { shouldValidate: true })
      coloniaPuesta.current = idDelPunto
      const nombre = delPunto.data?.data.nombre
      setAviso(antes != null && antes !== idDelPunto ? `Cambiamos la colonia a ${nombre}: ahí cae el punto que marcaste.` : `Según el mapa, tu terreno está en ${nombre}.`)
    } else if (falla !== undefined) {
      if (coloniaPuesta.current != null && form.getValues('colonia_id') === coloniaPuesta.current) form.setValue('colonia_id', null)
      coloniaPuesta.current = null
      if (falla === 404) form.clearErrors('colonia_id')
      setAviso(
        falla === 422
          ? undefined
          : falla === 404
            ? 'Ese punto está dentro del municipio, pero no cae en ninguna colonia del mapa. Puedes continuar: la colonia queda por definir. Si la conoces, elígela de la lista.'
            : 'No pudimos comprobar en qué colonia cae tu punto. Elige la colonia de la lista.',
      )
    }
  }, [idDelPunto, falla, form, delPunto.data?.data.nombre])

  // La manzana se llena sola con la del punto, salvo que la persona haya escrito otra. Si el punto ya no cae en una
  // manzana (o no se marca), se quita la que habíamos puesto.
  const numeroManzana = punto && !sinPunto ? (manzanaPunto.data?.data.numero ?? (manzanaPunto.isError ? '' : undefined)) : ''
  useEffect(() => {
    if (numeroManzana === undefined) return
    const actual = form.getValues('manzana').trim()
    if (actual !== '' && actual !== manzanaPuesta.current) return
    form.setValue('manzana', numeroManzana, { shouldValidate: numeroManzana !== '' })
    manzanaPuesta.current = numeroManzana
  }, [numeroManzana, form])
  const manzana = form.watch('manzana')

  // #987: con las calles del punto, se eligen solas las más cercanas en lo que la persona no eligió a mano. Lo elegido
  // a mano se queda si sigue cerca; si no, se reemplaza y se avisa.
  useEffect(() => {
    if (idsCercanas == null) return
    const cercanas = idsCercanas === '' ? [] : idsCercanas.split(',').map(Number)
    let perdidas = 0
    for (const [campo, id] of aMano.current) {
      if (id != null && !cercanas.includes(id)) {
        aMano.current.delete(campo)
        perdidas++
      }
    }
    const libres = cercanas.filter((id) => ![...aMano.current.values()].includes(id))
    let puestas = 0
    for (const campo of CAMPOS_CALLE) {
      const id = aMano.current.has(campo) ? (aMano.current.get(campo) ?? null) : (libres.shift() ?? null)
      if (!aMano.current.has(campo) && id != null) puestas++
      form.setValue(campo, id, { shouldValidate: form.formState.isSubmitted })
    }
    setAvisoCalles(
      perdidas > 0
        ? perdidas === 1
          ? 'Moviste el punto y una calle que elegiste ya no queda cerca: la cambiamos. Revísala.'
          : 'Moviste el punto y unas calles que elegiste ya no quedan cerca: las cambiamos. Revísalas.'
        : puestas === 0
          ? undefined
          : puestas === 1
            ? 'Pusimos la calle más cercana al punto que marcaste. Puedes cambiarla.'
            : 'Pusimos las calles más cercanas al punto que marcaste. Puedes cambiarlas.',
    )
  }, [idsCercanas, marcas, form])

  // Sin punto en el mapa, la calle se escribe: no se queda ninguna elegida del mapa escondida.
  useEffect(() => {
    if (!sinPunto) return
    aMano.current.clear()
    for (const c of CAMPOS_CALLE) form.setValue(c, null)
    setAvisoCalles(undefined)
  }, [sinPunto, form])

  const unaVez = useFormularioUnico()
  async function enviar(v: z.output<typeof esquema>) {
    const nombreCalle = v.calle_id != null ? (lista.find((c) => c.id === v.calle_id)?.nombre ?? v.calle_escrita) : v.calle_escrita
    const entre = [v.entre_1, v.entre_2].filter((c) => c != null)
    try {
      const { data } = await alta.mutateAsync({
        data: {
          tipo_predio: v.tipo_predio,
          superficie_m2: v.superficie_m2 || undefined,
          colonia_id: v.colonia_id,
          domicilio: componerDomicilio(nombreCalle, v.numero, v.sin_numero, v),
          // #1173: también aparte, para que quede en la ficha del predio.
          numero_exterior: v.sin_numero ? undefined : v.numero,
          punto: v.sin_punto ? undefined : (v.punto ?? undefined),
          terreno: v.terreno === SIN_DECLARAR ? undefined : v.terreno,
          calle_id: v.calle_id,
          entre_calles: entre.length > 0 ? entre : undefined,
        },
      })
      onSolicitado(data)
    } catch (e) {
      const error = aplicarErrorApi(form, e)
      // El domicilio se arma de la calle y el número: su error va al número, que es lo que la persona escribe.
      const domicilio = error.campos.numero_exterior ?? error.campos.domicilio
      if (domicilio) {
        form.clearErrors('root')
        form.setError('numero', { message: domicilio }, { shouldFocus: true })
      }
    }
  }

  return (
        <Form {...form}>
          <form onSubmit={unaVez(form.handleSubmit(enviar))} noValidate
            className="grid gap-6 lg:grid-cols-[minmax(0,3fr)_minmax(22rem,2fr)] lg:items-start lg:gap-8">
            {/* El mapa se queda a la vista mientras se llena el domicilio. */}
            <fieldset className="flex min-w-0 flex-col gap-2 lg:sticky lg:top-4">
              <legend className="mb-1 font-semibold">¿Dónde está tu terreno?</legend>
              <FormField
                control={form.control}
                name="colonia_id"
                render={({ field }) => (
                  <SelectorColonia
                    colonias={opciones}
                    value={colonia}
                    onChange={(id) => {
                      field.onChange(id)
                      coloniaPuesta.current = null
                      setCaja(opciones.find((c) => c.id === id)?.bbox)
                      setAviso(undefined)
                    }}
                    onBlur={field.onBlur}
                    ref={field.ref}
                    estado={colonias.isError ? 'No se pudieron cargar las colonias' : colonias.isPending ? 'Cargando colonias…' : undefined}
                  />
                )}
              />
              {!sinPunto && (
                <FormField
                  control={form.control}
                  name="punto"
                  render={({ field }) => (
                    <FormItem>
                      <FormDescription>Toca el mapa justo donde está tu terreno. La colonia se llena sola y te mostramos las calles cercanas.</FormDescription>
                      <FormControl>
                        <SelectorPunto
                          value={field.value}
                          onChange={(p) => {
                            field.onChange(p)
                            setAviso(undefined)
                            setAvisoCalles(undefined)
                            setMarcas((n) => n + 1)
                            // Las calles dependen del punto: mientras llegan las del nuevo no queda ninguna (las elegidas a mano se
                            // recuerdan en aMano y vuelven si siguen cerca, #987).
                            for (const c of CAMPOS_CALLE) form.setValue(c, null)
                          }}
                          caja={caja}
                          alto="h-[60svh] min-h-80 lg:h-[max(30rem,calc(100dvh-14rem))]"
                        />
                      </FormControl>
                      <FormMessage />
                    </FormItem>
                  )}
                />
              )}
              {aviso && !sinPunto && <p role="status" className="text-sd text-muted-foreground">{aviso}</p>}
              <CampoCasilla control={form.control} name="sin_punto" etiqueta="No puedo marcarlo en el mapa" />
            </fieldset>

            <div className="flex min-w-0 flex-col gap-6">
            <fieldset className="flex flex-col gap-2">
              <legend className="mb-1 font-semibold">Domicilio</legend>
              {!sinPunto && punto ? (
                <>
                  <CallesDelPunto control={form.control} lista={lista} cargando={calles.isPending} onElegir={(c, id) => {
                      if (id === undefined) aMano.current.delete(c)
                      else aMano.current.set(c, id)
                      setAvisoCalles(undefined)
                    }}>
                    {calleId == null && <Campo control={form.control} name="calle_escrita" etiqueta={lista.length > 0 ? 'Nombre de tu calle' : 'Calle'} autoComplete="address-line1" />}
                  </CallesDelPunto>
                  {avisoCalles && !calles.isPending && lista.length > 0 && <p role="status" className="text-sd text-muted-foreground">{avisoCalles}</p>}
                </>
              ) : (
                <Campo
                  control={form.control}
                  name="calle_escrita"
                  etiqueta="Calle"
                  ayuda={sinPunto ? undefined : 'Si marcas tu terreno en el mapa, puedes elegirla de una lista.'}
                  autoComplete="address-line1"
                />
              )}
              {/* items-start: la columna del número exterior trae «Sin número» y es más alta; estirar la otra la bajaba. */}
              <div className="grid items-start gap-x-2 gap-y-5 sm:grid-cols-2">
                <div className="flex flex-col gap-2">
                  {!sinNumero && <Campo control={form.control} name="numero" etiqueta="Número exterior" prefijo="#" autoComplete="off" />}
                  <CampoCasilla control={form.control} name="sin_numero" etiqueta="Sin número" />
                </div>
                <Campo control={form.control} name="interior" etiqueta="Interior o depto." prefijo="#" opcional autoComplete="off" />
              </div>
              {/* #984: datos que no siempre hay; van dentro del domicilio. Dos por fila para que las etiquetas quepan en una línea.
                  mt-3: la casilla «Sin número» no trae renglón de error y quedaba pegada a «Manzana» (#1041). */}
              <div className="mt-3 grid items-start gap-2 sm:grid-cols-2">
                <Campo control={form.control} name="manzana" etiqueta="Manzana" prefijo="Mz" opcional autoComplete="off"
                  ayuda={manzana !== '' && manzana === manzanaPuesta.current ? 'Tomada del mapa; cámbiala si no es.' : undefined} />
                <Campo control={form.control} name="lote" etiqueta="Lote" prefijo="Lt" opcional autoComplete="off" />
                <Campo control={form.control} name="edificio" etiqueta="Edificio o torre" opcional autoComplete="off" />
              </div>
            </fieldset>

            <fieldset className="flex flex-col gap-2">
              <legend className="mb-1 font-semibold">El terreno</legend>
              <CampoOpciones
                control={form.control}
                name="tipo_predio"
                etiqueta="Tipo de predio"
                opciones={[
                  { valor: 'urbano', etiqueta: 'Urbano' },
                  { valor: 'suburbano', etiqueta: 'Suburbano' },
                  { valor: 'rural', etiqueta: 'Rural' },
                ]}
              />
              <Campo control={form.control} name="superficie_m2" etiqueta="Superficie según la escritura (m²)" sufijo="m²" opcional inputMode="decimal" autoComplete="off"
                ayuda="Si no la sabes, se mide en la visita." />
              <FormField
                control={form.control}
                name="terreno"
                render={({ field }) => (
                  <FormItem>
                    <OpcionesTerreno ref={field.ref} valor={field.value} onCambiar={field.onChange} sinDeclarar={SIN_DECLARAR} />
                    <FormMessage />
                  </FormItem>
                )}
              />
            </fieldset>

            <p className="text-sd text-muted-foreground">
              Después adjunta en el expediente de «Mis trámites» el documento de propiedad y el croquis que se te indiquen.
            </p>
            <div className="flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
              <Button type="button" variant="outline" onClick={onCancelar} disabled={form.formState.isSubmitting}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Solicitar alta
              </Button>
            </div>
            {/* El error general sale junto al botón que se acaba de tocar: no empuja nada ni queda fuera de la vista. */}
            <ErrorFormulario mensaje={form.formState.errors.root?.message} className="min-h-0" />
            </div>
          </form>
        </Form>
  )
}

/**
 * #506: con el punto marcado, las calles del mapa a 400 m o menos, de la más cercana a la más lejana. Si la suya no
 * aparece, la escribe. Las «entre calles» son opcionales. Una «entre calle» no ofrece la calle del predio ni la que ya
 * se eligió en la otra; si después se elige como calle del predio una que ya estaba entre las «entre calles», esa se quita.
 */
function CallesDelPunto({ control, lista, cargando, onElegir, children }: { control: Control<Formulario>; lista: CalleCercanaOutput[]; cargando: boolean; onElegir: (campo: CampoCalle, id: number | null | undefined) => void; children: ReactNode }) {
  const { setValue } = useFormContext<Formulario>()
  const [calle, entre1, entre2] = useWatch({ control, name: ['calle_id', 'entre_1', 'entre_2'] })
  const elegida = { calle_id: calle, entre_1: entre1, entre_2: entre2 }
  /** Lo que ya se eligió en los otros campos y no se ofrece en este. La calle del predio ofrece todas. */
  const ocupadas = (name: 'calle_id' | 'entre_1' | 'entre_2') =>
    name === 'calle_id' ? [] : [calle, name === 'entre_1' ? entre2 : entre1].filter((c) => c != null)
  if (cargando) return <p role="status" className="text-sd text-muted-foreground">Buscando las calles cercanas…</p>
  if (lista.length === 0) {
    return (
      <>
        <p className="text-sd text-muted-foreground">No encontramos calles del mapa cerca de ese punto; escribe la tuya.</p>
        {children}
      </>
    )
  }
  const opciones = lista.map((c) => ({ valor: String(c.id), nombre: `${c.tipo_vialidad === 'Calle' ? '' : `${c.tipo_vialidad} `}${c.nombre}`, distancia: `a ${c.distancia_m} m` }))
  const campo = (name: 'calle_id' | 'entre_1' | 'entre_2', etiqueta: string, ninguna: string) => (
    <FormField
      control={control}
      name={name}
      render={({ field }) => (
        // min-w-0 y truncate: un nombre largo («Francisco Florentino Domínguez Ramírez») se corta con «…» en vez de
        // salirse de su columna.
        <FormItem className="min-w-0">
          <FormLabel>{etiqueta}</FormLabel>
          <Select
            value={field.value == null ? SIN_CALLE : String(field.value)}
            onValueChange={(v) => {
              const id = v === SIN_CALLE ? null : Number(v)
              field.onChange(id)
              onElegir(name, id)
              if (name === 'calle_id' && id != null) {
                for (const otra of ['entre_1', 'entre_2'] as const) {
                  if (elegida[otra] === id) {
                    setValue(otra, null, { shouldValidate: true })
                    // Se vació sola: ya no es una elección de la persona.
                    onElegir(otra, undefined)
                  }
                }
              }
            }}
          >
            <FormControl>
              <SelectTrigger ref={field.ref} onBlur={field.onBlur} className="w-full min-w-0 *:data-[slot=select-value]:block *:data-[slot=select-value]:truncate">
                {/* #1039: la distancia ayuda a elegir en la lista; ya elegida, solo el nombre. */}
                <SelectValue>{field.value == null ? ninguna : opciones.find(({ valor }) => valor === String(field.value))?.nombre}</SelectValue>
              </SelectTrigger>
            </FormControl>
            <SelectContent>
              <SelectItem value={SIN_CALLE}>{ninguna}</SelectItem>
              {opciones
                .filter(({ valor }) => !ocupadas(name).includes(Number(valor)))
                .map(({ valor, nombre, distancia }) => (
                  <SelectItem key={valor} value={valor}>
                    {nombre} · {distancia}
                  </SelectItem>
                ))}
            </SelectContent>
          </Select>
          <FormMessage />
        </FormItem>
      )}
    />
  )
  return (
    <>
      {campo('calle_id', 'Tu calle', 'No aparece: la escribo')}
      {/* Si no aparece, se escribe aquí mismo, antes de las «entre calles». */}
      {children}
      <div className="grid items-start gap-3 xl:grid-cols-2">
        {campo('entre_1', 'Entre la calle (opcional)', 'Sin especificar')}
        {campo('entre_2', 'Y la calle (opcional)', 'Sin especificar')}
      </div>
    </>
  )
}
