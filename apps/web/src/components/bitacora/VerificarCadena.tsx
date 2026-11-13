import { useQuery } from '@tanstack/react-query'
import { ShieldAlert, ShieldCheck } from 'lucide-react'

import { Alert, AlertDescription, AlertTitle } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { getVerificarBitacoraQueryOptions } from '@/lib/api/endpoints/administracion/administracion'

const cifra = new Intl.NumberFormat('es-MX')

/** RF-ADM-02: recalcula la cadena de hashes a petición (recorre toda la bitácora). */
export function VerificarCadena() {
  const q = useQuery({ ...getVerificarBitacoraQueryOptions(), enabled: false, retry: false })
  const v = q.data?.data

  return (
    <div className="flex flex-col gap-3">
      <div>
        <Button variant="outline" onClick={() => q.refetch()} disabled={q.isFetching}>
          <ShieldCheck aria-hidden /> {q.isFetching ? 'Verificando…' : 'Verificar integridad'}
        </Button>
      </div>
      <div role="status" aria-live="polite">
        {q.isError && !q.isFetching ? (
          <Alert variant="destructive">
            <ShieldAlert aria-hidden />
            <AlertTitle>No se pudo verificar</AlertTitle>
            <AlertDescription>{interpretarError(q.error).message}</AlertDescription>
          </Alert>
        ) : v && !q.isFetching ? (
          v.integra ? (
            <Alert>
              <ShieldCheck aria-hidden />
              <AlertTitle>Bitácora íntegra</AlertTitle>
              <AlertDescription>Las {cifra.format(v.total)} entradas cuadran con su hash y su cadena.</AlertDescription>
            </Alert>
          ) : (
            <Alert variant="destructive">
              <ShieldAlert aria-hidden />
              <AlertTitle>La bitácora fue alterada</AlertTitle>
              <AlertDescription>
                {cifra.format(v.rotos)} de {cifra.format(v.total)} entradas no cuadran; la primera es la #{v.primer_roto}. Alguien la editó o borró por
                fuera del sistema.
              </AlertDescription>
            </Alert>
          )
        ) : null}
      </div>
    </div>
  )
}
