import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'

export function ErrorConsulta({ consulta }: {
  consulta: { error: unknown; isFetching: boolean; refetch: () => Promise<unknown> }
}) {
  return (
    <div className="flex min-h-40 flex-col items-start justify-center gap-3 rounded-md border border-border bg-card p-4">
      <p role="alert" className="text-destructive">{interpretarError(consulta.error).message}</p>
      <Button variant="outline" disabled={consulta.isFetching} onClick={() => void consulta.refetch()}>
        Reintentar
      </Button>
    </div>
  )
}
