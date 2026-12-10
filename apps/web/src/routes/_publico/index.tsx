import { createFileRoute } from '@tanstack/react-router'

import { PasosTramite } from '@/components/inicio/PasosTramite'
import { FechaPortada, Portada } from '@/components/inicio/Portada'
import { ServiciosDelPredio } from '@/components/inicio/ServiciosDelPredio'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'
import { Contenedor } from '@/components/marco/Contenedor'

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
      <Contenedor className="flex flex-col gap-16 py-16 lg:gap-24 lg:py-24">
        <PasosTramite />
        <VerificarFolio />
      </Contenedor>
    </>
  )
}
