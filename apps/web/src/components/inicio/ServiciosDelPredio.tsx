import { Link } from '@tanstack/react-router'
import { FileCheck2, FileText, Layers, MapPinOff, PanelsTopLeft, ReceiptText } from 'lucide-react'

import { FichaServicio } from '@/components/inicio/FichaServicio'
import { FICHAS_SERVICIOS } from '@/lib/fichas-servicios'

const servicios = [
  { tipo: 'cedula', icono: FileText },
  { tipo: 'no_adeudo', icono: FileCheck2 },
  { tipo: 'recibos', icono: ReceiptText },
  { tipo: 'fusion', icono: Layers },
  { tipo: 'subdivision', icono: PanelsTopLeft },
  { tipo: 'baja', icono: MapPinOff },
] as const

/** Los seis trámites de la portada: una columna en el teléfono, dos en tableta y tres en escritorio. */
export function ServiciosDelPredio() {
  return (
    <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3 lg:gap-8">
      {servicios.map(({ tipo, icono }) => {
        const { titulo, descripcion } = FICHAS_SERVICIOS[tipo]
        return (
          <FichaServicio key={tipo} icono={icono} titulo={titulo} descripcion={descripcion}
            enlace={<Link to="/servicios/$tipo" params={{ tipo }}>ver más...<span className="sr-only"> sobre {titulo}</span></Link>} />
        )
      })}
    </div>
  )
}
