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
      <p className="font-semibold">Cobro sugerido para {formatoSuperficie(sugerencia.superficie_declarada_m2)} declarados</p>
      <p className="text-sd text-muted-foreground">
        El excedente sobre la superficie que cubre el plano base se cobra por bloques. Una fracción cuenta como un bloque completo.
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
