import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { Activity, AlertTriangle, Gauge, Inbox, ListRestart, UserPlus, Users } from 'lucide-react'

import { Barras, Columnas } from '@/components/datos/Barras'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { Indicador } from '@/components/datos/Indicador'
import { Panel } from '@/components/datos/Panel'
import { FechaPortada } from '@/components/inicio/Portada'
import { getResumenPanelQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { getResumenTrabajosQueryOptions } from '@/lib/api/endpoints/trabajos/trabajos'
import { NOMBRE_ROL } from '@/lib/sesion'

export const Route = createFileRoute('/personal/')({
  head: () => ({ meta: [{ title: 'Inicio · Backoffice Catastro' }] }),
  component: Inicio,
})

function Inicio() {
  const { sesion } = Route.useRouteContext()
  const nombre = sesion.nombre?.trim()
  const puede = (p: string) => sesion.permisos.includes(p)
  const panel = useQuery(getResumenPanelQueryOptions()).data?.data
  const cola = useQuery({ ...getResumenTrabajosQueryOptions(), enabled: puede('trabajo:administrar:todos') }).data?.data

  const usuarios = panel?.usuarios
  const porRol = Object.entries(
    (usuarios?.por_rol_estado ?? []).reduce<Record<string, number>>((a, f) => ({ ...a, [f.rol]: (a[f.rol] ?? 0) + f.total }), {}),
  )
    .map(([rol, valor]) => ({ etiqueta: NOMBRE_ROL[rol] ?? rol, valor }))
    .sort((a, b) => b.valor - a.valor)
  const totalUsuarios = porRol.reduce((s, r) => s + r.valor, 0)
  const bloqueados = (usuarios?.por_rol_estado ?? []).filter((f) => f.estado === 'bloqueado').reduce((s, f) => s + f.total, 0)
  const altas30 = (usuarios?.altas_30_dias ?? []).reduce((s, d) => s + d.total, 0)

  return (
    <div className="mx-auto flex max-w-6xl flex-col gap-8">
      <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,23rem)] lg:gap-8">
        <div className="self-start">
          <EncabezadoPagina titulo={nombre ? `Bienvenido, ${nombre}` : 'Bienvenido'} descripcion={`${NOMBRE_ROL[sesion.rol] ?? sesion.rol} · resumen de la operación`} />
        </div>
        <FechaPortada variante="fichas" />
      </div>

      <ul className="grid auto-rows-fr gap-4 sm:grid-cols-2 lg:grid-cols-4">
        {usuarios && (
          <>
            <li><Indicador titulo="Usuarios registrados" valor={totalUsuarios} icono={Users} /></li>
            <li><Indicador titulo="Altas en 30 días" valor={altas30} icono={UserPlus} /></li>
          </>
        )}
        {panel?.solicitudes_24h && (
          <>
            <li>
              <Indicador
                titulo="Solicitudes en 24 h"
                valor={panel.solicitudes_24h.total}
                icono={Activity}
                detalle={`${panel.solicitudes_24h.errores_5xx} con error del servidor`}
              />
            </li>
            <li>
              <Indicador titulo="Latencia p95" valor={panel.solicitudes_24h.p95_ms == null ? '—' : `${panel.solicitudes_24h.p95_ms} ms`} icono={Gauge} />
            </li>
          </>
        )}
        {cola && (
          <li>
            <Link to="/personal/trabajos" search={{ estado: 'fallido', pagina: 1 }} className="block h-full rounded-xl focus-visible:outline-2 focus-visible:outline-ring">
              <Indicador titulo="Trabajos fallidos" valor={cola.fallido} icono={ListRestart} detalle={`${cola.pendiente} pendientes`} />
            </Link>
          </li>
        )}
        {usuarios && bloqueados > 0 && (
          <li><Indicador titulo="Cuentas bloqueadas" valor={bloqueados} icono={AlertTriangle} /></li>
        )}
      </ul>

      {usuarios && (
        <div className="grid gap-6 lg:grid-cols-[2fr_1fr]">
          <Panel titulo="Altas de cuentas, últimos 30 días">
            <Columnas titulo="Altas de cuentas por día" datos={usuarios.altas_30_dias.map((d) => ({ fecha: d.fecha, valor: d.total }))} />
          </Panel>
          <Panel titulo="Usuarios por rol">
            <Barras titulo="Usuarios por rol" datos={porRol} />
          </Panel>
        </div>
      )}

      {panel?.bitacora_7_dias && (
        <Panel titulo="Cambios registrados en la bitácora, 7 días">
          {panel.bitacora_7_dias.length === 0 ? (
            <p className="text-muted-foreground">Sin cambios esta semana.</p>
          ) : (
            <Barras titulo="Eventos de bitácora por tabla" datos={panel.bitacora_7_dias.map((e) => ({ etiqueta: e.entidad, valor: e.total }))} />
          )}
        </Panel>
      )}

      {!usuarios && !panel?.solicitudes_24h && (
        <section className="flex flex-col items-center gap-3 rounded-xl border border-dashed bg-card px-6 py-16 text-center">
          <Inbox className="size-12 text-muted-foreground" aria-hidden />
          <h2 className="text-sh1">Todavía no hay trámites</h2>
          <p className="max-w-md text-muted-foreground">Cuando un ciudadano solicite una cédula o una constancia, aparecerá aquí para su revisión.</p>
        </section>
      )}
    </div>
  )
}
