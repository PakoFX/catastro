import { createLink, useLocation } from '@tanstack/react-router'
import type { ComponentProps } from 'react'
import {
  BarChart3,
  BookOpenCheck,
  ClipboardList,
  Coins,
  FileSearch,
  Inbox,
  LayoutDashboard,
  ListRestart,
  type LucideIcon,
  Map,
  MapPinned,
  MessageCircleQuestion,
  ScrollText,
  Settings2,
  UserCheck,
  Users,
  Wallet,
  Webhook,
} from 'lucide-react'

import motivoCoatzacoalcos from '@/assets/motivo-coatzacoalcos.webp'
import { PERMISOS_LISTA_ORDENES } from '@/lib/roles'

// Cada sección aparece solo si el rol tiene su permiso (seguridad.rol_permiso). La API vuelve a exigirlo.
type Ruta =
  | '/personal'
  | '/personal/visor-catastral'
  | '/personal/bandeja'
  | '/personal/ordenes'
  | '/personal/identidades'
  | '/personal/consultas'
  | '/personal/valores'
  | '/personal/trabajos'
  | '/personal/webhooks'
  | '/personal/conciliacion'
  | '/personal/usuarios'
  | '/personal/tarifas'
  | '/personal/bitacora'
  | '/personal/estadisticas'

type Seccion = {
  titulo: string
  icono: LucideIcon
  /** Uno solo o cualquiera de una lista. */
  permiso?: string | readonly string[]
  ruta: Ruta
  search?: { estado: string; tipo?: string }
  /** Se omite si otra entrada visible ya lleva a la misma ruta (#816). */
  respaldo?: boolean
}

const SECCIONES: Seccion[] = [
  { titulo: 'Inicio', icono: LayoutDashboard, ruta: '/personal' },
  { titulo: 'Visor cartográfico', icono: Map, permiso: 'predio:ver:todos', ruta: '/personal/visor-catastral' },
  { titulo: 'Bandeja de trámites', icono: Inbox, permiso: 'tramite:ver:todos', ruta: '/personal/bandeja' },
  { titulo: 'Revisión de documentos', icono: FileSearch, permiso: 'documento:revisar:todos', ruta: '/personal/bandeja', search: { estado: 'en_revision' } },
  { titulo: 'Firma de cédulas', icono: BookOpenCheck, permiso: 'cedula:firmar:todos', ruta: '/personal/bandeja', search: { estado: 'por_autorizar', tipo: 'cedula' } },
  { titulo: 'Editor cartográfico', icono: MapPinned, permiso: 'predio:trazar:ot', ruta: '/personal/ordenes' },
  { titulo: 'Autorización de trazos', icono: MapPinned, permiso: 'movimiento:autorizar:todos', ruta: '/personal/ordenes', search: { estado: 'por_autorizar' } },
  // #816: quien solo puede leer la lista (el Administrador) también la encuentra; los mismos permisos que pide la ruta.
  { titulo: 'Órdenes de trabajo', icono: ClipboardList, permiso: PERMISOS_LISTA_ORDENES, ruta: '/personal/ordenes', respaldo: true },
  { titulo: 'Consultas de ciudadanos', icono: MessageCircleQuestion, permiso: 'tramite:ver:todos', ruta: '/personal/consultas' },
  { titulo: 'Identidades por validar', icono: UserCheck, permiso: 'identidad:validar:todos', ruta: '/personal/identidades' },
  { titulo: 'Proponer zonas y valores', icono: Coins, permiso: 'valor:proponer:todos', ruta: '/personal/valores' },
  { titulo: 'Autorizar zonas y valores', icono: Coins, permiso: 'valor:autorizar:todos', ruta: '/personal/valores' },
  { titulo: 'Pagos y conciliación', icono: Wallet, permiso: 'pago:conciliar:todos', ruta: '/personal/conciliacion' },
  { titulo: 'Estadísticas', icono: BarChart3, permiso: 'estadistica:ver:todos', ruta: '/personal/estadisticas' },
  { titulo: 'Usuarios y roles', icono: Users, permiso: 'usuario:administrar:todos', ruta: '/personal/usuarios' },
  { titulo: 'Catálogos y tarifas', icono: Settings2, permiso: 'catalogo:administrar:todos', ruta: '/personal/tarifas' },
  { titulo: 'Bitácora', icono: ScrollText, permiso: 'bitacora:leer:todos', ruta: '/personal/bitacora' },
  { titulo: 'Trabajos en cola', icono: ListRestart, permiso: 'trabajo:administrar:todos', ruta: '/personal/trabajos' },
  { titulo: 'Webhooks de Openpay', icono: Webhook, permiso: 'webhook:leer:todos', ruta: '/personal/webhooks' },
]

const item = 'flex shrink-0 items-center gap-3 rounded-lg px-3 py-2.5 text-b1'

const EnlaceSeccion = createLink(function Enlace({ actual, ...props }: ComponentProps<'a'> & { actual: boolean }) {
  return <a {...props} aria-current={actual ? 'page' : undefined} />
})

export function MenuPersonal({ permisos }: { permisos: string[] }) {
  const veBandeja = permisos.includes('tramite:ver:todos')
  const permitidas = SECCIONES.filter(({ permiso, ruta }) => (
    (!permiso || (typeof permiso === 'string' ? permisos.includes(permiso) : permiso.some((p) => permisos.includes(p))))
    && (ruta !== '/personal/bandeja' || veBandeja)
  ))
  const visibles = permitidas.filter((s) => !s.respaldo || !permitidas.some((o) => o !== s && !o.respaldo && o.ruta === s.ruta))
  const { pathname, search } = useLocation()
  const rutaActual = pathname.replace(/\/$/, '')
  const enRuta = visibles.filter((s) => (
    rutaActual === s.ruta || (s.ruta !== '/personal' && rutaActual.startsWith(`${s.ruta}/`))
  ))
  const activa = enRuta.find((s) => s.search && Object.entries(s.search).every(([campo, valor]) => (
    rutaActual === s.ruta && search[campo as keyof typeof search] === valor
  ))) ?? enRuta.find((s) => !s.search)

  return (
    <nav aria-label="Secciones" tabIndex={0} className="relative isolate min-w-0 overflow-x-auto border-b bg-brand-wine text-white focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-white lg:w-64 lg:shrink-0 lg:border-b-0 lg:border-r dark:border-sidebar-border dark:bg-sidebar dark:text-sidebar-foreground dark:focus-visible:outline-sidebar-ring">
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 -z-10 hidden overflow-hidden lg:block">
        <img src={motivoCoatzacoalcos} alt="" className="absolute -bottom-20 -left-16 size-80 max-w-none opacity-10" />
      </div>
      <ul className="flex w-max min-w-full gap-1 p-3 lg:w-full lg:flex-col">
        {visibles.map((s) => (
          <li key={s.titulo}>
            <EnlaceSeccion
              to={s.ruta}
              search={s.search}
              actual={activa === s}
              activeOptions={{ exact: s.ruta === '/personal', includeSearch: true }}
              className={`${item} font-semibold hover:bg-white/10 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-white aria-[current=page]:bg-white/20 dark:hover:bg-sidebar-accent dark:focus-visible:outline-sidebar-ring dark:aria-[current=page]:bg-sidebar-primary dark:aria-[current=page]:text-sidebar-primary-foreground`}
            >
              <s.icono className="size-5" aria-hidden />
              {s.titulo}
            </EnlaceSeccion>
          </li>
        ))}
      </ul>
    </nav>
  )
}
