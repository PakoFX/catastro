import { createFileRoute, Link } from '@tanstack/react-router'
import { ArrowRight } from 'lucide-react'

import { PasosCuenta } from '@/components/acceso/PasosCuenta'
import { PasosTramite } from '@/components/inicio/PasosTramite'
import { Portada } from '@/components/inicio/Portada'
import { GrupoTramites } from '@/components/inicio/ServiciosDelPredio'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'
import { Contenedor } from '@/components/marco/Contenedor'
import { Button } from '@/components/ui/button'
import { tramitesPrincipales } from '@/lib/fichas-servicios'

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
          {/* Solo los más solicitados; los demás están en «Ver todos los trámites». */}
          <GrupoTramites nombre="Los más solicitados" tipos={tramitesPrincipales} />
          {/* #1115: en dorado, para que no compita con los «Iniciar trámite» guinda de las tarjetas. Dorado 700 con
              texto blanco pasa AA. */}
          <Button asChild className="self-center bg-gold text-white hover:bg-gold-hover active:bg-gold-active active:text-white">
            <Link to="/tramites">Ver todos los trámites<ArrowRight aria-hidden className="size-5" /></Link>
          </Button>
        </section>
        <PasosTramite />
        <VerificarFolio />
      </Contenedor>
    </>
  )
}
