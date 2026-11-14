import { useQuery } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'

import { Skeleton } from '@/components/ui/skeleton'
import { FormularioVerificar, extraerCodigo } from '@/components/verificador/FormularioVerificar'
import { ALTO_RESULTADO, ResultadoVerificacion } from '@/components/verificador/ResultadoVerificacion'
import { interpretarError } from '@/lib/api/cliente'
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
  const noExiste = codigo === null || (consulta.isError && interpretarError(consulta.error).status === 404)

  return (
    <div className="mx-auto flex max-w-2xl flex-col gap-6 px-4 py-8 sm:px-6">
      <h1 className="font-serif text-h1">Verificar documento</h1>
      {noExiste ? (
        <ResultadoVerificacion verificacion={null} />
      ) : consulta.isError ? (
        <p role="alert" className={cn('flex items-center rounded-xl border p-5 text-destructive', ALTO_RESULTADO)}>
          {interpretarError(consulta.error).message}
        </p>
      ) : consulta.data ? (
        <ResultadoVerificacion verificacion={consulta.data.data} />
      ) : (
        <Skeleton className={cn('w-full', ALTO_RESULTADO)} />
      )}
      <FormularioVerificar />
    </div>
  )
}
