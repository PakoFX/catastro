import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { ArrowDown, ArrowUpRight } from 'lucide-react'

import { inicioTramite } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

const foto = 'https://www.coatzacoalcos.gob.mx/wp-content/uploads/2020/02/DJI_0760-800x450.jpg'

export function Portada() {
  const destino = inicioTramite(useQuery(consultaSesion()).data?.data)
  return (
    <section className="relative isolate flex min-h-[calc(100svh-120px)] items-center overflow-hidden bg-brand-wine text-white" aria-labelledby="portada-titulo">
      <img src={foto} alt="" aria-hidden className="absolute inset-0 -z-20 size-full object-cover object-center" fetchPriority="high" />
      <div className="absolute inset-0 -z-10 bg-linear-to-r from-brand-wine/95 via-brand-wine/80 to-brand-wine/35" />
      <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-7 px-5 py-24 sm:px-8 lg:px-12 2xl:px-16">
        <span className="w-fit border-b-2 border-progress pb-3 text-sd font-bold uppercase tracking-[0.2em] text-white">Catastro municipal · Coatzacoalcos</span>
        <h1 id="portada-titulo" className="max-w-4xl font-serif text-[clamp(3rem,6vw,6.25rem)] leading-[1.05] font-normal tracking-tight">Tu predio, sin ir a ventanilla</h1>
        <p className="max-w-2xl text-[clamp(1.05rem,1.6vw,1.4rem)] leading-relaxed text-white/95">
          Consulta tu predio en el mapa, solicita tu cédula catastral o tu constancia de no adeudo y págalas en línea.
        </p>
        <div className="flex flex-wrap gap-3 pt-3">
          <a href="#tramites" className="inline-flex h-12 items-center gap-2 rounded-lg bg-white px-6 text-cta font-semibold text-brand-wine transition-[transform,background-color] hover:-translate-y-0.5 hover:bg-secondary focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">
            Explorar trámites <ArrowDown className="size-4" aria-hidden />
          </a>
          {destino === 'ingreso' ? (
            <Link to="/registro" className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Crear mi cuenta <ArrowUpRight className="size-4" aria-hidden /></Link>
          ) : destino === 'personal' ? (
            <Link to="/personal" className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Ir al backoffice <ArrowUpRight className="size-4" aria-hidden /></Link>
          ) : (
            <Link to="/mis-predios" search={{}} className="inline-flex h-12 items-center gap-2 rounded-lg border border-white/80 px-6 text-cta font-semibold text-white transition-colors hover:bg-white/15 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-white">Mis predios <ArrowUpRight className="size-4" aria-hidden /></Link>
          )}
        </div>
      </div>
      <span className="absolute bottom-0 left-0 h-1 w-full bg-progress" aria-hidden />
    </section>
  )
}
