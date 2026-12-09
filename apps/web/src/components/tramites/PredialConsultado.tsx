import { Landmark } from 'lucide-react'

import { Chip } from '@/components/datos/Chip'

const PREDIAL = {
  al_corriente: { etiqueta: 'Al corriente', tono: 'exito', texto: 'Sin pagos pendientes. No hace falta el recibo.' },
  con_adeudo: { etiqueta: 'Con adeudo', tono: 'aviso', texto: 'Hay bimestres por pagar. No hace falta el recibo.' },
  exento: { etiqueta: 'Exento', tono: 'neutro', texto: 'Este predio no paga predial.' },
} as const

/** DIO-13 (RF-DOC-04): renglón del expediente con el predial que consulta el sistema, en vez de pedir el recibo. */
export function PredialConsultado({ predial }: { predial?: string | null }) {
  const estado = PREDIAL[predial as keyof typeof PREDIAL]
  if (!estado) return null
  return (
    <div className="flex flex-wrap items-start gap-3 border-t border-border py-3">
      <Landmark className="mt-0.5 size-5 shrink-0 text-muted-foreground" aria-hidden />
      <div className="min-w-48 flex-1">
        <p className="text-b1">Predial</p>
        <p className="text-sd text-muted-foreground">{estado.texto}</p>
      </div>
      <Chip tono={estado.tono} tamano="chico">
        {estado.etiqueta}
      </Chip>
    </div>
  )
}
