import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import {
  getListarReactivacionesQueryKey,
  getListarReactivacionesQueryOptions,
  getListarUsuariosQueryKey,
  useDecidirReactivacion,
} from '@/lib/api/endpoints/administracion/administracion'
import { formatoFecha } from '@/lib/formato'

/**
 * #592: personas con la cuenta dada de baja que pidieron que se la reactiven. El Administrador aprueba (la cuenta vuelve
 * a entrar) o rechaza, con motivo; a la persona le llega la decisión por correo. Sin solicitudes no se muestra nada.
 */
export function SolicitudesReactivacion() {
  const queryClient = useQueryClient()
  const lista = useQuery(getListarReactivacionesQueryOptions())
  const decidir = useDecidirReactivacion()
  const solicitudes = lista.data?.data.elementos ?? []
  if (solicitudes.length === 0) return null

  const decidida = (mensaje: string) => async () => {
    await queryClient.invalidateQueries({ queryKey: getListarReactivacionesQueryKey() })
    await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarUsuariosQueryKey()[0]) })
    toast.success(mensaje)
  }

  return (
    <Panel titulo={`Solicitudes de reactivación (${solicitudes.length})`}>
      <ul className="flex flex-col divide-y">
        {solicitudes.map((s) => (
          <li key={s.id} className="flex flex-col gap-3 py-4 first:pt-0 last:pb-0 md:flex-row md:items-start md:justify-between">
            <div className="flex min-w-0 flex-col gap-1">
              <Link
                to="/personal/usuarios/$id"
                params={{ id: s.usuario }}
                className="font-semibold text-primary underline-offset-4 hover:underline"
              >
                {s.nombre}
              </Link>
              <p className="text-sd text-muted-foreground">
                {s.correo} · {s.rol} · pedida el {formatoFecha(s.pedida_en)}
              </p>
              <blockquote className="border-l-2 pl-3 text-sd">{s.motivo}</blockquote>
            </div>
            <div className="flex shrink-0 flex-wrap gap-2">
              <DialogoMotivo
                disparador={<Button>Reactivar</Button>}
                titulo={`Reactivar la cuenta de ${s.nombre}`}
                descripcion="Podrá entrar de nuevo con su contraseña y le avisaremos por correo. El motivo le llega a la persona y queda en la bitácora."
                confirmar="Reactivar"
                variante="default"
                minimo={5}
                accion={(motivo) => decidir.mutateAsync({ id: s.id, data: { aprobar: true, motivo } }).then(decidida('Cuenta reactivada'))}
              />
              <DialogoMotivo
                disparador={<Button variant="outline">Rechazar</Button>}
                titulo={`Rechazar la solicitud de ${s.nombre}`}
                descripcion="La cuenta sigue dada de baja. El motivo le llega a la persona por correo y queda en la bitácora."
                confirmar="Rechazar"
                minimo={5}
                accion={(motivo) => decidir.mutateAsync({ id: s.id, data: { aprobar: false, motivo } }).then(decidida('Solicitud rechazada'))}
              />
            </div>
          </li>
        ))}
      </ul>
    </Panel>
  )
}
