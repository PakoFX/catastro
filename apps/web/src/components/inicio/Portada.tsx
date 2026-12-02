import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { inicioTramite } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

const boton = 'inline-flex h-12 items-center rounded-lg bg-table-header-foreground px-6 text-cta text-table-header hover:opacity-90'

export function Portada() {
  const destino = inicioTramite(useQuery(consultaSesion()).data?.data)
  return (
    <section className="bg-table-header text-table-header-foreground">
      <div className="mx-auto flex max-w-7xl flex-col gap-6 px-4 pb-20 pt-16 sm:px-6 md:pt-20">
        <h1 className="max-w-3xl font-serif text-h1 font-normal md:text-h0 md:font-normal">Tu predio, sin ir a ventanilla</h1>
        <p className="max-w-2xl text-sh1 font-normal opacity-95">
          Consulta tu predio en el mapa, solicita tu cédula catastral o tu constancia de no adeudo y págalas en línea.
        </p>
        <div className="flex flex-wrap gap-3">
          {/* Con sesión abierta no se ofrece crear otra cuenta, sino ir a lo suyo. */}
          {destino === 'mis-predios' ? (
            <Link to="/mis-predios" search={{}} className={boton}>
              Ir a mis predios
            </Link>
          ) : destino === 'personal' ? (
            <Link to="/personal" className={boton}>
              Ir al backoffice
            </Link>
          ) : (
            <Link to="/registro" className={boton}>
              Crear mi cuenta
            </Link>
          )}
        </div>
      </div>
    </section>
  )
}
