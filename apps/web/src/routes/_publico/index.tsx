import { createFileRoute } from '@tanstack/react-router'

import { PasosCuenta } from '@/components/acceso/PasosCuenta'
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
      <Contenedor className="flex flex-col gap-16 pt-4 pb-16 lg:gap-24 lg:pt-6 lg:pb-24">
        {/* #955: el asistente solo se abre con «¿Te ayudo?»; ya no ocupa la portada. */}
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
