import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute, useNavigate } from '@tanstack/react-router'
import { ShieldCheck } from 'lucide-react'
import { toast } from 'sonner'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { BarraFiltros, FiltroOpciones, FiltroTexto } from '@/components/datos/Filtro'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { DialogoAltaPersonal } from '@/components/usuarios/DialogoAltaPersonal'
import { SolicitudesBaja } from '@/components/usuarios/SolicitudesBaja'
import { SolicitudesReactivacion } from '@/components/usuarios/SolicitudesReactivacion'
import { interpretarError } from '@/lib/api/cliente'
import { getListarUsuariosQueryKey, getListarUsuariosQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { formatoFecha } from '@/lib/formato'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { OPCIONES_ESTADO, estadoUsuario, useOpcionesRol } from '@/lib/usuarios'

const POR_PAGINA = 20

export const Route = createFileRoute('/personal/usuarios/')({
  validateSearch: z.object({
    q: z.string().optional().catch(undefined),
    rol: z.string().optional().catch(undefined),
    estado: z.string().optional().catch(undefined),
    pagina: z.coerce.number().int().min(1).catch(1),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['usuario:administrar:todos']),
  head: () => ({ meta: [{ title: 'Usuarios · Backoffice Catastro' }] }),
  component: Usuarios,
})

function Usuarios() {
  const busqueda = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const queryClient = useQueryClient()
  const opcionesRol = useOpcionesRol()
  const filtrar = (cambio: Partial<typeof busqueda>) => navegar({ search: (s) => ({ ...s, ...cambio, pagina: 1 }) })
  const lista = useQuery(
    getListarUsuariosQueryOptions({ ...busqueda, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }),
  )
  const datos = lista.data?.data

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Usuarios" descripcion="Cuentas de ciudadanos, notarías y personal del Ayuntamiento.">
        <Button asChild variant="outline">
          <Link to="/personal/roles">Roles y permisos</Link>
        </Button>
        <DialogoAltaPersonal
          onCreada={async (id, correo) => {
            await queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith(getListarUsuariosQueryKey()[0]) })
            toast.success(`Cuenta creada; enviamos la invitación a ${correo}`)
            navegar({ to: '/personal/usuarios/$id', params: { id } })
          }}
        />
      </EncabezadoPagina>

      <SolicitudesBaja />
      <SolicitudesReactivacion />

      <BarraFiltros>
        <FiltroTexto etiqueta="Buscar por nombre o correo" valor={busqueda.q} onCambiar={(q) => filtrar({ q })} placeholder="Ana Pérez, ana@correo.mx" />
        <FiltroOpciones id="f-rol" etiqueta="Rol" valor={busqueda.rol} opciones={opcionesRol} onCambiar={(rol) => filtrar({ rol })} />
        <FiltroOpciones id="f-estado" etiqueta="Estado" valor={busqueda.estado} opciones={OPCIONES_ESTADO} onCambiar={(estado) => filtrar({ estado })} />
      </BarraFiltros>

      <MarcoTabla>
        <Table aria-label="Usuarios">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Nombre</TableHead>
              <TableHead>Correo</TableHead>
              <TableHead>Rol</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Último acceso</TableHead>
              <TableHead>Alta</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={6} />
            ) : lista.isError ? (
              <FilaMensaje columnas={6} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={6}>Ningún usuario coincide con los filtros.</FilaMensaje>
            ) : (
              datos?.elementos.map((u) => {
                const estado = estadoUsuario(u.estado)
                return (
                  <TableRow key={u.id}>
                    <TableCell>
                      <Link
                        to="/personal/usuarios/$id"
                        params={{ id: u.id }}
                        className="font-semibold text-primary underline-offset-4 hover:underline"
                      >
                        {u.nombre}
                      </Link>
                    </TableCell>
                    <TableCell>{u.correo}</TableCell>
                    <TableCell>
                      <span className="inline-flex items-center gap-1.5">
                        {u.rol.nombre}
                        {u.tiene_totp && <ShieldCheck className="size-4 text-primary" aria-label="con segundo factor" />}
                      </span>
                    </TableCell>
                    <TableCell>
                      <Chip tono={estado.tono} tamano="chico">
                        {estado.etiqueta}
                      </Chip>
                    </TableCell>
                    <TableCell>{formatoFecha(u.ultimo_acceso)}</TableCell>
                    <TableCell>{formatoFecha(u.creado_en)}</TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
        <Paginacion
          pagina={busqueda.pagina}
          porPagina={POR_PAGINA}
          total={datos?.total ?? 0}
          nombre="usuarios"
          onCambiar={(pagina) => navegar({ search: (s) => ({ ...s, pagina }) })}
        />
      </MarcoTabla>
    </AnchoPagina>
  )
}
