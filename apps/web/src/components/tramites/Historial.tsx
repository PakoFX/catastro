import type { EventoTramiteOutput } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'
import { estadoTramite } from '@/lib/tramites'

/**
 * Línea de tiempo de estados del trámite, del más viejo al más nuevo, con quién hizo cada paso
 * (`quien`: el nombre para el personal; el rol, «Solicitante» o «Sistema» para los demás).
 */
export function Historial({ eventos }: { eventos: EventoTramiteOutput[] }) {
  return (
    <ol className="flex flex-col">
      {eventos.map((e, i) => (
        <li key={`${e.creado_en}-${i}`} className="relative flex gap-4 pb-5 last:pb-0">
          {i < eventos.length - 1 && <span aria-hidden className="absolute left-[7px] top-5 h-full w-0.5 bg-border" />}
          <span
            aria-hidden
            className="relative mt-1 size-4 shrink-0 rounded-full border-2 border-primary bg-background data-[ultimo=true]:bg-primary"
            data-ultimo={i === eventos.length - 1}
          />
          <div>
            <p className="text-b1 font-semibold">{estadoTramite(e.a).etiqueta}</p>
            <p className="text-sd text-muted-foreground">{formatoFecha(e.creado_en)}</p>
            {/* Siempre presente («—» sin dato) para que la línea del tiempo no brinque cuando llega. */}
            <p className="text-sd text-muted-foreground">{e.quien ? `por ${e.quien}` : '—'}</p>
            {e.motivo && <p className="mt-1 text-sd">{e.motivo}</p>}
          </div>
        </li>
      ))}
    </ol>
  )
}
