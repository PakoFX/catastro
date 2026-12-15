import { FICHAS_SERVICIOS, type TipoServicio } from '@/lib/fichas-servicios'

export function AvisoTramiteElegido({ tipo, predio }: { tipo: TipoServicio; predio?: string }) {
  const servicio = FICHAS_SERVICIOS[tipo]
  return (
    <p role="status" className="text-b1">
      Servicio elegido: <strong>{servicio.titulo}</strong>.{!predio && ' Elige el predio para continuar.'}
    </p>
  )
}
