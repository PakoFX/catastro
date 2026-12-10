import { Link } from '@tanstack/react-router'
import { FileCheck2, FileText, Layers, MapPinOff, PanelsTopLeft, ReceiptText } from 'lucide-react'

import bandera from '@/assets/ficha-bandera.webp'
import ciudad from '@/assets/ficha-ciudad-dia.webp'
import festival from '@/assets/ficha-festival.webp'
import letras from '@/assets/ficha-letras-coatza.webp'
import malecon from '@/assets/ficha-malecon.webp'
import playa from '@/assets/ficha-playa.webp'
import { FichaServicio } from '@/components/inicio/FichaServicio'
import { FICHAS_SERVICIOS } from '@/lib/fichas-servicios'

const servicios = [
  { tipo: 'cedula', icono: FileText, fondo: 'escudo', foto: ciudad },
  { tipo: 'no_adeudo', icono: FileCheck2, fondo: 'motivo', foto: malecon },
  { tipo: 'recibos', icono: ReceiptText, fondo: 'escudo', foto: letras },
  { tipo: 'fusion', icono: Layers, fondo: 'roseton', foto: playa },
  { tipo: 'subdivision', icono: PanelsTopLeft, fondo: 'escudo', foto: festival },
  { tipo: 'baja', icono: MapPinOff, fondo: 'motivo', foto: bandera },
] as const

export function ServiciosDelPredio() {
  return (
    <div>
      {servicios.map(({ tipo, ...aspecto }) => {
        const { titulo, descripcion } = FICHAS_SERVICIOS[tipo]
        return (
          <FichaServicio key={tipo} {...aspecto} titulo={titulo} descripcion={descripcion}
            enlace={<Link to="/servicios/$tipo" params={{ tipo }}>ver más...<span className="sr-only"> sobre {titulo}</span></Link>} />
        )
      })}
    </div>
  )
}
