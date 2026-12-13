import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, Link } from '@tanstack/react-router'
import { useState, type ReactNode } from 'react'
import { toast } from 'sonner'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { PaginaError } from '@/components/errores/PaginaError'
import { Button } from '@/components/ui/button'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { UltimosAccesos } from '@/components/accesos/UltimosAccesos'
import { CorreosDeLaCuenta } from '@/components/usuarios/CorreosDeLaCuenta'
import { DialogoEditarUsuario } from '@/components/usuarios/DialogoEditarUsuario'
import {
  getDetalleUsuarioQueryOptions,
  getListarUsuariosQueryKey,
  useBloquear,
  useCerrarSesionesUsuario,
  useCambiarRol,
  useDarDeBaja,
  useDesbloquear,
  useEditarUsuario,
  useGenerarLlaveFirma,
  useReiniciarEfirma,
  useReactivarUsuario,
  useReiniciarTotp,
  useReenviarInvitacion,
} from '@/lib/api/endpoints/administracion/administracion'
import { formatoFecha } from '@/lib/formato'
import { idDeRuta } from '@/lib/parametros'
import { PERMISOS_MIS_PREDIOS, tieneAlgunPermiso } from '@/lib/roles'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { estadoUsuario, useOpcionesRol } from '@/lib/usuarios'

export const Route = createFileRoute('/personal/usuarios/$id')({
  params: { parse: (p) => ({ id: idDeRuta(p.id) }), stringify: (p) => ({ id: String(p.id) }) },
  // #648: el 404 de un id inválido va en el lugar de la pantalla, dentro del marco del personal.
  notFoundComponent: () => <PaginaError codigo="404" />,
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['usuario:administrar:todos']),
  head: () => ({ meta: [{ title: 'Usuario · Backoffice Catastro' }] }),
  component: DetalleUsuario,
})

function DetalleUsuario() {
  const { id } = Route.useParams()
  const { sesion } = Route.useRouteContext()
  const queryClient = useQueryClient()
  const detalle = useQuery(getDetalleUsuarioQueryOptions(id))
  const refrescar = () =>
    queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarUsuariosQueryKey()[0]) })
  const conAviso = (mensaje: string) => async () => {
    await refrescar()
    toast.success(mensaje)
  }
  const cambiarRol = useCambiarRol()
  const bloquear = useBloquear()
  const desbloquear = useDesbloquear()
  const editar = useEditarUsuario()
  const darDeBaja = useDarDeBaja()
  const reactivar = useReactivarUsuario()
  const reiniciarTotp = useReiniciarTotp()
  const reiniciarEfirma = useReiniciarEfirma()
  const generarLlave = useGenerarLlaveFirma()
  const cerrarSesiones = useCerrarSesionesUsuario()
  const reenviar = useReenviarInvitacion()
  const [rol, setRol] = useState<string>()
  const opcionesRol = useOpcionesRol()

  if (detalle.isPending) return <Skeleton className="mx-auto h-96 max-w-6xl" />
  if (detalle.isError) throw detalle.error
  const d = detalle.data.data
  const u = d.usuario
  // #869: el personal invitado que no ha elegido su contraseña no sale «Activo».
  const invitacion = u.estado === 'activo' && d.invitacion_vence ? { vence: d.invitacion_vence, vencida: new Date(d.invitacion_vence) <= new Date() } : null
  const estado = invitacion
    ? { etiqueta: invitacion.vencida ? 'Invitación vencida' : 'Invitación pendiente', tono: 'aviso' as const }
    : estadoUsuario(u.estado)
  const refrescarDetalle = (mensaje: string) => async () => {
    await queryClient.invalidateQueries({ queryKey: getDetalleUsuarioQueryOptions(id).queryKey })
    await conAviso(mensaje)()
  }

  return (
    <AnchoPagina tipo="detalle">
      <EnlaceRegreso to="/personal/usuarios" search={{ pagina: 1 }}>Usuarios</EnlaceRegreso>
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div className="flex flex-col gap-1">
          <h1 className="font-serif text-h1 font-normal">{u.nombre}</h1>
          <p className="text-muted-foreground">{u.correo}</p>
        </div>
        <div className="flex flex-wrap items-center gap-3">
          <Chip tono={estado.tono}>{estado.etiqueta}</Chip>
          {/* MIG-7 (#240) */}
          <Button asChild variant="outline">
            <Link to="/personal/bitacora" search={{ vista: 'cambios', usuario: u.id, pagina: 1 }}>
              Ver su actividad
            </Link>
          </Button>
          {/* #915: ciudadano o persona moral: sus predios y lo que pidió de cada uno. */}
          {tieneAlgunPermiso(d, PERMISOS_MIS_PREDIOS) && (
            <Button asChild variant="outline">
              <Link to="/personal/visor-catastral" search={{ usuario: u.id }}>
                Ver sus predios en el mapa
              </Link>
            </Button>
          )}
        </div>
      </div>

      <Panel titulo="Cuenta">
        <dl className="grid gap-x-8 gap-y-3 sm:grid-cols-2">
          <Dato t="Rol">{u.rol.nombre}</Dato>
          <Dato t="Segundo factor (TOTP)">{u.tiene_totp ? 'Activo' : 'Sin activar'}</Dato>
          <Dato t="e.firma">{u.tiene_efirma ? 'Registrada' : 'Sin registrar'}</Dato>
          {d.tiene_llave_firma != null && <Dato t="Llave de firma">{d.tiene_llave_firma ? 'Vigente' : 'Sin generar'}</Dato>}
          <Dato t="Correo verificado">{d.correo_verificado ? 'Sí' : 'No'}</Dato>
          {d.celular && <Dato t="Celular">{formatoCelular(d.celular)} · {d.celular_verificado ? 'verificado' : 'sin verificar'}</Dato>}
          {invitacion && (
            <Dato t="Invitación">
              {invitacion.vencida ? `Venció el ${formatoFecha(invitacion.vence)}` : `Pendiente: vence el ${formatoFecha(invitacion.vence)}`}
            </Dato>
          )}
          <Dato t="Último acceso">{formatoFecha(u.ultimo_acceso)}</Dato>
          <Dato t="Alta">{formatoFecha(u.creado_en)}</Dato>
          <Dato t="Sesiones activas">{d.sesiones_activas}</Dato>
          <Dato t="Intentos fallidos">
            {d.intentos_fallidos}
            {d.bloqueado_hasta && ` · bloqueo temporal hasta ${formatoFecha(d.bloqueado_hasta)}`}
          </Dato>
        </dl>
      </Panel>

      {d.eliminada_en ? (
        // #837: la eliminó su dueño; no se reactiva. Si quiere volver, se registra otra vez.
        <Panel titulo="Acciones">
          <p className="text-muted-foreground">
            Su dueño eliminó esta cuenta el {formatoFecha(d.eliminada_en)}. Conserva su historial, pero no se reactiva: si la persona quiere volver, se
            registra otra vez con sus datos.
          </p>
        </Panel>
      ) : u.estado === 'baja' ? (
        <Panel titulo="Acciones">
          <p className="text-muted-foreground">
            La cuenta está dada de baja: conserva su historial y no puede entrar ni cambiarse. Si la persona lo pide, puedes
            reactivarla con un motivo.
          </p>
          {/* #592 */}
          <div className="flex flex-wrap gap-3">
            <DialogoMotivo
              disparador={<Button>Reactivar cuenta</Button>}
              titulo="Reactivar la cuenta"
              descripcion="Podrá entrar de nuevo con su contraseña y le avisaremos por correo. Si era Gestor, sus casos no regresan: ya se repartieron. El motivo queda en la bitácora."
              confirmar="Reactivar"
              variante="default"
              minimo={5}
              accion={(motivo) => reactivar.mutateAsync({ id, data: { motivo } }).then(refrescarDetalle('Cuenta reactivada'))}
            />
          </div>
        </Panel>
      ) : (
        <Panel titulo="Acciones">
          <div className="flex flex-wrap items-end gap-3">
            <div className="grid gap-1.5">
              <span className="text-sd font-semibold" id="rol-nuevo">Cambiar rol</span>
              <Select value={rol ?? u.rol.clave} onValueChange={setRol}>
                <SelectTrigger aria-labelledby="rol-nuevo" className="w-52">
                  <SelectValue />
                </SelectTrigger>
                <SelectContent>
                  {opcionesRol.map((o) => (
                    <SelectItem key={o.valor} value={o.valor}>{o.etiqueta}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            </div>
            <DialogoMotivo
              disparador={<Button disabled={!rol || rol === u.rol.clave}>Aplicar rol</Button>}
              titulo={`Cambiar a ${opcionesRol.find((o) => o.valor === rol)?.etiqueta}`}
              descripcion="Se cerrarán todas sus sesiones y entrará con los permisos del rol nuevo."
              confirmar="Cambiar rol"
              variante="default"
              accion={() => cambiarRol.mutateAsync({ id, data: { rol: rol! } }).then(conAviso('Rol actualizado')).then(() => setRol(undefined))}
            />
          </div>
          <div className="flex flex-wrap gap-3 border-t pt-4">
            {invitacion && (
              <DialogoMotivo
                disparador={<Button variant="outline">Reenviar invitación</Button>}
                titulo="Reenviar la invitación"
                descripcion="Le llega un enlace nuevo, válido por 72 horas, para elegir su contraseña. El enlace anterior deja de servir. Queda en la bitácora."
                confirmar="Reenviar"
                variante="default"
                accion={() => reenviar.mutateAsync({ id }).then(refrescarDetalle('Invitación reenviada'))}
              />
            )}
            {u.estado === 'bloqueado' ? (
              <DialogoMotivo
                disparador={<Button variant="outline">Desbloquear</Button>}
                titulo="Desbloquear la cuenta"
                descripcion="Podrá iniciar sesión de nuevo; también se limpian los intentos fallidos."
                confirmar="Desbloquear"
                variante="default"
                accion={() => desbloquear.mutateAsync({ id }).then(conAviso('Cuenta desbloqueada'))}
              />
            ) : (
              <DialogoMotivo
                disparador={<Button variant="destructive">Bloquear cuenta</Button>}
                titulo="Bloquear la cuenta"
                descripcion="Se cierran sus sesiones y no podrá entrar hasta que alguien la desbloquee. El motivo queda en la bitácora."
                confirmar="Bloquear"
                minimo={5}
                accion={(motivo) => bloquear.mutateAsync({ id, data: { motivo } }).then(conAviso('Cuenta bloqueada'))}
              />
            )}
            {u.tiene_totp && (
              <DialogoMotivo
                disparador={<Button variant="outline">Reiniciar TOTP</Button>}
                titulo="Reiniciar el segundo factor (TOTP)"
                descripcion="Se cierran sus sesiones; la próxima vez que entre dará de alta su app autenticadora de nuevo."
                confirmar="Reiniciar"
                accion={() => reiniciarTotp.mutateAsync({ id }).then(conAviso('Segundo factor TOTP reiniciado'))}
              />
            )}
            {u.tiene_efirma && (
              <DialogoMotivo
                disparador={<Button variant="outline">Reiniciar e.firma</Button>}
                titulo="Reiniciar la e.firma"
                descripcion="Se elimina el certificado registrado y se cierran sus sesiones; la persona deberá confirmarla de nuevo al entrar."
                confirmar="Reiniciar"
                accion={() => reiniciarEfirma.mutateAsync({ id }).then(conAviso('e.firma reiniciada'))}
              />
            )}
            {/* #703: sin llave, el Director no puede firmar. */}
            {d.tiene_llave_firma === false && (
              <DialogoMotivo
                disparador={<Button variant="outline">Generar llave de firma</Button>}
                titulo="Generar la llave de firma"
                descripcion="Con ella el Director firma cédulas y constancias. Queda guardada en el servidor y vale 2 años."
                confirmar="Generar"
                variante="default"
                accion={() => generarLlave.mutateAsync({ id }).then(refrescarDetalle('Llave de firma generada'))}
              />
            )}
            {/* #769: sacarla de todos lados sin bloquearla */}
            {d.sesiones_activas > 0 && (
              <DialogoMotivo
                disparador={<Button variant="outline">Cerrar sesiones</Button>}
                titulo="Cerrar sus sesiones"
                descripcion="Sale de todos los dispositivos donde tenga la sesión abierta. La cuenta no se bloquea: puede volver a entrar. Queda en la bitácora."
                confirmar="Cerrar sesiones"
                accion={() => cerrarSesiones.mutateAsync({ id }).then(refrescarDetalle('Sesiones cerradas'))}
              />
            )}
          </div>
          {/* MIG-5 (#237) */}
          <div className="flex flex-wrap gap-3 border-t pt-4">
            <DialogoEditarUsuario
              disparador={<Button variant="outline">Editar datos</Button>}
              accion={(data) => editar.mutateAsync({ id, data }).then(refrescarDetalle('Datos actualizados'))}
            />
            <DialogoMotivo
              disparador={<Button variant="destructive">Dar de baja</Button>}
              titulo="Dar de baja la cuenta"
              descripcion="Se cierran sus sesiones y ya no podrá entrar; su historial se conserva y, si es Gestor, sus casos vuelven al reparto. Para algo temporal, mejor bloquéala: reactivarla pide un motivo y sus casos no regresan. El motivo queda en la bitácora."
              confirmar="Dar de baja"
              minimo={5}
              accion={(motivo) => darDeBaja.mutateAsync({ id, data: { motivo } }).then(refrescarDetalle('Cuenta dada de baja'))}
            />
          </div>
        </Panel>
      )}

      {sesion.permisos.includes('bitacora:leer:todos') && <UltimosAccesos id={id} />}

      <CorreosDeLaCuenta id={id} />

      <Panel titulo={`Permisos del rol (${d.permisos.length})`}>
        <ul className="flex flex-wrap gap-2">
          {d.permisos.map((p) => (
            <li key={p} className="rounded-sm bg-muted px-2 py-1 font-mono text-sd">{p}</li>
          ))}
        </ul>
      </Panel>
    </AnchoPagina>
  )
}

/** +529211234567 → 921 123 4567. */
function formatoCelular(celular: string) {
  const d = celular.replace(/^\+52/, '')
  return d.length === 10 ? `${d.slice(0, 3)} ${d.slice(3, 6)} ${d.slice(6)}` : celular
}

function Dato({ t, children }: { t: string; children: ReactNode }) {
  return (
    <div className="flex flex-col gap-0.5">
      <dt className="text-sd text-muted-foreground">{t}</dt>
      <dd>{children}</dd>
    </div>
  )
}
