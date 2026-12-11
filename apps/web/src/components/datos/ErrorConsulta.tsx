import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'

/** #650: lo que no existe (404) o no te toca (403) no cambia al repetir la consulta; reintentar no sirve. */
const DEFINITIVOS = [403, 404]

export function ErrorConsulta({ consulta }: {
  consulta: { error: unknown; isFetching: boolean; refetch: () => Promise<unknown> }
}) {
  const error = interpretarError(consulta.error)
  return (
    <div className="flex min-h-40 flex-col items-start justify-center gap-3 rounded-md border border-border bg-card p-4">
      <p role="alert" className="text-destructive">{error.message}</p>
      {!DEFINITIVOS.includes(error.status) && (
        <Button variant="outline" disabled={consulta.isFetching} onClick={() => void consulta.refetch()}>
          Reintentar
        </Button>
      )}
    </div>
  )
}
