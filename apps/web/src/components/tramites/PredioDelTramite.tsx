import { formatoClave } from '@/lib/formato'

/** #1116: por qué quien pidió el trámite ya no ve su predio (la API lo manda en `predio_situacion`). */
export const SITUACION_PREDIO: Record<string, string> = {
  desvinculado: 'Ya no está vinculado a tu cuenta',
  baja: 'Predio dado de baja',
  transferido: 'Transferido a otro propietario',
}

/**
 * #1116: el predio de un trámite en Mis trámites. Si ya no es suyo, la clave y la dirección son las guardadas en el
 * trámite y debajo va, en gris, por qué ya no lo ve; sin ningún dato, «Predio no disponible» en vez de «—».
 */
export function PredioDelTramite({ tramite: t }: { tramite: { direccion?: string | null; clave?: string | null; predio_situacion?: string | null } }) {
  const situacion = t.predio_situacion ? (SITUACION_PREDIO[t.predio_situacion] ?? null) : null
  if (!t.direccion && !t.clave) {
    return (
      <>
        <span className="block text-muted-foreground">Predio no disponible</span>
        {situacion && <span className="block text-sd text-muted-foreground">{situacion}</span>}
      </>
    )
  }
  return (
    <>
      <span className="block">{t.direccion ?? '—'}</span>
      <span className="font-mono text-sd text-muted-foreground">{formatoClave(t.clave)}</span>
      {situacion && <span className="block text-sd text-muted-foreground">{situacion}</span>}
    </>
  )
}
