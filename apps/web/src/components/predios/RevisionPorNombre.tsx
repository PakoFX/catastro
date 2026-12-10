import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'

import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import {
  getSolicitudesVinculacionQueryKey,
  usePedirVinculacionPorNombre,
  useSolicitudesVinculacion,
} from '@/lib/api/endpoints/predios/predios'
import type { SolicitudPorNombreOutput } from '@/lib/api/modelos'

/** Texto de la última solicitud de la cuenta, para el renglón de estado. */
function estadoDe(s: SolicitudPorNombreOutput | undefined) {
  if (!s) return ''
  const predio = s.termina_en ? `el predio que termina en ${s.termina_en}` : 'el predio'
  if (s.estado === 'pendiente') return `Un Gestor está revisando ${predio}.`
  if (s.estado === 'aprobada') return `El Gestor aprobó ${predio}: ya está en tus predios.`
  return `El Gestor rechazó ${predio}: ${s.motivo ?? 'sin motivo'}`
}

/**
 * RF-VIN-05 (EVE-8): si el predio está a tu nombre pero en el padrón tiene otra CURP o RFC, un Gestor lo decide.
 * Se pide con el folio que ya se escribió arriba. La sección mide siempre lo mismo: el diálogo no se mueve.
 */
export function RevisionPorNombre({ folio, abierto }: { folio: string; abierto: boolean }) {
  const queryClient = useQueryClient()
  const solicitudes = useSolicitudesVinculacion(undefined, { query: { enabled: abierto } })
  const pedir = usePedirVinculacionPorNombre()
  const [aviso, setAviso] = useState<{ texto: string; error: boolean } | null>(null)
  const listo = folio.trim().length >= 5

  async function enviar() {
    setAviso(null)
    try {
      const { data } = await pedir.mutateAsync({ data: { folio_recibo: folio.trim().toUpperCase() } })
      setAviso({ texto: estadoDe(data), error: false })
      await queryClient.invalidateQueries({ queryKey: getSolicitudesVinculacionQueryKey() })
    } catch (e) {
      const error = interpretarError(e)
      const texto =
        error.status === 429
          ? 'Demasiados intentos. Espera una hora.'
          : (error.campos.folio_recibo ?? error.detalle ?? error.message)
      setAviso({ texto, error: true })
    }
  }

  const ultima = solicitudes.data?.data[0]
  return (
    <section aria-labelledby="revision-por-nombre" className="flex h-36 flex-col gap-2 border-t pt-4">
      <h3 id="revision-por-nombre" className="text-sm font-semibold">
        ¿Está a tu nombre, pero con otra CURP o RFC?
      </h3>
      <p className="text-sm text-muted-foreground">Un Gestor lo revisa con el folio que escribiste. Verás el predio cuando lo apruebe.</p>
      <Button type="button" variant="outline" className="w-full" disabled={!listo || pedir.isPending} onClick={enviar}>
        {pedir.isPending ? 'Enviando…' : 'Pedir revisión al Gestor'}
      </Button>
      <p role={aviso?.error ? 'alert' : 'status'} className={`min-h-5 truncate text-xs ${aviso?.error ? 'text-destructive' : 'text-muted-foreground'}`}>
        {aviso?.texto ?? estadoDe(ultima)}
      </p>
    </section>
  )
}
