import { Link } from '@tanstack/react-router'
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

export function MenuPersonal({ permisos }: { permisos: string[] }) {
  const puede = (s: (typeof SECCIONES)[number]) => !s.permiso || permisos.includes(s.permiso)
  // El administrador ve el mapa completo del backoffice; lo que no le toca (§4.2) aparece con candado.
  const verTodo = permisos.includes('usuario:administrar:todos')
  const visibles = SECCIONES.filter((s) => verTodo || puede(s))
  return (
    <nav aria-label="Secciones" className="border-b bg-card md:w-64 md:border-b-0 md:border-r">
      <ul className="flex gap-1 overflow-x-auto p-3 md:flex-col">
        {visibles.map((s) => {
          const { titulo, icono: Icono, ruta } = s
          return (
          <li key={titulo}>
            {!puede(s) ? (
              <span aria-disabled="true" className={`${item} cursor-not-allowed text-muted-foreground/70`}>
                <Lock className="size-5" aria-hidden />
                {titulo}
                <span className="sr-only">(sin permiso para tu rol)</span>
              </span>
            ) : ruta ? (
              <Link
                to={ruta}
                search={s.search}
                activeOptions={{ exact: ruta === '/personal' }}
                className={`${item} font-semibold hover:bg-secondary aria-[current=page]:bg-secondary aria-[current=page]:text-secondary-foreground`}
              >
                <Icono className="size-5" aria-hidden />
                {titulo}
              </Link>
            ) : (
              // ponytail: secciones de fases siguientes; pasan a <Link> al crear su ruta.
              <span aria-disabled="true" className={`${item} cursor-not-allowed text-muted-foreground`}>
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
