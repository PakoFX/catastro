import { useQuery } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { z } from 'zod'

import { AvisoUsuario, FiltroUsuario } from '@/components/bitacora/FiltroUsuario'
import { TablaCambios } from '@/components/bitacora/TablaCambios'
import { TablaSolicitudes } from '@/components/bitacora/TablaSolicitudes'
import { VerificarCadena } from '@/components/bitacora/VerificarCadena'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { getEntidadesBitacoraQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { exigirPermiso } from '@/lib/sesion-guardia'

const fecha = z.iso.date().optional().catch(undefined)

export const Route = createFileRoute('/personal/bitacora')({
  validateSearch: z.object({
    vista: z.enum(['cambios', 'solicitudes']).catch('cambios'),
    entidad: z.string().optional().catch(undefined),
    estado_http: z.enum(['404', '5xx']).optional().catch(undefined),
    metodo: z.enum(['GET', 'POST', 'PUT', 'DELETE']).optional().catch(undefined),
    desde: fecha,
    hasta: fecha,
    // MIG-7 (#240): la actividad de un usuario; se conserva al cambiar de pestaña.
    usuario: z.coerce.number().int().positive().optional().catch(undefined),
    pagina: z.coerce.number().int().min(1).catch(1),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['bitacora:leer:todos']),
  head: () => ({ meta: [{ title: 'Bitácora · Backoffice Catastro' }] }),
  component: Bitacora,
})

function Bitacora() {
  const b = Route.useSearch()
  const navegar = useNavigate({ from: Route.fullPath })
  const filtrar = (cambio: Partial<typeof b>) => navegar({ search: (s) => ({ ...s, ...cambio, pagina: 1 }) })
  const pagina = (p: number) => navegar({ search: (s) => ({ ...s, pagina: p }) })
  const entidades = useQuery({ ...getEntidadesBitacoraQueryOptions(), enabled: b.vista === 'cambios' })

  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Bitácora" descripcion="Quién cambió qué y cuándo, y cada solicitud que recibió la API. Los datos sensibles se muestran como [protegido]." />
      <Tabs value={b.vista} onValueChange={(v) => navegar({ search: { vista: v === 'solicitudes' ? 'solicitudes' : 'cambios', usuario: b.usuario, pagina: 1 } })}>
        <TabsList>
          <TabsTrigger value="cambios">Cambios en datos</TabsTrigger>
          <TabsTrigger value="solicitudes">Solicitudes HTTP</TabsTrigger>
        </TabsList>
      </Tabs>
      <BarraFiltros>
        {b.vista === 'cambios' ? (
          <FiltroOpciones
            id="f-entidad"
            etiqueta="Tabla"
            valor={b.entidad}
            opciones={(entidades.data?.data.elementos ?? []).map((e) => ({ valor: e, etiqueta: e }))}
            onCambiar={(entidad) => filtrar({ entidad })}
          />
        ) : (
          <>
            <FiltroOpciones
              id="f-metodo"
              etiqueta="Método"
              valor={b.metodo}
              opciones={['GET', 'POST', 'PUT', 'DELETE'].map((m) => ({ valor: m, etiqueta: m }))}
              onCambiar={(m) => filtrar({ metodo: m as typeof b.metodo })}
            />
            <FiltroOpciones
              id="f-http"
              etiqueta="Resultado"
              valor={b.estado_http}
              opciones={[{ valor: '404', etiqueta: 'No encontrado (404)' }, { valor: '5xx', etiqueta: 'Error del servidor (5xx)' }]}
              onCambiar={(e) => filtrar({ estado_http: e as typeof b.estado_http })}
            />
          </>
        )}
        <CampoFecha id="f-desde" etiqueta="Desde" valor={b.desde} onCambiar={(desde) => filtrar({ desde })} />
        <CampoFecha id="f-hasta" etiqueta="Hasta" valor={b.hasta} onCambiar={(hasta) => filtrar({ hasta })} />
        <FiltroUsuario onCambiar={(usuario) => filtrar({ usuario })} />
      </BarraFiltros>
      <AvisoUsuario usuario={b.usuario} onQuitar={() => filtrar({ usuario: undefined })} />
      {b.vista === 'cambios' && <VerificarCadena />}
      {b.vista === 'cambios' ? (
        <TablaCambios filtros={{ entidad: b.entidad, desde: b.desde, hasta: b.hasta, usuario: b.usuario, pagina: b.pagina }} onPagina={pagina} />
      ) : (
        <TablaSolicitudes filtros={{ metodo: b.metodo, estado_http: b.estado_http, desde: b.desde, hasta: b.hasta, usuario: b.usuario, pagina: b.pagina }} onPagina={pagina} />
      )}
    </AnchoPagina>
  )
}

function CampoFecha({ id, etiqueta, valor, onCambiar }: { id: string; etiqueta: string; valor?: string; onCambiar: (v?: string) => void }) {
  return (
    <div className="grid gap-1.5">
      <Label htmlFor={id}>{etiqueta}</Label>
      <Input id={id} type="date" value={valor ?? ''} onChange={(e) => onCambiar(e.target.value || undefined)} className="w-44" />
    </div>
  )
}
