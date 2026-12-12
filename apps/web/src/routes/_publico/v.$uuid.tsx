import { useQuery } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'

import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { FormularioVerificar, extraerCodigo } from '@/components/verificador/FormularioVerificar'
import { ALTO_RESULTADO, ResultadoVerificacion } from '@/components/verificador/ResultadoVerificacion'
import { interpretarError, textoError } from '@/lib/api/cliente'
import { getVerificarQueryOptions } from '@/lib/api/endpoints/verificador/verificador'
import { cn } from '@/lib/utils'

// RF-45: a esta ruta apunta el QR de cada documento firmado. Pública, sin sesión.
export const Route = createFileRoute('/_publico/v/$uuid')({
  head: () => ({ meta: [{ title: 'Verificar documento · Catastro Coatzacoalcos' }, { name: 'robots', content: 'noindex' }] }),
  component: Verificar,
})

function Verificar() {
  const codigo = extraerCodigo(Route.useParams().uuid)
  const consulta = useQuery({ ...getVerificarQueryOptions(codigo ?? ''), enabled: codigo !== null, retry: false })
  const error = consulta.isError ? interpretarError(consulta.error) : null
  const noExiste = codigo === null || error?.status === 404

  return (
    <div className="mx-auto flex max-w-2xl flex-col gap-6 px-4 py-8 sm:px-6">
      <h1 className="font-serif text-h1">Verificar documento</h1>
      {noExiste ? (
        <ResultadoVerificacion verificacion={null} />
      ) : error ? (
        <div className={cn('flex flex-col items-start justify-center gap-4 rounded-xl border bg-card p-5 shadow-sm', ALTO_RESULTADO)}>
          <p role="alert" className="text-destructive">{error.status === 429 ? textoError(error) : error.message}</p>
          <Button variant="outline" onClick={() => void consulta.refetch()}>Reintentar</Button>
        </div>
      ) : consulta.data ? (
        <ResultadoVerificacion verificacion={consulta.data.data} />
      ) : (
        <div role="status" aria-busy="true" aria-label="Verificando el documento">
          <Skeleton className={cn('w-full rounded-xl', ALTO_RESULTADO)} />
        </div>
      )}
      <FormularioVerificar etiqueta="Verificar otro documento" />
    </div>
  )
}
