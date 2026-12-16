import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { useRegresar } from '@/components/datos/EnlaceRegreso'
import { FormularioCompra } from '@/components/predios/FormularioCompra'
import { PaginaAccionPredio } from '@/components/predios/PaginaAccionPredio'
import { exigirSesion } from '@/lib/sesion-guardia'

// RF-MOV-11: el cambio de propietario va en su propia pantalla.
export const Route = createFileRoute('/_publico/mis-predios/cambio-propietario')({
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios']),
  head: () => ({ meta: [{ title: 'Cambio de propietario · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaCambioPropietario /></RequiereIdentidad>,
})

function PaginaCambioPropietario() {
  const navegar = Route.useNavigate()
  const regresar = useRegresar()
  return (
    <PaginaAccionPredio titulo="Cambio de propietario"
      descripcion="Si el predio está a nombre de otra persona y lo adquiriste por compra, donación, herencia o sentencia.">
      <FormularioCompra
        onCancelar={() => regresar(() => navegar({ to: '/mis-predios' }))}
        onSolicitado={(t) => {
          toast.success(`Trámite ${t.folio} recibido; ahora sube tus documentos`)
          navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
        }} />
    </PaginaAccionPredio>
  )
}
