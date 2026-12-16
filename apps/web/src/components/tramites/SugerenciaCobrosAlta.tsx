import { Button } from '@/components/ui/button'
import type { SugerenciaCobroOutput, TarifaCobroOutput } from '@/lib/api/modelos'
import { formatoPesos, formatoSuperficie } from '@/lib/formato'

export function SugerenciaCobrosAlta({ sugerencia, tarifas, onUsar }: {
  sugerencia: SugerenciaCobroOutput
  tarifas: TarifaCobroOutput[]
  onUsar: () => void
}) {
  return (
    <div className="flex flex-col items-start gap-2">
      <p className="font-semibold">
        {sugerencia.superficie_declarada_m2 ? `Cobro sugerido para ${formatoSuperficie(sugerencia.superficie_declarada_m2)} declarados` : 'Cobro sugerido sin superficie declarada'}
      </p>
      <p className="text-sd text-muted-foreground">
        {sugerencia.superficie_declarada_m2
          ? 'El excedente sobre la superficie que cubre el plano base se cobra por bloques. Una fracción cuenta como un bloque completo.'
          : 'El solicitante no sabe cuánto mide: se cobra solo el plano base. Si al medir el terreno sale más, el sistema propone el cobro de la diferencia.'}
      </p>
      <ul className="text-sd text-muted-foreground">
        {sugerencia.renglones.map((r) => (
          <li key={r.tarifa_id}>
            {tarifas.find((t) => t.tarifa_id === r.tarifa_id)?.concepto} × {r.cantidad} · {formatoPesos(r.importe)}
          </li>
        ))}
      </ul>
      <p className="text-sd font-semibold">Total sugerido {formatoPesos(sugerencia.total)}</p>
      <Button type="button" variant="outline" onClick={onUsar}>Usar sugerencia</Button>
    </div>
  )
}
