import type { ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { CLASIFICACIONES } from '@/components/predios/Clasificaciones'
import { Skeleton } from '@/components/ui/skeleton'
import type { FichaPredioOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDia, formatoDireccion, formatoPesos, formatoSuperficie, hoyLocal } from '@/lib/formato'
import { superficies } from '@/lib/superficie'

/** Ficha del predio seleccionado (RF-MAP-04). `children` = acciones (trámites). */
export function FichaPredio({ ficha, children }: { ficha?: FichaPredioOutput; children?: ReactNode }) {
  if (!ficha) return <Skeleton className="h-72 w-full" />
  const vencida = ficha.cedula_vence && ficha.cedula_vence < hoyLocal()
  const superficie = superficies(ficha.superficie_m2, ficha.superficie_calc_m2)

  return (
    <section aria-labelledby="ficha-titulo" className="flex flex-col gap-4 rounded-md border border-border bg-background p-5">
      <header className="flex items-start justify-between gap-3">
        <div>
          <h2 id="ficha-titulo" className="text-sh1 font-semibold">
            {formatoDireccion(ficha, { incluirColonia: false })}
          </h2>
          <p className="text-sd text-muted-foreground">
            {ficha.colonia} · CP {ficha.codigo_postal ?? '—'}
          </p>
        </div>
        <Chip tono={ficha.estado === 'activo' ? 'exito' : 'neutro'} tamano="chico" className="capitalize">
          {ficha.estado}
        </Chip>
      </header>

      <dl className="grid grid-cols-2 gap-x-4 gap-y-3 text-sd">
        <Dato termino="Clave catastral" ancho>
          <span className="font-mono">{formatoClave(ficha.clave)}</span>
        </Dato>
        <Dato termino="Titular" ancho>{ficha.titular ?? '—'}</Dato>
        {/* #1146: la región catastral (AGEB de INEGI) que va en la clave, para no tener que leerla en los dígitos. */}
        {ficha.zona && ficha.region && (
          <Dato termino="Región" ancho>
            {ficha.zona}-{ficha.region}
            {ficha.nombre_region && ` · ${ficha.nombre_region}`}
          </Dato>
        )}
        <Dato termino="Tipo y uso">
          <span className="capitalize">{ficha.tipo_predio} · {ficha.uso}</span>
        </Dato>
        <Dato termino={superficie.difiere ? 'Superficie del plano' : 'Superficie'}>
          {formatoSuperficie(superficie.principal)}
          {superficie.difiere && (
            <span className="block text-xs font-normal text-muted-foreground">
              Escritura {formatoSuperficie(superficie.escritura)} · diferencia {superficie.diferencia} m²
            </span>
          )}
        </Dato>
        <Dato termino="Valor de suelo">{ficha.valor_suelo_m2 ? `${formatoPesos(ficha.valor_suelo_m2)} / m²` : '—'}</Dato>
        <Dato termino="Predial">
          {/* #696: de qué tipo es el exento (bien municipal, ejido o institución). */}
          {ficha.exento ? `Exento · ${CLASIFICACIONES[ficha.tipo_registro] ?? ficha.tipo_registro}` : ficha.al_corriente ? 'Al corriente' : `Adeudo ${formatoPesos(ficha.saldo_predial)}`}
        </Dato>
      </dl>

      {ficha.cedula_folio ? (
        <p role="status" className="rounded-sm bg-muted p-3 text-sd">
          Cédula {ficha.cedula_folio} {vencida ? 'venció' : 'vence'} el {formatoDia(ficha.cedula_vence)}.
          {vencida && ' Solicita una nueva para cualquier trámite notarial.'}
        </p>
      ) : (
        <p className="rounded-sm bg-muted p-3 text-sd">Este predio aún no tiene cédula catastral.</p>
      )}
      {!ficha.valor_autorizado && <p className="text-sd text-muted-foreground">Sin valor autorizado: la cédula saldría con valor provisional.</p>}

      {children && <div className="flex flex-col gap-2">{children}</div>}
    </section>
  )
}

function Dato({ termino, ancho, children }: { termino: string; ancho?: boolean; children: ReactNode }) {
  return (
    <div className={ancho ? 'col-span-2' : undefined}>
      <dt className="text-muted-foreground">{termino}</dt>
      <dd className="font-semibold">{children}</dd>
    </div>
  )
}
