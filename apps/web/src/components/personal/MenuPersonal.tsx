import { createLink, useLocation } from '@tanstack/react-router'
import type { ComponentProps } from 'react'
import {
  BarChart3,
  BookOpenCheck,
  Coins,
  FileSearch,
  Inbox,
  LayoutDashboard,
  ListRestart,
  Lock,
  type LucideIcon,
  Map,
  MapPinned,
  ScrollText,
  Settings2,
  UserCheck,
  Users,
  Wallet,
  Webhook,
} from 'lucide-react'

import motivoCoatzacoalcos from '@/assets/motivo-coatzacoalcos.webp'

// Cada sección aparece solo si el rol tiene su permiso (seguridad.rol_permiso). La API vuelve a exigirlo.
type Ruta =
  | '/personal'
  | '/personal/visor-catastral'
  | '/personal/bandeja'
  | '/personal/ordenes'
  | '/personal/identidades'
  | '/personal/valores'
  | '/personal/trabajos'
  | '/personal/webhooks'
  | '/personal/conciliacion'
  | '/personal/usuarios'
  | '/personal/tarifas'
  | '/personal/bitacora'
  | '/personal/estadisticas'

const SECCIONES: { titulo: string; icono: LucideIcon; permiso?: string; ruta?: Ruta; search?: { estado: string; tipo?: string } }[] = [
  { titulo: 'Inicio', icono: LayoutDashboard, ruta: '/personal' },
  { titulo: 'Visor cartográfico', icono: Map, permiso: 'predio:ver:todos', ruta: '/personal/visor-catastral' },
  { titulo: 'Bandeja de trámites', icono: Inbox, permiso: 'tramite:ver:todos', ruta: '/personal/bandeja' },
  { titulo: 'Revisión de documentos', icono: FileSearch, permiso: 'documento:revisar:todos', ruta: '/personal/bandeja', search: { estado: 'en_revision' } },
  { titulo: 'Firma de cédulas', icono: BookOpenCheck, permiso: 'cedula:firmar:todos', ruta: '/personal/bandeja', search: { estado: 'por_autorizar', tipo: 'cedula' } },
  { titulo: 'Editor cartográfico', icono: MapPinned, permiso: 'predio:trazar:ot', ruta: '/personal/ordenes' },
  { titulo: 'Autorización de trazos', icono: MapPinned, permiso: 'movimiento:autorizar:todos', ruta: '/personal/ordenes', search: { estado: 'por_autorizar' } },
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
  const puede = (s: (typeof SECCIONES)[number]) => !s.permiso || permisos.includes(s.permiso)
  // El administrador ve el mapa completo del backoffice; lo que no le toca (§4.2) aparece con candado.
  const verTodo = permisos.includes('usuario:administrar:todos')
  const visibles = SECCIONES.filter((s) => verTodo || puede(s))
  const { pathname, search } = useLocation()
  const rutaActual = pathname.replace(/\/$/, '')
  const enRuta = visibles.filter((s) => puede(s) && s.ruta && (
    rutaActual === s.ruta || (s.ruta !== '/personal' && rutaActual.startsWith(`${s.ruta}/`))
  ))
  const activa = enRuta.find((s) => s.search && Object.entries(s.search).every(([campo, valor]) => (
    rutaActual === s.ruta && search[campo as keyof typeof search] === valor
  ))) ?? enRuta.find((s) => !s.search)

  return (
    <nav aria-label="Secciones" tabIndex={0} className="relative isolate min-w-0 overflow-x-auto border-b bg-brand-wine text-white focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-white md:w-64 md:shrink-0 md:border-b-0 md:border-r dark:border-sidebar-border dark:bg-sidebar dark:text-sidebar-foreground dark:focus-visible:outline-sidebar-ring">
      <div aria-hidden="true" className="pointer-events-none absolute inset-0 -z-10 hidden overflow-hidden md:block">
        <img src={motivoCoatzacoalcos} alt="" className="absolute -bottom-20 -left-16 size-80 max-w-none opacity-10" />
      </div>
      <ul className="flex w-max min-w-full gap-1 p-3 md:w-full md:flex-col">
        {visibles.map((s) => {
          const { titulo, icono: Icono, ruta } = s
          return (
          <li key={titulo}>
            {!puede(s) ? (
              <span aria-disabled="true" className={`${item} cursor-not-allowed text-current/75`}>
                <Lock className="size-5" aria-hidden />
                {titulo}
                <span className="sr-only">(sin permiso para tu rol)</span>
              </span>
            ) : ruta ? (
              <EnlaceSeccion
                to={ruta}
                search={s.search}
                actual={activa === s}
                activeOptions={{ exact: ruta === '/personal', includeSearch: true }}
                className={`${item} font-semibold hover:bg-white/10 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-white aria-[current=page]:bg-white/20 dark:hover:bg-sidebar-accent dark:focus-visible:outline-sidebar-ring dark:aria-[current=page]:bg-sidebar-primary dark:aria-[current=page]:text-sidebar-primary-foreground`}
              >
                <Icono className="size-5" aria-hidden />
                {titulo}
              </EnlaceSeccion>
            ) : (
              // ponytail: secciones de fases siguientes; pasan a <Link> al crear su ruta.
              <span aria-disabled="true" className={`${item} cursor-not-allowed text-current/75`}>
                <Icono className="size-5" aria-hidden />
                {titulo}
                <span className="sr-only">(próximamente)</span>
              </span>
            )}
          </li>
          )
        })}
      </ul>
    </nav>
  )
}
