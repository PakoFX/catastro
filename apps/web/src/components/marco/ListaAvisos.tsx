import { Check, CheckCheck, Mail } from 'lucide-react'
import { useEffect, useId, type ReactNode } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { useMarcarAvisos } from '@/lib/avisos'
import { cn } from '@/lib/utils'

/**
 * Un aviso de la campana. `folio` permite marcarlo leído o no leído sin abrirlo; sin él (consultas, solicitudes para
 * soltar) es un pendiente que se atiende, no un aviso que se lee, y siempre va en «Sin leer».
 */
export type Aviso = { clave: string; enlace: ReactNode; leido?: boolean; folio?: string }

/** #1117: lo que ya leyó sigue a la mano, pero sin llamar la atención. */
const atenuado = 'opacity-70 [&_.font-semibold]:font-normal'

/** #1117: los avisos de la campana en dos grupos, «Sin leer» arriba y «Leídas» abajo, cada uno en el orden recibido. */
export function ListaAvisos({ avisos }: { avisos: Aviso[] }) {
  const id = useId()
  const { marcar, ocupado, fallo } = useMarcarAvisos()
  const sinLeer = avisos.filter((a) => !a.leido)
  const leidas = avisos.filter((a) => a.leido)

  const fila = (a: Aviso) => (
    <li key={a.clave} className="flex items-start gap-1">
      <div className={cn('min-w-0 flex-1', a.leido && atenuado)}>{a.enlace}</div>
      {a.folio && (
        <Button type="button" variant="ghost" size="icon" className="mt-2 shrink-0" disabled={ocupado}
          aria-label={`Marcar ${a.folio} como ${a.leido ? 'no leída' : 'leída'}`} title={a.leido ? 'Marcar como no leída' : 'Marcar como leída'}
          onClick={() => marcar(a.folio!, !a.leido)}>
          {a.leido ? <Mail aria-hidden /> : <Check aria-hidden />}
        </Button>
      )}
    </li>
  )
  const grupo = (titulo: string, lista: Aviso[], sufijo: string) => lista.length > 0 && (
    <section aria-labelledby={`${id}-${sufijo}`} className="grid gap-1">
      <h3 id={`${id}-${sufijo}`} className="text-sd font-semibold text-muted-foreground">{titulo} ({lista.length})</h3>
      <ul className="divide-y divide-border">{lista.map(fila)}</ul>
    </section>
  )

  return (
    <>
      {fallo && <p role="alert" className="text-sd text-destructive">No se pudo marcar. Intenta otra vez.</p>}
      {grupo('Sin leer', sinLeer, 'sin-leer')}
      {grupo('Leídas', leidas, 'leidas')}
    </>
  )
}

/** Los folios de los avisos sin leer que se pueden marcar. */
export const foliosSinLeer = (avisos: Aviso[]) => [...new Set(avisos.flatMap((a) => (!a.leido && a.folio ? [a.folio] : [])))]

/** Kat: «Marcar todas como leídas» es solo la doble palomita, en la esquina de arriba junto a «Cerrar». */
export function MarcarTodas({ folios }: { folios: string[] }) {
  const { todas, ocupado, fallo } = useMarcarAvisos()
  useEffect(() => { if (fallo) toast.error('No se pudieron marcar. Intenta otra vez.') }, [fallo])
  if (folios.length === 0) return null
  return (
    <Button type="button" variant="ghost" size="icon" className="size-11 rounded-lg" disabled={ocupado}
      aria-label="Marcar todas como leídas" title="Marcar todas como leídas" onClick={() => todas(folios)}>
      <CheckCheck className="size-5" aria-hidden />
    </Button>
  )
}
