import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Lock, Plus, Send, Trash2 } from 'lucide-react'
import { useEffect, useState } from 'react'
import { toast } from 'sonner'

import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { SelectorOpciones } from '@/components/datos/SelectorOpciones'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { getCapturaCedulaQueryKey, getCapturaCedulaQueryOptions, getCasoTramiteQueryOptions, getDetalleQueryOptions, useEnviarAFirma, useGuardarCaptura } from '@/lib/api/endpoints/tramites/tramites'
import type { DatosCapturaOutput, DetalleTramiteOutput } from '@/lib/api/modelos'
import { formatoPesos } from '@/lib/formato'
import { aNumero, errorNumero, sePuedeEscribir, type NumeroConstruccion } from '@/lib/numeros-captura'
import { etiquetaTerreno } from '@/lib/terreno'

const USOS = { habitacional: 'Habitacional', comercial: 'Comercial', industrial: 'Industrial', indefinido: 'Sin definir' }
const FISICOS = { baldio: 'Baldío', construido: 'Construido', en_construccion: 'En construcción', precaria: 'Precario' }
// Cada número de una construcción: el prefijo de su id y su etiqueta.
const NUMEROS: { campo: NumeroConstruccion; id: string; etiqueta: string }[] = [
  { campo: 'anio', id: 'anio', etiqueta: 'Año' },
  { campo: 'area_m2', id: 'area', etiqueta: 'Área m²' },
  { campo: 'niveles', id: 'niv', etiqueta: 'Niveles' },
]
const SUELOS = { temporal: 'Temporal', riego: 'Riego', humedad: 'Humedad', arido: 'Árido', pantanoso: 'Pantanoso' }
function Lista({
  id,
  etiqueta,
  valor,
  opciones,
  vacio,
  onCambiar,
  disabled,
  className = '',
}: {
  id: string
  etiqueta: string
  valor: string
  opciones: Record<string, string>
  vacio?: boolean
  onCambiar: (v: string | null) => void
  disabled: boolean
  className?: string
}) {
  return (
    <SelectorOpciones
      id={id}
      etiqueta={etiqueta}
      valor={valor || undefined}
      opciones={Object.entries(opciones).map(([valor, etiqueta]) => ({ valor, etiqueta }))}
      onCambiar={(v) => onCambiar(v ?? null)}
      disabled={disabled}
      vacio={vacio ? 'Sin registrar' : undefined}
      className={`min-w-0 ${className}`}
      triggerClassName="min-h-12 min-w-0 text-left whitespace-normal data-[size=default]:h-auto disabled:cursor-default disabled:opacity-100 *:data-[slot=select-value]:line-clamp-none *:data-[slot=select-value]:min-w-0 *:data-[slot=select-value]:wrap-anywhere"
    />
  )
}

/**
 * RF-TRA-11: el Gestor captura la cédula y ve el avalúo; se aplica al predio cuando el Director firma.
 * BPMN G7: con la captura guardada, el Gestor la envía a firma (la API dice cuándo con `enviable`).
 * MIG-12 (#311): en el alta es la captura de la visita; va con el trazo y se aplica cuando el Director autoriza el plano.
 */
export function CapturaCedula({ folio, edita, deOficio = false, onEnviada }: { folio: string; edita: boolean; deOficio?: boolean; onEnviada?: (d: DetalleTramiteOutput) => Promise<void> }) {
  const queryClient = useQueryClient()
  const consulta = useQuery(getCapturaCedulaQueryOptions(folio))
  const tramite = useQuery(getDetalleQueryOptions(folio)).data?.data
  // MIG-20 (#534): si el caso lo lleva otro Gestor, la API la marca no editable y aquí se dice quién la lleva.
  const caso = useQuery(getCasoTramiteQueryOptions(folio)).data?.data
  const deOtro = caso?.asignado && !caso.mio ? caso.asignado : undefined
  const estado = tramite?.estado
  const alta = tramite?.tipo === 'alta'
  const titulo = alta ? 'Uso y construcciones del predio' : 'Cédula'
  const guardar = useGuardarCaptura()
  const enviarAFirma = useEnviarAFirma()
  const c = consulta.data?.data
  const [d, setD] = useState<DatosCapturaOutput>()
  const [error, setError] = useState('')
  // Al intentar guardar se marcan todos los números que falten, aunque no se haya pasado por ellos.
  const [intentado, setIntentado] = useState(false)
  useEffect(() => setD(c?.datos), [c?.datos])

  if (consulta.isError)
    return (
      <Panel titulo={titulo}>
        <p role="alert" className="text-destructive">
          {interpretarError(consulta.error).message}
        </p>
      </Panel>
    )
  if (!c || !d) return <Skeleton className="h-64 w-full" />
  const fijo = !edita || !c.editable
  const opciones = (o: { clave: string; nombre: string }[]) => Object.fromEntries(o.map((x) => [x.clave, x.nombre]))
  const construccion = (i: number, cambio: Partial<DatosCapturaOutput['construcciones'][number]>) =>
    setD({ ...d, construcciones: d.construcciones.map((x, j) => (j === i ? { ...x, ...cambio } : x)) })

  async function enviar() {
    if (!d) return
    const malo = d.construcciones.flatMap((x, i) => NUMEROS.filter((n) => errorNumero(n.campo, x[n.campo])).map((n) => `${n.id}-${i}`))[0]
    setIntentado(!!malo)
    if (malo) {
      setError('Corrige los números marcados en las construcciones.')
      document.getElementById(malo)?.focus()
      return
    }
    try {
      setError('')
      const r = await guardar.mutateAsync({ folio, data: d })
      queryClient.setQueryData(getCapturaCedulaQueryKey(folio), { ...consulta.data!, data: r.data })
      toast.success('Captura guardada')
    } catch (e) {
      const p = interpretarError(e)
      setError(Object.values(p.campos)[0] ?? p.message)
    }
  }

  async function aFirma() {
    try {
      setError('')
      const r = await enviarAFirma.mutateAsync({ folio })
      await queryClient.invalidateQueries({ queryKey: getCapturaCedulaQueryKey(folio) })
      await onEnviada?.(r.data)
      toast.success('Cédula enviada a firma')
    } catch (e) {
      setError(interpretarError(e).message)
    }
  }
  const sinGuardar = d !== c.datos

  return (
    <Panel titulo={titulo}>
      <form
        className="flex flex-col gap-4"
        onSubmit={(e) => {
          e.preventDefault()
          void enviar()
        }}
      >
        {fijo && <SoloLectura estado={estado} edita={edita} alta={alta} deOtro={deOtro} />}
        {alta && !deOficio && (
          <p className="text-sd text-muted-foreground">
            El ciudadano declaró: {etiquetaTerreno(c.declarado) ?? 'nada'}. Solo vale lo que captures en la visita.
          </p>
        )}
        <Lista id="uso" etiqueta="Destino" valor={d.uso} opciones={USOS} disabled={fijo} onCambiar={(v) => setD({ ...d, uso: v ?? 'indefinido' })} />
        {c.tipo_predio === 'rural' ? (
          <Lista id="suelo" etiqueta="Tipo de suelo" valor={d.tipo_suelo ?? ''} opciones={SUELOS} vacio disabled={fijo} onCambiar={(v) => setD({ ...d, tipo_suelo: v })} />
        ) : (
          <Lista id="fisico" etiqueta="Estado físico" valor={d.estado_fisico ?? ''} opciones={FISICOS} vacio disabled={fijo} onCambiar={(v) => setD({ ...d, estado_fisico: v })} />
        )}
        <fieldset className="flex flex-col gap-2" disabled={fijo}>
          <legend className="mb-1 font-semibold">Méritos y deméritos</legend>
          {c.coeficientes.map((x) => (
            <label key={x.id} className="flex items-center gap-3">
              <input
                type="checkbox"
                className="size-4 shrink-0 accent-primary"
                checked={d.coeficientes.includes(x.id)}
                onChange={(e) => setD({ ...d, coeficientes: e.target.checked ? [...d.coeficientes, x.id] : d.coeficientes.filter((i) => i !== x.id) })}
              />
              <span>
                {x.nombre} <span className="text-sd text-muted-foreground">× {x.factor}</span>
              </span>
            </label>
          ))}
        </fieldset>
        <fieldset className="flex flex-col gap-3" disabled={fijo}>
          <legend className="mb-1 font-semibold">Construcciones</legend>
          {d.construcciones.map((x, i) => (
            <div key={i} className="@container rounded-md border p-3">
              <div className="grid gap-3 @xs:grid-cols-2">
                <Lista
                  id={`tip-${i}`}
                  etiqueta="Tipología"
                  className="@xs:col-span-2"
                  valor={String(x.tipologia_id)}
                  opciones={Object.fromEntries(c.tipologias.map((t) => [String(t.id), t.nombre]))}
                  disabled={fijo}
                  onCambiar={(v) => construccion(i, { tipologia_id: Number(v) })}
                />
                <Lista id={`est-${i}`} etiqueta="Conservación" valor={x.estado} opciones={opciones(c.conservaciones)} disabled={fijo} onCambiar={(v) => construccion(i, { estado: v ?? x.estado })} />
                <Lista id={`ter-${i}`} etiqueta="Terminación" valor={x.terminacion} opciones={opciones(c.terminaciones)} disabled={fijo} onCambiar={(v) => construccion(i, { terminacion: v ?? x.terminacion })} />
                {NUMEROS.map((n) => (
                  <CampoNumero key={n.campo} id={`${n.id}-${i}`} campo={n.campo} etiqueta={n.etiqueta} valor={x[n.campo]} fijo={fijo} intentado={intentado}
                    onCambiar={(v) => construccion(i, { [n.campo]: v })} />
                ))}
                {!fijo && (
                  <Button type="button" variant="ghost" className="justify-self-start" onClick={() => setD({ ...d, construcciones: d.construcciones.filter((_, j) => j !== i) })}>
                    <Trash2 aria-hidden /> Quitar
                  </Button>
                )}
              </div>
            </div>
          ))}
          {d.construcciones.length === 0 && <p className="text-sd text-muted-foreground">Sin construcciones.</p>}
          {!fijo && c.tipologias[0] && (
            <Button
              type="button"
              variant="outline"
              className="self-start"
              onClick={() =>
                setD({
                  ...d,
                  construcciones: [
                    ...d.construcciones,
                    { id: null, tipologia_id: c.tipologias[0]!.id, estado: c.conservaciones[0]?.clave ?? 'bueno', terminacion: c.terminaciones[0]?.clave ?? 'terminada', anio: new Date().getFullYear(), area_m2: 1, niveles: 1 },
                  ],
                })
              }
            >
              <Plus aria-hidden /> Agregar construcción
            </Button>
          )}
        </fieldset>
        <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1">
          <dt className="text-muted-foreground">Terreno</dt>
          <dd className="text-right tabular-nums">{formatoPesos(c.avaluo.terreno)}</dd>
          <dt className="text-muted-foreground">Construcciones</dt>
          <dd className="text-right tabular-nums">{formatoPesos(c.avaluo.construcciones)}</dd>
          <dt className="font-semibold">Avalúo {c.avaluo.provisional ? 'provisional' : 'catastral'}</dt>
          <dd className="text-right font-semibold tabular-nums">{formatoPesos(c.avaluo.total)}</dd>
        </dl>
        {!fijo && (
          <>
            <p role="alert" className="min-h-5 text-sd text-destructive">
              {error}
            </p>
            <Button type="submit" disabled={guardar.isPending}>
              {guardar.isPending ? 'Guardando…' : 'Guardar captura'}
            </Button>
            {c.enviable && (
              <>
                <Button type="button" variant="outline" disabled={sinGuardar || enviarAFirma.isPending} onClick={() => void aFirma()}>
                  <Send aria-hidden /> {enviarAFirma.isPending ? 'Enviando…' : 'Enviar a firma'}
                </Button>
                <p className="min-h-5 text-sd text-muted-foreground">{sinGuardar ? 'Guarda la captura antes de enviarla a firma.' : ''}</p>
              </>
            )}
          </>
        )}
      </form>
    </Panel>
  )
}

/** Un número de la construcción: no deja escribir letras ni signos y dice qué falta al salir del campo o al guardar. */
function CampoNumero({ id, campo, etiqueta, valor, fijo, intentado, onCambiar }: {
  id: string
  campo: NumeroConstruccion
  etiqueta: string
  valor: number
  fijo: boolean
  intentado: boolean
  onCambiar: (v: number) => void
}) {
  const [texto, setTexto] = useState('')
  const [tocado, setTocado] = useState(false)
  // Se respeta lo escrito («120.») mientras valga lo mismo; si el valor cambió por fuera, manda el valor.
  const mostrado = Object.is(aNumero(texto), valor) ? texto : Number.isNaN(valor) ? '' : String(valor)
  const error = !fijo && (tocado || intentado) ? errorNumero(campo, valor) : undefined
  return (
    <div className="grid content-start gap-1.5">
      <Label htmlFor={id}>{etiqueta}</Label>
      <Input
        id={id}
        type="text"
        inputMode={campo === 'area_m2' ? 'decimal' : 'numeric'}
        sufijo={campo === 'area_m2' ? 'm²' : undefined}
        autoComplete="off"
        className="disabled:cursor-default disabled:opacity-100"
        value={mostrado}
        aria-invalid={!!error}
        aria-describedby={fijo ? undefined : `${id}-error`}
        onBlur={() => setTocado(true)}
        onChange={(e) => {
          const nuevo = e.target.value.trim()
          if (!sePuedeEscribir(campo, nuevo)) return
          setTexto(nuevo)
          onCambiar(aNumero(nuevo))
        }}
      />
      {/* Renglón reservado: el error no mueve lo de abajo. */}
      {!fijo && <p id={`${id}-error`} className="min-h-5 text-sd text-destructive">{error}</p>}
    </div>
  )
}

/** Por qué la captura no se puede editar; sin esto, los campos solo se ven apagados. */
function SoloLectura({ estado, edita, alta, deOtro }: { estado?: string; edita: boolean; alta: boolean; deOtro?: string }) {
  const [titulo, detalle] =
    estado === 'emitido'
      ? [alta ? 'Alta autorizada: solo lectura' : 'Cédula emitida: solo lectura', 'Estos datos ya se aplicaron al predio.']
      : estado === 'por_autorizar' && !alta
        ? ['En firma: solo lectura', 'El Director revisa esta captura; si la devuelve, se puede corregir.']
        : edita && deOtro
          ? ['Lo lleva otro Gestor: solo lectura', `La captura la edita ${deOtro}, que lleva el caso.`]
          : estado === 'por_autorizar'
            ? ['Plano con el Director: solo lectura', 'Se aplica al predio cuando autorice el alta; si devuelve el plano, se puede corregir.']
            : ['Solo lectura', edita ? 'El trámite ya no admite cambios en la captura.' : 'Solo el Gestor de casos edita la captura.']
  return (
    <div role="status" className="flex items-start gap-3 rounded-md border bg-muted p-3">
      <Lock className="mt-0.5 size-4 shrink-0" aria-hidden />
      <p className="text-sd">
        <span className="font-semibold">{titulo}.</span> {detalle}
      </p>
    </div>
  )
}
