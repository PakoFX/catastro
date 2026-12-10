import { CircleCheck, CircleDashed, CircleX, Info } from 'lucide-react'

import type { ValidacionTrazoOutput } from '@/lib/api/modelos'

const m2 = (v: string | number) => `${Number(v).toLocaleString('es-MX', { minimumFractionDigits: 2, maximumFractionDigits: 2 })} m²`

/** RF-EDI-03 / RF-MOV-04: área contra la referencia y las revisiones. Misma altura con o sin validación. */
export function ResumenTrazo({
  validacion: v,
  referencia,
  rotulo,
  subdivision,
}: {
  validacion?: ValidacionTrazoOutput | null
  referencia: string
  /** «Área en escritura», «Suma de los predios», «Predio madre». */
  rotulo: string
  subdivision: boolean
}) {
  const diferencia = v ? (Math.abs(Number(v.area_m2) - Number(referencia)) / Number(referencia)) * 100 : undefined
  const revisiones: [string, boolean | undefined][] = [
    ['Dentro del límite municipal', v?.dentro_municipio],
    [
      v?.manzana ? `Dentro de la manzana ${v.manzana}` : v?.sector_rural ? `Sector rural ${v.sector_rural} al autorizar` : 'Dentro de una manzana',
      v ? !!(v.manzana || v.sector_rural) : undefined,
    ],
    [v?.traslape ? `Se encima con el predio ${v.traslape}` : 'Sin traslape con predios activos', v ? !v.traslape : undefined],
  ]
  if (subdivision)
    revisiones.push(['Lotes dentro del predio madre', v?.dentro_origen ?? undefined], ['La suma de los lotes cuadra con la madre', v?.cuadra ?? undefined])
  return (
    <>
      <dl className="grid grid-cols-[1fr_auto] gap-x-4 gap-y-1 text-b1">
        <dt className="text-muted-foreground">Área calculada (UTM 15N)</dt>
        <dd className="text-right font-mono">{v ? m2(v.area_m2) : '—'}</dd>
        <dt className="text-muted-foreground">{rotulo}</dt>
        <dd className="text-right font-mono">{m2(referencia)}</dd>
        <dt className="text-muted-foreground">Diferencia</dt>
        <dd className="text-right font-mono">{diferencia === undefined ? '—' : `${diferencia.toFixed(1)} %`}</dd>
      </dl>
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
        {v?.problema ?? 'El trazo queda en borrador hasta que el Director lo autorice. No puedes autorizar tus propios trazos.'}
      </p>
    </>
  )
}
