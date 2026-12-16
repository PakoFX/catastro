import { CircleCheck, CircleDashed, CircleX, Info } from 'lucide-react'
import { Fragment } from 'react'

import type { PredioOrdenOutput, ValidacionTrazoOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'

const m2 = (v?: string | number | null) => v == null ? '—' : `${Number(v).toLocaleString('es-MX', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} m²`

/** RF-EDI-03 / RF-MOV-04: área contra la referencia y las revisiones. Misma altura con o sin validación. */
export function ResumenTrazo({
  validacion: v,
  referencia,
  rotulo,
  subdivision,
  aviso,
}: {
  validacion?: ValidacionTrazoOutput | null
  /** Null: en el alta no se declaró la superficie (#1139). */
  referencia: string | null
  /** «Área en escritura», «Suma de los predios», «Predio madre». */
  rotulo: string
  subdivision: boolean
  /** Qué sigue para quien mira: trazar, autorizar o esperar. Un problema del trazo lo reemplaza. */
  aviso: string
}) {
  const diferencia = v && Number(referencia) > 0 ? (Math.abs(Number(v.area_m2) - Number(referencia)) / Number(referencia)) * 100 : undefined
  // Un contorno que se cruza consigo mismo no se compara con nada más: el resto de las revisiones queda pendiente, no en rojo.
  const cruzado = !!v?.lotes?.some((l) => !l.valida)
  const r = cruzado ? undefined : v
  const revisiones: [string, boolean | undefined][] = [
    ['El contorno no se cruza consigo mismo', v ? !cruzado : undefined],
    ['Dentro del límite municipal', r?.dentro_municipio],
    [
      r?.manzana ? `Dentro de la manzana ${r.manzana}` : r?.sector_rural ? `Sector rural ${r.sector_rural} al autorizar` : 'Dentro de una manzana',
      r ? !!(r.manzana || r.sector_rural) : undefined,
    ],
    [r?.traslape ? `Se encima con el predio ${r.traslape}` : 'Sin traslape con predios activos', r ? !r.traslape : undefined],
  ]
  if (subdivision)
    revisiones.push(['Lotes dentro del predio madre', r?.dentro_origen ?? undefined], ['La suma de los lotes cuadra con la madre', r?.cuadra ?? undefined])
  // Mucha diferencia contra la escritura no impide enviar (la medida real manda), pero se dice antes de hacerlo.
  const muyDistinta = !subdivision && diferencia !== undefined && diferencia > 10
  return (
    <>
      <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 text-b1">
        <dt className="text-muted-foreground">Área calculada (UTM 15N)</dt>
        <dd className="text-right font-mono">{v ? m2(v.area_m2) : '—'}</dd>
        <dt className="text-muted-foreground">{rotulo}</dt>
        <dd className="text-right font-mono">{referencia == null ? 'Sin declarar' : m2(referencia)}</dd>
        <dt className="text-muted-foreground">Diferencia</dt>
        <dd className={`text-right font-mono ${muyDistinta ? 'font-semibold text-warning-fg' : ''}`}>{diferencia === undefined ? '—' : `${diferencia.toFixed(1)} %`}</dd>
      </dl>
      {muyDistinta && (
        <p className="text-sd text-warning-fg">
          El área difiere más de 10 % de la referencia. Confirma las medidas con la visita o el croquis antes de enviar.
        </p>
      )}
      <ul className="flex flex-col gap-2 text-sd" aria-live="polite">
        {revisiones.map(([texto, ok], i) => (
          <li key={i} className="flex items-center gap-2">
            {ok === undefined ? (
              <CircleDashed className="size-5 shrink-0 text-muted-foreground" aria-hidden />
            ) : ok ? (
              <CircleCheck className="size-5 shrink-0 text-success-fg" aria-hidden />
            ) : (
              <CircleX className="size-5 shrink-0 text-destructive" aria-hidden />
            )}
            <span className="truncate">{texto}</span>
            <span className="sr-only">{ok === undefined ? '(pendiente)' : ok ? '(cumple)' : '(no cumple)'}</span>
          </li>
        ))}
      </ul>
      <p role="status" className="flex min-h-[calc(2lh+1.5rem)] gap-2 rounded-md border border-info-fg/30 bg-info-bg p-3 text-sd text-info-fg">
        <Info className="size-5 shrink-0" aria-hidden />
        {v?.problema ?? aviso}
      </p>
    </>
  )
}

/**
 * #524: la orden ya autorizada no tiene borrador que validar (la API solo valida con la orden abierta). En vez de las
 * revisiones vacías, lo que quedó en el padrón: cada predio resultante con su clave y la superficie autorizada.
 */
export function TrazoAutorizado({ predios }: { predios: PredioOrdenOutput[] }) {
  return (
    <>
      <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 text-b1">
        {predios.map((p, i) => (
          <Fragment key={p.uuid}>
            <dt className="text-muted-foreground">{predios.length > 1 ? `Predio ${i + 1}` : 'Predio'}</dt>
            <dd className="text-right font-mono">{p.clave ? formatoClave(p.clave) : 'sin clave'}</dd>
            <dt className="text-muted-foreground">Superficie autorizada</dt>
            <dd className="text-right font-mono">{m2(p.superficie_m2)}</dd>
          </Fragment>
        ))}
      </dl>
      <p role="status" className="flex gap-2 rounded-md border border-success-fg/30 bg-success-bg p-3 text-sd text-success-fg">
        <CircleCheck className="size-5 shrink-0" aria-hidden />
        El Director autorizó este trazo. Al autorizar se revisó otra vez que estuviera dentro del municipio y de su manzana, y
        sin traslape con otros predios.
      </p>
    </>
  )
}
