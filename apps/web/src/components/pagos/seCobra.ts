import type { TarifaVigenteOutput } from '@/lib/api/modelos'

/**
 * Un trámite se cobra si su tipo tiene tarifa vigente (`GET /tarifas/vigentes`: la misma tabla con la que la API
 * arma la orden de pago). La baja y el cambio de zona no tienen.
 */
export function seCobra(tipo: string, tarifas: readonly Pick<TarifaVigenteOutput, 'tipo_tramite'>[]): boolean {
  // El predial se cobra por bimestre, no por tarifa.
  return tipo === 'predial' || tarifas.some((t) => t.tipo_tramite === tipo)
}
