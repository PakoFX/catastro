import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import { useRegresar } from '@/components/datos/EnlaceRegreso'
import { FormularioAlta } from '@/components/predios/FormularioAlta'
import { PaginaAccionPredio } from '@/components/predios/PaginaAccionPredio'
import { exigirSesion } from '@/lib/sesion-guardia'

// RF-MOV-01: el alta va en su propia pantalla; en el teléfono el diálogo dejaba poco lugar al mapa y al domicilio.
export const Route = createFileRoute('/_publico/mis-predios/alta')({
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios']),
  head: () => ({ meta: [{ title: 'Dar de alta un predio · Catastro Coatzacoalcos' }] }),
  component: () => <RequiereIdentidad><PaginaAlta /></RequiereIdentidad>,
})

function PaginaAlta() {
  const navegar = Route.useNavigate()
  const regresar = useRegresar()
  return (
    <PaginaAccionPredio titulo="Dar de alta un predio"
      descripcion="Para predios que aún no están en el padrón. Un Gestor revisará tus documentos y trazará el predio.">
      <FormularioAlta
        onCancelar={() => regresar(() => navegar({ to: '/mis-predios' }))}
        onSolicitado={(t) => {
          toast.success(`Trámite ${t.folio} recibido; ahora sube tus documentos`)
          navegar({ to: '/mis-tramites/$folio', params: { folio: t.folio } })
        }} />
    </PaginaAccionPredio>
  )
}
