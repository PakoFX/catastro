import { ShieldCheck, ShieldQuestion, ShieldX } from 'lucide-react'

import { Chip } from '@/components/datos/Chip'
import type { VerificacionDocumentoOutput } from '@/lib/api/modelos'
import { formatoDia, formatoFecha } from '@/lib/formato'
import { cn } from '@/lib/utils'

export const TIPOS_DOCUMENTO: Record<string, string> = {
  cedula: 'Cédula catastral',
  no_adeudo: 'Constancia de no adeudo',
  recibo_oficial: 'Recibo oficial de pago',
  orden_pago: 'Orden de pago',
  acuse: 'Acuse',
}

type Tono = 'exito' | 'aviso' | 'error' | 'neutro'
const ESTADOS: Record<string, { titulo: string; chip: string; tono: Tono; nota?: string }> = {
  vigente: { titulo: 'Documento auténtico', chip: 'Vigente', tono: 'exito' },
  vencido: { titulo: 'Documento auténtico', chip: 'Vencido', tono: 'aviso', nota: 'Ya no tiene validez: solicita uno nuevo.' },
  sustituido: { titulo: 'Documento auténtico', chip: 'Sustituido', tono: 'aviso', nota: 'Hay un documento más reciente que lo reemplaza.' },
  cancelado: { titulo: 'Documento auténtico', chip: 'Cancelado', tono: 'error', nota: 'Fue cancelado por la Dirección de Catastro.' },
  firma_invalida: { titulo: 'Firma no válida', chip: 'No auténtico', tono: 'error', nota: 'Los datos no coinciden con la firma: no confíes en este documento.' },
}

const NO_AUTENTICO = ESTADOS.firma_invalida!

const ICONO: Record<Tono, { Icono: typeof ShieldCheck; clase: string }> = {
  exito: { Icono: ShieldCheck, clase: 'bg-success-bg text-success-fg' },
  aviso: { Icono: ShieldCheck, clase: 'bg-warning-bg text-warning-fg' },
  error: { Icono: ShieldX, clase: 'bg-error-bg text-error-fg' },
  neutro: { Icono: ShieldQuestion, clase: 'bg-muted text-muted-foreground' },
}

function Encabezado({ titulo, chip, tono }: { titulo: string; chip: string; tono: Tono }) {
  const { Icono, clase } = ICONO[tono]
  return (
    <div className="flex items-center gap-3">
      <span className={cn('flex size-10 shrink-0 items-center justify-center rounded-full', clase)}>
        <Icono className="size-5" aria-hidden />
      </span>
      <div className="flex flex-col gap-1">
        <h2 className="text-sh1">{titulo}</h2>
        <Chip tono={tono} tamano="chico">
          {chip}
        </Chip>
      </div>
    </div>
  )
}

/**
 * RF-45 (prototipo Verificador): lo que se puede decir en público de un documento
 * firmado. Mismo alto en todos los estados para que el formulario de abajo no brinque.
 */
/** Alto reservado del resultado (una columna en teléfono, dos en escritorio); lo usan también el esqueleto y el error. */
export const ALTO_RESULTADO = 'min-h-[28rem] sm:min-h-[23rem]'

export function ResultadoVerificacion({ verificacion: v }: { verificacion: VerificacionDocumentoOutput | null }) {
  const caja = cn('flex flex-col gap-4 rounded-xl border bg-card p-5 shadow-sm', ALTO_RESULTADO)
  if (!v)
    return (
      <section role="status" className={caja}>
        <Encabezado titulo="No encontramos este documento" chip="Sin registro" tono="neutro" />
        <p className="text-muted-foreground">
          Revisa que el código o el enlace estén completos. Si lo escaneaste de un documento impreso y no aparece, el documento no fue emitido
          por el Catastro.
        </p>
      </section>
    )
  const e = ESTADOS[v.resultado] ?? NO_AUTENTICO
  return (
    <section role="status" className={caja}>
      <Encabezado titulo={e.titulo} chip={e.chip} tono={e.tono} />
      <dl className="grid gap-x-6 gap-y-3 sm:grid-cols-2">
        {[
          ['Tipo', TIPOS_DOCUMENTO[v.tipo] ?? v.tipo, false],
          ['Folio', v.folio, true],
          ...(v.tipo === 'recibo_oficial' ? [] : [['Clave catastral', v.clave ?? '—', true]]),
          ['Emitida', formatoFecha(v.emitido_en), false],
          ['Vigente hasta', v.vigente_hasta ? formatoDia(v.vigente_hasta) : 'Sin vencimiento', false],
        ].map(([dt, dd, mono]) => (
          <div key={dt as string} className="flex flex-col gap-1">
            <dt className="text-sd text-muted-foreground">{dt}</dt>
            <dd className={cn('font-semibold break-all', mono && 'font-mono')}>{dd}</dd>
          </div>
        ))}
      </dl>
      {/* Renglón reservado: solo algunos estados traen nota. */}
      <p className="min-h-6 text-sd font-semibold">{e.nota}</p>
    </section>
  )
}
