import { getSesionActualQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'

/** Sesión actual desde la cookie. Un 401 no se reintenta: simplemente no hay sesión. */
export const consultaSesion = () =>
  getSesionActualQueryOptions({ query: { retry: false, staleTime: 60_000 } })

/** Mismo criterio que `Rol::es_personal` en catastro-core (vive en roles.ts, sin dependencias del API). */
export { esPersonal } from './roles'

export const NOMBRE_ROL: Record<string, string> = {
  CIU: 'Ciudadano',
  MOR: 'Persona moral o notaría',
  GES: 'Gestor de casos',
  AUT: 'Autorizador',
  DIR: 'Dirección',
  CAJ: 'Caja',
  ADM: 'Administración',
}
