import { createFileRoute } from '@tanstack/react-router'

import vistaAerea from '@/assets/banner-verificar-coatzacoalcos.webp'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { FormularioVerificar } from '@/components/verificador/FormularioVerificar'

export const Route = createFileRoute('/_publico/verificar')({
  head: () => ({ meta: [{ title: 'Verificar documento · Catastro Coatzacoalcos' }] }),
  component: () => (
    <div className="mx-auto flex max-w-3xl flex-col gap-6 px-4 py-8 sm:px-6">
      <BannerMunicipal foto={vistaAerea} compacto />
      <div className="mx-auto flex w-full max-w-2xl flex-col gap-6">
        <h1 className="font-serif text-h1">Verificar documento</h1>
        <p>
          Escanea el código QR de una cédula, constancia u orden o recibo de pago del Catastro, o pega su enlace, para comprobar que es
          auténtico y si sigue vigente.
        </p>
        <FormularioVerificar />
      </div>
    </div>
  ),
})
