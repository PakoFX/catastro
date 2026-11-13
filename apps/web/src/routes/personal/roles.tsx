import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'

import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { Panel } from '@/components/datos/Panel'
import { DialogoPermisos } from '@/components/usuarios/DialogoPermisos'
import { Skeleton } from '@/components/ui/skeleton'
import { getListarPermisosQueryOptions, getListarRolesQueryKey, getListarRolesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'

export const Route = createFileRoute('/personal/roles')({
  head: () => ({ meta: [{ title: 'Roles y permisos · Backoffice Catastro' }] }),
  component: Roles,
})

function Roles() {
  const roles = useQuery(getListarRolesQueryOptions())
  const catalogo = useQuery(getListarPermisosQueryOptions())
  const qc = useQueryClient()
  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-6">
      <EncabezadoPagina
        titulo="Roles y permisos"
        descripcion="Cada permiso es recurso:acción:alcance y aplica de inmediato. El administrador no recibe permisos de trámites (separación de funciones)."
      />
      <div className="grid gap-4 lg:grid-cols-2">
        {roles.isPending
          ? Array.from({ length: 4 }, (_, i) => <Skeleton key={i} className="h-48" />)
          : roles.data?.data.elementos.map((r) => (
              <Panel key={r.clave} titulo={`${r.nombre} · ${r.usuarios} ${r.usuarios === 1 ? 'usuario' : 'usuarios'}`}>
                {r.descripcion && <p className="-mt-2 text-muted-foreground">{r.descripcion}</p>}
                <ul className="flex flex-col gap-2">
                  {r.permisos.map((p) => (
                    <li key={p.permiso} className="flex flex-col">
                      <code className="font-mono text-sd text-primary">{p.permiso}</code>
                      <span className="text-sd text-muted-foreground">{p.descripcion}</span>
                    </li>
                  ))}
                </ul>
                {catalogo.data && (
                  <div className="mt-auto">
                    <DialogoPermisos
                      rol={r.clave}
                      nombre={r.nombre}
                      actuales={r.permisos.map((p) => p.permiso)}
                      catalogo={catalogo.data.data.elementos}
                      onHecho={() => (toast.success(`Permisos de ${r.nombre} guardados`), qc.invalidateQueries({ queryKey: getListarRolesQueryKey() }))}
                    />
                  </div>
                )}
              </Panel>
            ))}
      </div>
    </div>
  )
}
