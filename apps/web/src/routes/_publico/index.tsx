import { createFileRoute } from '@tanstack/react-router'

import { PasosTramite } from '@/components/inicio/PasosTramite'
import { Portada } from '@/components/inicio/Portada'
import { TarjetaTramite } from '@/components/inicio/TarjetaTramite'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'

export const Route = createFileRoute('/_publico/')({
  component: Inicio,
})

// ponytail: montos fijos del prototipo; salen de la tarifa vigente cuando exista GET /api/v1/tarifas.
function Inicio() {
  return (
    <>
      <Portada />
      <div className="mx-auto flex max-w-7xl flex-col gap-16 px-4 py-12 sm:px-6">
        <section className="flex flex-col gap-6" aria-labelledby="tramites">
          <div className="flex flex-col gap-2">
            <h2 id="tramites" className="font-serif text-h1 font-normal">
              Trámites en línea
            </h2>
            <p className="text-muted-foreground">
              El plazo máximo de respuesta es de 15 días hábiles (Ley de Catastro del Estado de Veracruz, Art. 24).
            </p>
          </div>
          <div className="flex flex-wrap gap-6">
            <TarjetaTramite titulo="Cédula catastral" monto="969.98" vigencia="90 días naturales" respuesta="Hasta 15 días hábiles">
              <li>Escritura o documento de propiedad</li>
              <li>Identificación oficial vigente</li>
              <li>Plano o croquis con medidas de construcciones</li>
              <li>Fotografías del exterior</li>
            </TarjetaTramite>
            <TarjetaTramite titulo="Constancia de no adeudo" monto="200.00" vigencia="60 días naturales" respuesta="Hasta 7 días hábiles">
              <li>Recibo de agua del mes o constancia de CMAS</li>
              <li>Identificación oficial vigente</li>
              <li>Tu recibo predial lo consultamos nosotros</li>
            </TarjetaTramite>
          </div>
        </section>
        <PasosTramite />
        <VerificarFolio />
      </div>
    </>
  )
}
