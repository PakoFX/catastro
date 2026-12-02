import { toast } from 'sonner'
import { useQuery, useQueryClient } from '@tanstack/react-query'

import { DialogoFormulario } from '@/components/datos/DialogoFormulario'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { getCasoTramiteQueryKey, getCasoTramiteQueryOptions, useAceptarConstancia, useEnviarCodigoAceptacion } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** RF-TRA-12: la constancia se acepta con el código que llega al correo. */
export function AceptarConstancia({ folio, onAceptada }: { folio: string; onAceptada: (t: DetalleTramiteOutput) => Promise<void> }) {
  const queryClient = useQueryClient()
  const caso = useQuery(getCasoTramiteQueryOptions(folio)).data?.data
  const enviar = useEnviarCodigoAceptacion()
  const aceptar = useAceptarConstancia()
  if (!caso?.falta_aceptar) return null
  return (
    <Panel titulo="Acepta tu solicitud">
      <p>Te mandamos un código de 6 dígitos a tu correo. Sin aceptarla no se revisa.</p>
      <div className="flex flex-wrap gap-3">
        <Button
          variant="outline"
          disabled={enviar.isPending}
          onClick={() =>
            void enviar.mutateAsync({ folio }).then(
              () => toast.success('Código enviado'),
              (e) => toast.error(interpretarError(e).message),
            )
          }
        >
          Enviar código
        </Button>
        <DialogoFormulario
          disparador={<Button>Ya tengo el código</Button>}
          titulo="Aceptar la solicitud"
          descripcion="Al aceptar confirmas que pides la constancia de no adeudo."
          confirmar="Aceptar"
          campos={[{ nombre: 'codigo', etiqueta: 'Código', minimo: 6 }]}
          accion={async (v) => {
            const r = await aceptar.mutateAsync({ folio, data: { codigo: v.codigo! } })
            await queryClient.invalidateQueries({ queryKey: getCasoTramiteQueryKey(folio) })
            await onAceptada(r.data)
            toast.success('Solicitud aceptada')
          }}
        />
      </div>
    </Panel>
  )
}
