import { createFileRoute } from '@tanstack/react-router'

import { PasosCuenta } from '@/components/acceso/PasosCuenta'
import { Asistente } from '@/components/inicio/Asistente'
import { PasosTramite } from '@/components/inicio/PasosTramite'
import { Portada } from '@/components/inicio/Portada'
import { ServiciosDelPredio } from '@/components/inicio/ServiciosDelPredio'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'
import { Contenedor } from '@/components/marco/Contenedor'

export const Route = createFileRoute('/_publico/')({ component: Inicio })

function Inicio() {
  return (
    <>
      <Portada />
      <Contenedor className="flex flex-col gap-16 py-16 lg:gap-24 lg:py-24">
        <section aria-label="Orientación" className="rounded-lg border border-primary/30 bg-primary/5 p-4 sm:p-6">
          <Asistente />
        </section>
        <section aria-labelledby="tramites" className="flex flex-col gap-6 lg:gap-8">
          <h2 id="tramites" className="text-sh1">Trámites en línea</h2>
          <PasosCuenta />
          <ServiciosDelPredio />
        </section>
        <PasosTramite />
        <VerificarFolio />
      </Contenedor>
    </>
  )
}
