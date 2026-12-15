import { useQuery } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { z } from 'zod'

import { AccesosSospechosos } from '@/components/accesos/AccesosSospechosos'
import { TablaAccesos } from '@/components/accesos/TablaAccesos'
import { AvisoUsuario, FiltroUsuario } from '@/components/bitacora/FiltroUsuario'
import { TablaCambios } from '@/components/bitacora/TablaCambios'
import { TablaSolicitudes } from '@/components/bitacora/TablaSolicitudes'
import { VerificarCadena } from '@/components/bitacora/VerificarCadena'
import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { BarraFiltros, FiltroOpciones } from '@/components/datos/Filtro'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { getEntidadesBitacoraQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { nombreTabla } from '@/lib/bitacora'
import { exigirPermiso } from '@/lib/sesion-guardia'

const fecha = z.iso.date().optional().catch(undefined)

export const Route = createFileRoute('/personal/bitacora')({
  validateSearch: z.object({
    vista: z.enum(['cambios', 'solicitudes', 'accesos']).catch('cambios'),
    entidad: z.string().optional().catch(undefined),
    estado_http: z.enum(['404', '5xx']).optional().catch(undefined),
    metodo: z.enum(['GET', 'POST', 'PUT', 'DELETE']).optional().catch(undefined),
    // #768: intentos de inicio de sesión.
    exito: z.enum(['true', 'false']).optional().catch(undefined),
    ip: z.string().trim().min(1).max(45).optional().catch(undefined),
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
      <EncabezadoPagina
        titulo="Bitácora"
        descripcion="Quién cambió qué y cuándo, cada solicitud que recibió la API y cada intento de iniciar sesión. Los datos sensibles se muestran como [protegido]."
      />
      {/* La pestaña elegida envuelve sus filtros y su tabla: sin su panel, el aria-controls de la pestaña apunta a nada. */}
      <Tabs
        className="gap-6"
        value={b.vista}
        onValueChange={(v) => navegar({ search: { vista: v === 'solicitudes' || v === 'accesos' ? v : 'cambios', usuario: b.usuario, pagina: 1 } })}
      >
        <TabsList>
          <TabsTrigger value="cambios">Cambios en datos</TabsTrigger>
          <TabsTrigger value="solicitudes">Solicitudes HTTP</TabsTrigger>
          <TabsTrigger value="accesos">Accesos</TabsTrigger>
        </TabsList>
        <TabsContent value={b.vista} className="flex min-w-0 flex-col gap-4">
          {b.vista === 'accesos' && <AccesosSospechosos />}
          <BarraFiltros>
            {b.vista === 'cambios' ? (
              <FiltroOpciones
                id="f-entidad"
                etiqueta="Tabla"
                valor={b.entidad}
                opciones={(entidades.data?.data.elementos ?? []).map((e) => ({ valor: e, etiqueta: nombreTabla(e) })).sort((a, b) => a.etiqueta.localeCompare(b.etiqueta, 'es'))}
                onCambiar={(entidad) => filtrar({ entidad })}
              />
            ) : b.vista === 'accesos' ? (
              <>
                <FiltroOpciones
                  id="f-exito"
                  etiqueta="Resultado"
                  valor={b.exito}
                  opciones={[{ valor: 'false', etiqueta: 'Fallidos' }, { valor: 'true', etiqueta: 'Entró' }]}
                  onCambiar={(e) => filtrar({ exito: e as typeof b.exito })}
                />
                <CampoIp key={b.ip ?? ''} valor={b.ip} onCambiar={(ip) => filtrar({ ip })} />
              </>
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
            {b.usuario != null
              ? <AvisoUsuario usuario={b.usuario} onQuitar={() => filtrar({ usuario: undefined })} />
              : <FiltroUsuario onCambiar={(usuario) => filtrar({ usuario })} />}
          </BarraFiltros>
          {b.vista === 'cambios' && <VerificarCadena />}
          {b.vista === 'cambios' ? (
            <TablaCambios filtros={{ entidad: b.entidad, desde: b.desde, hasta: b.hasta, usuario: b.usuario, pagina: b.pagina }} onPagina={pagina} />
          ) : b.vista === 'accesos' ? (
            <TablaAccesos
              filtros={{ usuario: b.usuario, ip: b.ip, exito: b.exito === undefined ? undefined : b.exito === 'true', desde: b.desde, hasta: b.hasta, pagina: b.pagina }}
              onPagina={pagina}
            />
          ) : (
            <TablaSolicitudes filtros={{ metodo: b.metodo, estado_http: b.estado_http, desde: b.desde, hasta: b.hasta, usuario: b.usuario, pagina: b.pagina }} onPagina={pagina} />
          )}
        </TabsContent>
      </Tabs>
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

/** #768: IP exacta; se aplica al salir del campo o con Enter. */
function CampoIp({ valor, onCambiar }: { valor?: string; onCambiar: (v?: string) => void }) {
  const aplicar = (texto: string) => {
    const ip = texto.trim() || undefined
    if (ip !== valor) onCambiar(ip)
  }
  return (
    <div className="grid gap-1.5">
      <Label htmlFor="f-ip">IP</Label>
      <Input
        id="f-ip"
        defaultValue={valor ?? ''}
        placeholder="203.0.113.7"
        autoComplete="off"
        spellCheck={false}
        onBlur={(e) => aplicar(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') aplicar(e.currentTarget.value)
        }}
        className="w-44 font-mono"
      />
    </div>
  )
}
