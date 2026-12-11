import { createFileRoute } from '@tanstack/react-router'

import { PasosTramite } from '@/components/inicio/PasosTramite'
import { FechaPortada, Portada } from '@/components/inicio/Portada'
import { ServiciosDelPredio } from '@/components/inicio/ServiciosDelPredio'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'
import { Contenedor } from '@/components/marco/Contenedor'
import { AvisoIdentidad } from '@/components/predios/AvisoIdentidad'

export const Route = createFileRoute('/_publico/')({ component: Inicio })

function Inicio() {
  return (
    <>
      <FechaPortada />
      <Portada />
      <Contenedor className="flex flex-col gap-16 py-16 lg:gap-24 lg:py-24">
        <section aria-labelledby="tramites" className="flex flex-col gap-6 lg:gap-8">
          <h2 id="tramites" className="text-sh1">Trámites en línea</h2>
          <AvisoIdentidad />
          <ServiciosDelPredio />
        </section>
        <PasosTramite />
        <VerificarFolio />
      </Contenedor>
    </>
  )
}
