import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Panel } from '@/components/datos/Panel'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { DialogoNuevoRol } from '@/components/usuarios/DialogoNuevoRol'
import { DialogoPermisos } from '@/components/usuarios/DialogoPermisos'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { exigirPermiso } from '@/lib/sesion-guardia'
import {
  getListarPermisosQueryOptions,
  getListarRolesQueryKey,
  getListarRolesQueryOptions,
  useBorrarRol,
} from '@/lib/api/endpoints/administracion/administracion'

export const Route = createFileRoute('/personal/roles')({
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['usuario:administrar:todos']),
  head: () => ({ meta: [{ title: 'Roles y permisos · Backoffice Catastro' }] }),
  component: Roles,
})

function Roles() {
  const roles = useQuery(getListarRolesQueryOptions())
  const catalogo = useQuery(getListarPermisosQueryOptions())
  const qc = useQueryClient()
  const borrar = useBorrarRol()
  const refrescar = () => qc.invalidateQueries({ queryKey: getListarRolesQueryKey() })
  const nombreBase = (base: string) => roles.data?.data.elementos.find((r) => r.clave === base)?.nombre ?? base
  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina
        titulo="Roles y permisos"
        descripcion="Cada permiso es recurso:acción:alcance y aplica de inmediato. Un rol nuevo parte de uno del personal y hereda lo que ese rol ve. El administrador ve los trámites, pero no los pide, autoriza ni cobra (separación de funciones)."
      >
        {roles.data && <DialogoNuevoRol roles={roles.data.data.elementos} onCreado={(n) => (toast.success(`Rol ${n} creado`), refrescar())} />}
      </EncabezadoPagina>
      {roles.isError && <ErrorConsulta consulta={roles} />}
      <div className="grid gap-4 lg:grid-cols-2">
        {roles.isPending
          ? Array.from({ length: 4 }, (_, i) => <Skeleton key={i} className="h-48" />)
          : roles.data?.data.elementos.map((r) => (
              <Panel key={r.clave} titulo={`${r.nombre} · ${r.usuarios} ${r.usuarios === 1 ? 'usuario' : 'usuarios'}`}>
                {!r.sistema && (
                  <p className="-mt-2 text-sd text-muted-foreground">
                    Clave <span className="font-mono">{r.clave}</span> · basado en {nombreBase(r.base)}
                  </p>
                )}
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
                  <div className="mt-auto flex flex-wrap gap-3">
                    <DialogoPermisos
                      rol={r.clave}
                      base={r.base}
                      nombre={r.nombre}
                      actuales={r.permisos.map((p) => p.permiso)}
                      catalogo={catalogo.data.data.elementos}
                      onHecho={() => (toast.success(`Permisos de ${r.nombre} guardados`), refrescar())}
                    />
                    {!r.sistema && (
                      <DialogoMotivo
                        disparador={
                          <Button variant="outline" disabled={r.usuarios > 0} title={r.usuarios > 0 ? 'Cambia de rol a sus cuentas antes de borrarlo' : undefined}>
                            Borrar rol
                          </Button>
                        }
                        titulo={`Borrar el rol ${r.nombre}`}
                        descripcion="Se borra con sus permisos. Queda registrado en la bitácora."
                        confirmar="Borrar rol"
                        accion={() => borrar.mutateAsync({ clave: r.clave }).then(() => (toast.success(`Rol ${r.nombre} borrado`), refrescar()))}
                      />
                    )}
                  </div>
                )}
              </Panel>
            ))}
      </div>
      {/* Sin el catálogo de permisos no hay botones para editar los roles. */}
      {roles.data && catalogo.isError && <ErrorConsulta consulta={catalogo} />}
    </AnchoPagina>
  )
}
