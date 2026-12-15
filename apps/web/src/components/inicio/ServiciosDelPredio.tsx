import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CreditCard, FileCheck2, FileText, HousePlus, Layers, MapPinOff, PanelsTopLeft, UserRound } from 'lucide-react'

import { FichaServicio } from '@/components/inicio/FichaServicio'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { accesoServicio, FICHAS_SERVICIOS, gruposTramites, plazoTramite } from '@/lib/fichas-servicios'
import { formatoPesos } from '@/lib/formato'

const iconos = {
  cedula: FileText, no_adeudo: FileCheck2, predial: CreditCard,
  alta: HousePlus, cambio_propietario: UserRound,
  fusion: Layers, subdivision: PanelsTopLeft, baja: MapPinOff,
}

export function ServiciosDelPredio() {
  const tarifas = useQuery(getTarifasVigentesQueryOptions())
  return (
    <>
      {gruposTramites.map(({ nombre, tipos }) => (
        <div key={nombre} className="grid gap-4">
          <h3 className="text-xl font-semibold text-primary">{nombre}</h3>
          <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {tipos.map((tipo) => {
              const { titulo, descripcion } = FICHAS_SERVICIOS[tipo]
              const monto = tarifas.data?.data.elementos.find((t) => t.tipo_tramite === tipo)?.monto
              return (
                <FichaServicio key={tipo} icono={iconos[tipo]} titulo={titulo} descripcion={descripcion}
                  enlace={<Link to="/servicios/$tipo" params={{ tipo }}>Ver más<span className="sr-only"> sobre {titulo}</span></Link>}>
                  <p>{accesoServicio(tipo)}</p>
                  <p className="font-semibold">{tipo === 'predial'
                    ? 'Según tu saldo · El tiempo depende del medio de pago'
                    : <>{monto != null ? formatoPesos(monto) : tarifas.isPending ? 'Consultando tarifa…' : 'Importe no disponible'} · {plazoTramite(tipo)}</>}</p>
                </FichaServicio>
              )
            })}
          </div>
        </div>
      ))}
      <div className="flex flex-wrap gap-5 font-semibold text-primary underline underline-offset-4">
        <Link to="/servicios/$tipo" params={{ tipo: 'recibos' }}>Consultar recibos del predial</Link>
        <Link to="/mis-predios" search={{ accion: 'vincular' }}>Vincular mi predio</Link>
      </div>
    </>
  )
}
