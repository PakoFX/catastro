import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'

const TEXTOS: Record<string, string> = {
  por_revisar: 'Tus documentos de identidad están en revisión.',
  observada: 'Hay que corregir tus documentos de identidad.',
  rechazada: 'No pudimos validar tu identidad. Acude al Catastro.',
}

/** RF-CTA-13, RF-MOR-02: recuerda que la cuenta todavía no prueba quién es. */
export function AvisoIdentidad() {
  const i = useQuery(getMiIdentidadQueryOptions()).data?.data
  if (!i || i.probada) return null
  const sinEnviar =
    i.tipo_persona === 'moral'
      ? 'Falta validar a tu empresa: hasta entonces no puedes ver predios ni iniciar trámites.'
      : 'Si tienes predios en el padrón, vincula uno con su recibo o valida tu identidad para verlos.'
  return (
    <p role="status" className="rounded-md border border-warning-fg/30 bg-warning-bg p-4 text-warning-fg">
      {TEXTOS[i.estado] ?? sinEnviar}{' '}
      <Link to="/identidad" className="font-semibold underline">
        Mi identidad
      </Link>
    </p>
  )
}
