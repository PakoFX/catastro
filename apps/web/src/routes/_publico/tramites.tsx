import { createFileRoute } from '@tanstack/react-router'

import { PasosCuenta } from '@/components/acceso/PasosCuenta'
import { ServiciosDelPredio } from '@/components/inicio/ServiciosDelPredio'
import { Contenedor } from '@/components/marco/Contenedor'

export const Route = createFileRoute('/_publico/tramites')({
  head: () => ({ meta: [{ title: 'Trámites en línea · Catastro Coatzacoalcos' }] }),
  component: PaginaTramites,
})

/** Todos los trámites del portal; la portada solo muestra los más solicitados. */
function PaginaTramites() {
  return (
    <Contenedor className="py-10 lg:py-14">
      <section aria-labelledby="tramites" className="flex flex-col gap-6 lg:gap-8">
        <div className="flex flex-col gap-2">
          <h1 id="tramites" className="font-serif text-h1 font-normal">Trámites en línea</h1>
          <p className="max-w-3xl text-muted-foreground">Elige el trámite, revisa qué necesitas y empiézalo desde tu cuenta.</p>
        </div>
        <PasosCuenta />
        <ServiciosDelPredio />
      </section>
    </Contenedor>
  )
}
