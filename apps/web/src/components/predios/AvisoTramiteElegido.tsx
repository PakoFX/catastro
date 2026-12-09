import { FICHAS_SERVICIOS, type TipoServicio } from '@/lib/fichas-servicios'

export function AvisoTramiteElegido({ tipo }: { tipo: TipoServicio }) {
  const servicio = FICHAS_SERVICIOS[tipo]
  return (
    <p role="status" className="rounded-sm bg-muted p-3 text-sd">
      Servicio elegido: <strong>{servicio.titulo}</strong>. Elige el predio y continúa con «{servicio.boton}».
    </p>
  )
}
