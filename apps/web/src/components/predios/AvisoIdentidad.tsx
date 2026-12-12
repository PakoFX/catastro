import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { PERMISOS_MIS_PREDIOS, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'

const TEXTOS: Record<string, string> = {
  por_revisar: 'Tus documentos de identidad están en revisión: los revisa un Gestor y te avisamos por correo.',
  observada: 'Abre «Mi identidad», lee el motivo de la observación y reemplaza el archivo que te pidieron corregir.',
  rechazada: 'No pudimos validar tu identidad. Acude al Catastro con tu identificación oficial: ahí revisan tu caso y pueden validarte o pedirte otros documentos.',
}

/**
 * RF-CTA-13, RF-MOR-02: recuerda que la cuenta todavía no prueba quién es. La validación es un estado de la cuenta y
 * no un trámite (sin folio, plazo ni cobro): por eso no sale en la lista de «Mis trámites», sino este aviso (#687).
 */
export function AvisoIdentidad() {
  const sesion = useQuery(consultaSesion()).data?.data
  const aplica = !!sesion && !esPersonal(sesion.rol) && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS)
  const i = useQuery({ ...getMiIdentidadQueryOptions(), enabled: aplica }).data?.data
  if (!aplica) return null
  if (!i || i.probada) return null
  const sinEnviar =
    i.tipo_persona === 'moral'
      ? 'Para ver los predios de tu empresa e iniciar trámites, abre «Mi identidad» y sube el acta constitutiva, la identificación y el poder del representante y la constancia del RFC.'
      : 'Si ya tienes predios a tu nombre y no tienes el último recibo predial, abre «Mi identidad» y sube tu INE para que un Gestor revise tu identidad.'
  return (
    <p role="status" className="rounded-md border border-warning-fg/30 bg-warning-bg p-4 text-warning-fg">
      {TEXTOS[i.estado] ?? sinEnviar}{' '}
      <Link to="/identidad" className="font-semibold underline">
        Mi identidad
      </Link>
    </p>
  )
}
