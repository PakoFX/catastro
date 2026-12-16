import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { Busqueda } from '@/components/marco/Buscador'
import foto from '@/assets/coatzacoalcos-aereo.webp'
import { CrearCuenta } from '@/components/acceso/CrearCuenta'
import { inicioTramite, PERMISOS_MIS_PREDIOS, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'
import { cn } from '@/lib/utils'
import { Contenedor } from '@/components/marco/Contenedor'

export function Portada() {
  const sesion = useQuery(consultaSesion()).data?.data
  const destino = inicioTramite(sesion)
  const nombre = sesion?.nombre?.trim()
  return (
    <>
      <section
        className={cn(
          'relative isolate z-10 flex items-center bg-brand-wine text-white dark:bg-background',
          !sesion && 'min-h-[calc(100svh-16rem)] lg:min-h-[calc(100svh-11.25rem)]',
        )}
        aria-labelledby="portada-titulo"
      >
        <img src={foto} alt="" aria-hidden className="absolute inset-0 -z-20 size-full object-cover object-[center_55%]" fetchPriority="high" />
        <div className="absolute inset-0 -z-10 bg-linear-to-r from-brand-wine/85 via-brand-wine/35 to-transparent dark:from-background/90 dark:via-background/50 dark:to-transparent" />
        {/* El texto va al centro de la foto y el buscador abajito, dentro de ella. */}
        <Contenedor className={cn('flex flex-col gap-8 self-stretch', sesion ? 'pt-14 pb-8 sm:pt-20' : 'py-8 sm:py-12')}>
          <div className="my-auto flex flex-col gap-4">
          <span className="w-fit border-b-2 border-progress pb-3 text-sd font-bold uppercase tracking-[0.2em] text-white">Catastro municipal · Coatzacoalcos</span>
          <h1 id="portada-titulo" className="max-w-4xl font-serif text-[clamp(2.25rem,5vw,4.75rem)] leading-[1.05] font-normal tracking-tight wrap-anywhere">
            {sesion ? <>BIENVENIDO{nombre && <>, {nombre}</>}</> : 'El Catastro de Coatzacoalcos a tu alcance'}
          </h1>
          <p className="max-w-2xl text-[clamp(1.05rem,1.6vw,1.4rem)] leading-relaxed text-white/95">
            Consulta tu predio en el mapa, solicita tu cédula catastral o tu constancia de no adeudo y págalas en línea.
          </p>
          <div className="flex flex-wrap gap-3 pt-3">
            <a href="#tramites" className="inline-flex h-12 items-center gap-2 rounded-lg bg-white px-6 text-cta font-semibold text-brand-wine transition-colors hover:bg-app-surface focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white dark:bg-primary dark:text-primary-foreground dark:hover:bg-primary-hover">
              Explorar trámites
            </a>
            {destino === 'ingreso' ? (
              <CrearCuenta className="border border-white/80 bg-white/10 text-white hover:bg-white hover:text-brand-wine active:bg-white active:text-brand-wine focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white" />
            ) : destino === 'personal' ? (
              <Link to="/personal" className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Ir al backoffice</Link>
            ) : sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS) && (
              <Link to="/mis-predios" search={{}} className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Ir a mis predios</Link>
            )}
          </div>
          </div>
          <Busqueda portada nombre={nombre} />
        </Contenedor>
        <span className="absolute bottom-0 left-0 h-1 w-full bg-progress" aria-hidden />
      </section>
    </>
  )
}
