import { createFileRoute } from '@tanstack/react-router'

import vistaAerea from '@/assets/banner-verificar-coatzacoalcos.webp'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { Contenedor } from '@/components/marco/Contenedor'
import { FormularioVerificar } from '@/components/verificador/FormularioVerificar'

export const Route = createFileRoute('/_publico/verificar')({
  head: () => ({ meta: [{ title: 'Verificar documento · Catastro Coatzacoalcos' }] }),
  component: () => (
    // Todo el ancho del portal: el texto a la izquierda y el formulario a la derecha desde `lg`.
    <Contenedor className="flex flex-1 flex-col gap-8 py-8 lg:py-12">
      <BannerMunicipal foto={vistaAerea} />
      <div className="grid gap-8 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)] lg:items-start lg:gap-12">
        <div className="flex flex-col gap-4">
          <h1 className="font-serif text-h1">Verificar documento</h1>
          <p className="text-lg leading-relaxed">
            Escanea el código QR de tu cédula, constancia o recibo de pago del Catastro. También puedes pegar el enlace. Verás si el documento es auténtico y sigue vigente.
          </p>
        </div>
        <FormularioVerificar />
      </div>
    </Contenedor>
  ),
})
