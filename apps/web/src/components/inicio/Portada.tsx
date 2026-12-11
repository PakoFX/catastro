import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CalendarDays } from 'lucide-react'

import foto from '@/assets/coatzacoalcos-aereo.webp'
import { inicioTramite, PERMISOS_MIS_PREDIOS, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'
import { Contenedor } from '@/components/marco/Contenedor'
import { ClimaPortada } from './ClimaPortada'

const zonaHoraria = 'America/Mexico_City'
const fechaLarga = new Intl.DateTimeFormat('es-MX', { dateStyle: 'full', timeZone: zonaHoraria })
const fechaIso = new Intl.DateTimeFormat('sv-SE', { dateStyle: 'short', timeZone: zonaHoraria })

export function Portada() {
  const sesion = useQuery(consultaSesion()).data?.data
  const destino = inicioTramite(sesion)
  const nombre = sesion?.nombre?.trim()
  return (
    <section className="relative isolate flex min-h-[calc(100svh-16rem)] items-center overflow-hidden bg-brand-wine text-white lg:min-h-[calc(100svh-11.25rem)] dark:bg-background" aria-labelledby="portada-titulo">
      <img src={foto} alt="" aria-hidden className="absolute inset-0 -z-20 size-full object-cover object-[center_55%]" fetchPriority="high" />
      <div className="absolute inset-0 -z-10 bg-linear-to-r from-brand-wine/85 via-brand-wine/35 to-transparent dark:from-background/90 dark:via-background/50 dark:to-transparent" />
      <Contenedor className="flex flex-col gap-4 py-8 sm:py-12">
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
            <Link to="/registro" className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Crear mi cuenta</Link>
          ) : destino === 'personal' ? (
            <Link to="/personal" className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Ir al backoffice</Link>
          ) : sesion && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS) && (
            <Link to="/mis-predios" search={{}} className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Ir a mis predios</Link>
          )}
        </div>
      </Contenedor>
      <span className="absolute bottom-0 left-0 h-1 w-full bg-progress" aria-hidden />
    </section>
  )
}

export function FechaPortada({ variante = 'barra' }: { variante?: 'barra' | 'fichas' }) {
  const hoy = new Date()
  const fecha = fechaLarga.format(hoy).replace(',', '')

  if (variante === 'fichas') {
    const ficha = 'flex min-w-0 items-center justify-center gap-2 bg-footer-surface px-2 py-2 text-white sm:px-3'

    return (
      <div className="grid min-h-14 w-full max-w-[23rem] grid-cols-2 overflow-hidden rounded-xl lg:w-[19rem] lg:justify-self-end">
        <section className={ficha} aria-label="Fecha">
          <CalendarDays aria-hidden className="size-5 shrink-0 text-progress" />
          <time className="text-xs leading-tight font-semibold first-letter:uppercase sm:text-sm" dateTime={fechaIso.format(hoy)}>{fecha}</time>
        </section>
        <section className={`${ficha} border-l-2 border-progress`} aria-label="Clima actual">
          <ClimaPortada variante="ficha" />
        </section>
      </div>
    )
  }

  return (
    <div className="bg-footer-surface text-white">
      <Contenedor className="flex items-center justify-between gap-3 py-2.5">
        <div className="flex min-w-0 items-center gap-2.5">
          <CalendarDays aria-hidden className="size-5 shrink-0 text-progress" />
          <time className="inline-block text-sm leading-snug font-semibold first-letter:uppercase sm:text-base" dateTime={fechaIso.format(hoy)}>
            {fecha}
          </time>
        </div>
        <ClimaPortada />
      </Contenedor>
    </div>
  )
}
