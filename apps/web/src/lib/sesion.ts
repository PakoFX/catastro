import { getSesionActualQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'

/** Sesión actual desde la cookie. Un 401 no se reintenta: simplemente no hay sesión. */
export const consultaSesion = () =>
  getSesionActualQueryOptions({ query: { retry: false, staleTime: 60_000 } })

/** Mismo criterio que `Rol::es_personal` en catastro-core (vive en roles.ts, sin dependencias del API). */
export { esPersonal } from './roles'

export const NOMBRE_ROL: Record<string, string> = {
  CIU: 'Ciudadano',
  NOT: 'Notaría',
  VEN: 'Ventanilla',
  EDI: 'Editor',
  DIR: 'Dirección',
  CAJ: 'Caja',
  ANA: 'Analista',
  ADM: 'Administración',
}
