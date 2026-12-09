import { createFileRoute } from '@tanstack/react-router'

import { PasosTramite } from '@/components/inicio/PasosTramite'
import { FechaPortada, Portada } from '@/components/inicio/Portada'
import { ServiciosDelPredio } from '@/components/inicio/ServiciosDelPredio'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'

export const Route = createFileRoute('/_publico/')({ component: Inicio })

function Inicio() {
  return (
    <>
      <FechaPortada />
      <Portada />
      <section aria-labelledby="tramites">
        <h2 id="tramites" className="sr-only">Trámites en línea</h2>
        <ServiciosDelPredio />
      </section>
      <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-16 px-5 py-16 sm:px-8 lg:gap-24 lg:px-12 lg:py-24 2xl:px-16">
        <PasosTramite />
        <VerificarFolio />
      </div>
    </>
  )
}
