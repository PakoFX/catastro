import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import logo from '@/assets/logo-coatzacoalcos.webp'
import { consultaSesion, esPersonal } from '@/lib/sesion'

import { BarraAccesibilidad } from './BarraAccesibilidad'

// ponytail: <a> en rutas que aún no existen (/verificar, /ayuda); pasan a <Link> al crearlas.
const enlace = 'rounded-sm px-3 py-2 text-sd font-semibold hover:bg-white/10 focus-visible:outline-2 focus-visible:outline-table-header-foreground'
const destacado = 'ml-2 rounded-lg bg-table-header-foreground px-4 py-2 text-cta text-table-header hover:opacity-90'

export function Encabezado() {
  const { data } = useQuery(consultaSesion())
  const sesion = data?.data

  return (
    <header>
      <BarraAccesibilidad />
      <div className="border-b-4 border-progress bg-table-header text-table-header-foreground">
        <div className="mx-auto flex min-h-18 max-w-7xl flex-wrap items-center gap-x-6 gap-y-2 px-4 py-3 sm:px-6">
          <Link to="/" className="flex items-center gap-4" aria-label="Catastro Municipal, inicio">
            <img src={logo} alt="H. Ayuntamiento de Coatzacoalcos" className="h-10 w-auto" />
            <span className="hidden flex-col border-l border-table-header-foreground/40 pl-4 md:flex">
              <span className="font-serif text-sh1 font-normal">Catastro Municipal</span>
              <span className="text-sd opacity-90">Coatzacoalcos, Veracruz</span>
            </span>
          </Link>
          <nav aria-label="Principal" className="ml-auto flex flex-wrap items-center gap-1">
            <Link to="/" className={enlace} activeOptions={{ exact: true }}>
              Trámites
            </Link>
            <a href="/verificar" className={enlace}>
              Verificar documento
            </a>
            <a href="/ayuda" className={enlace}>
              Ayuda
            </a>
            {sesion && esPersonal(sesion.rol) ? (
              <Link to="/personal" className={destacado}>
                Ir al backoffice
              </Link>
            ) : sesion ? null : (
              <Link to="/ingreso" className={destacado}>
                Iniciar sesión
              </Link>
            )}
          </nav>
        </div>
      </div>
    </header>
  )
}
