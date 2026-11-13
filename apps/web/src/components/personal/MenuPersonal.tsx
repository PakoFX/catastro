import { Link } from '@tanstack/react-router'
import {
  BarChart3,
  BookOpenCheck,
  FileSearch,
  Inbox,
  type LucideIcon,
  MapPinned,
  ScrollText,
  Settings2,
  Users,
  Wallet,
} from 'lucide-react'

// Cada sección aparece solo si el rol tiene su permiso (seguridad.rol_permiso). La API vuelve a exigirlo.
const SECCIONES: { titulo: string; icono: LucideIcon; permiso?: string; lista?: boolean }[] = [
  { titulo: 'Bandeja', icono: Inbox, lista: true },
  { titulo: 'Revisión de documentos', icono: FileSearch, permiso: 'documento:revisar:todos' },
  { titulo: 'Firma de cédulas', icono: BookOpenCheck, permiso: 'cedula:firmar:todos' },
  { titulo: 'Editor cartográfico', icono: MapPinned, permiso: 'predio:trazar:ot' },
  { titulo: 'Pagos y conciliación', icono: Wallet, permiso: 'pago:conciliar:todos' },
  { titulo: 'Estadísticas', icono: BarChart3, permiso: 'estadistica:ver:todos' },
  { titulo: 'Usuarios y roles', icono: Users, permiso: 'usuario:administrar:todos' },
  { titulo: 'Catálogos y tarifas', icono: Settings2, permiso: 'catalogo:administrar:todos' },
  { titulo: 'Bitácora', icono: ScrollText, permiso: 'bitacora:leer:todos' },
]

const item = 'flex shrink-0 items-center gap-3 rounded-lg px-3 py-2.5 text-b1'

export function MenuPersonal({ permisos }: { permisos: string[] }) {
  const visibles = SECCIONES.filter((s) => !s.permiso || permisos.includes(s.permiso))
  return (
    <nav aria-label="Secciones" className="border-b bg-card md:w-64 md:border-b-0 md:border-r">
      <ul className="flex gap-1 overflow-x-auto p-3 md:flex-col">
        {visibles.map(({ titulo, icono: Icono, lista }) => (
          <li key={titulo}>
            {lista ? (
              <Link
                to="/personal"
                activeOptions={{ exact: true }}
                className={`${item} font-semibold hover:bg-secondary aria-[current=page]:bg-secondary aria-[current=page]:text-primary`}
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
        ))}
      </ul>
    </nav>
  )
}
