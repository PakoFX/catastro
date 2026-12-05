import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { ArrowRight } from 'lucide-react'
import { useState } from 'react'

import { PasosTramite } from '@/components/inicio/PasosTramite'
import { Portada } from '@/components/inicio/Portada'
import { TarjetaTramite } from '@/components/inicio/TarjetaTramite'
import { VerificarFolio } from '@/components/inicio/VerificarFolio'
import { Button } from '@/components/ui/button'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { inicioTramite } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

export const Route = createFileRoute('/_publico/')({ component: Inicio })

type TipoTramite = 'cedula' | 'no_adeudo'

function Inicio() {
  const { data } = useQuery(getTarifasVigentesQueryOptions())
  const sesion = useQuery(consultaSesion()).data?.data
  const [tipo, setTipo] = useState<TipoTramite>('cedula')
  const monto = (clave: TipoTramite) => data?.data.elementos.find((t) => t.tipo_tramite === clave)?.monto
  const destino = inicioTramite(sesion)
  const volver = `/mis-predios?tipo=${tipo}`

  return (
    <>
      <Portada />
      <div className="mx-auto flex w-full max-w-[1800px] flex-col gap-16 px-5 py-16 sm:px-8 lg:gap-24 lg:px-12 lg:py-24 2xl:px-16">
        <section className="flex flex-col gap-8" aria-labelledby="tramites">
          <div className="flex flex-col gap-3">
            <span className="w-fit border-b-2 border-progress pb-2 text-sd font-bold uppercase tracking-[0.18em] text-primary">Servicios digitales</span>
            <h2 id="tramites" className="font-serif text-h1 font-normal">Trámites en línea</h2>
            <p className="max-w-3xl text-muted-foreground">
              El plazo máximo de respuesta es de 15 días hábiles (Ley de Catastro del Estado de Veracruz, Art. 24).
            </p>
          </div>
          <div role="radiogroup" aria-label="Elige el trámite que deseas iniciar" className="grid gap-5 lg:grid-cols-2 2xl:gap-8">
            <TarjetaTramite titulo="Cédula catastral" monto={monto('cedula')} vigencia="90 días naturales" respuesta="Hasta 15 días hábiles"
              seleccionado={tipo === 'cedula'} onSeleccionar={() => setTipo('cedula')}>
              <span>Escritura o documento de propiedad</span><span>Identificación oficial vigente</span>
              <span>Plano o croquis con medidas de construcciones</span><span>Fotografías del exterior</span>
            </TarjetaTramite>
            <TarjetaTramite titulo="Constancia de no adeudo" monto={monto('no_adeudo')} vigencia="60 días naturales" respuesta="Hasta 7 días hábiles"
              seleccionado={tipo === 'no_adeudo'} onSeleccionar={() => setTipo('no_adeudo')}>
              <span>Identificación oficial vigente</span><span>Tu recibo predial lo consultamos nosotros</span>
            </TarjetaTramite>
          </div>
          <div className="flex flex-wrap items-center justify-between gap-4 rounded-2xl border border-progress/50 bg-card px-6 py-5 shadow-sm">
            <p className="text-b1">Seleccionaste <strong className="text-primary">{tipo === 'cedula' ? 'Cédula catastral' : 'Constancia de no adeudo'}</strong></p>
            <Button asChild className="group w-full sm:w-auto">
              {destino === 'ingreso' ? (
                <Link to="/ingreso" search={{ volver }}>Iniciar trámite <ArrowRight className="transition-transform group-hover:translate-x-1" aria-hidden /></Link>
              ) : destino === 'personal' ? (
                <Link to="/personal">Iniciar trámite <ArrowRight className="transition-transform group-hover:translate-x-1" aria-hidden /></Link>
              ) : (
                <Link to="/mis-predios" search={{ tipo }}>Iniciar trámite <ArrowRight className="transition-transform group-hover:translate-x-1" aria-hidden /></Link>
              )}
            </Button>
          </div>
        </section>
        <PasosTramite />
        <VerificarFolio />
      </div>
    </>
  )
}
