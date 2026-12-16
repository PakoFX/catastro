import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { useRegresar } from '@/components/datos/EnlaceRegreso'
import { FormularioVincular } from '@/components/predios/FormularioVincular'
import { PaginaAccionPredio } from '@/components/predios/PaginaAccionPredio'
import { getMiIdentidadQueryKey, getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { getMisGeometriasQueryKey } from '@/lib/api/endpoints/mapa/mapa'
import { getMisPrediosQueryKey } from '@/lib/api/endpoints/predios/predios'
import type { MiPredioOutput } from '@/lib/api/modelos'
import { consultaSesion } from '@/lib/sesion'
import { exigirSesion } from '@/lib/sesion-guardia'

// RF-VIN-01/02: vincular va en su propia pantalla.
export const Route = createFileRoute('/_publico/mis-predios/vincular')({
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:vincular:propios']),
  head: () => ({ meta: [{ title: 'Vincular un predio · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaVincular /></RequiereIdentidad>,
})

function PaginaVincular() {
  const navegar = Route.useNavigate()
  const regresar = useRegresar()
  const queryClient = useQueryClient()
  const { sesion } = Route.useRouteContext()
  // #855: con la identidad probada, los predios del padrón a su nombre ya aparecen solos.
  const identidad = useQuery(getMiIdentidadQueryOptions()).data?.data

  async function vinculado(p: MiPredioOutput) {
    // Vincular puede probar la identidad: sin refrescarla, el aviso «valida tu identidad» se quedaba hasta recargar.
    const claves = [getMisPrediosQueryKey(), getMisGeometriasQueryKey(), getMiIdentidadQueryKey(), consultaSesion().queryKey]
    await Promise.all(claves.map((queryKey) => queryClient.invalidateQueries({ queryKey })))
    toast.success('Predio vinculado')
    navegar({ to: '/mis-predios', search: { predio: p.uuid } })
  }

  return (
    <PaginaAccionPredio titulo="Vincular un predio"
      descripcion={sesion.rol === 'MOR'
        ? 'Agrega a tu cuenta un predio de la empresa o de otra persona con el folio de su último recibo predial.'
        : 'Agrega a tu cuenta un predio a tu nombre con el folio de su último recibo predial.'}>
      <FormularioVincular identificadorPropio={sesion.rol === 'CIU' ? identidad?.datos?.curp || identidad?.datos?.rfc : undefined} ajenos={sesion.rol === 'MOR'}
        onVinculado={vinculado}
        onEnviada={() => navegar({ to: '/mis-predios' })}
        onCancelar={() => regresar(() => navegar({ to: '/mis-predios' }))} />
    </PaginaAccionPredio>
  )
}
