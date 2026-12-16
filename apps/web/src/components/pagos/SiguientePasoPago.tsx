import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { Button } from '@/components/ui/button'
import { getCasoTramiteQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import type { CasoTramiteOutput, DetalleTramiteOutput } from '@/lib/api/modelos'
import { formatoDia, formatoFecha } from '@/lib/formato'

function siguientePaso(tramite: DetalleTramiteOutput, caso?: CasoTramiteOutput) {
  const { estado, tipo } = tramite
  if (tipo === 'predial') {
    return {
      mensaje: 'Tu pago quedó aplicado al adeudo predial. Descarga tu recibo oficial o consúltalo cuando quieras en Pagos del predial.',
      accion: 'Ir a Pagos del predial',
      aRecibos: true,
    }
  }
  if (tipo === 'cedula' || tipo === 'no_adeudo') {
    const nombre = tipo === 'cedula' ? 'cédula' : 'constancia'
    if (estado === 'emitido') {
      return { mensaje: `En el expediente puedes consultar tu ${nombre} y descargarla cuando el PDF esté listo.`, accion: `Ver mi ${nombre}`, hash: 'documento-emitido' }
    }
    const etapa = tipo === 'cedula' && estado !== 'por_autorizar'
      ? 'El Gestor prepara tu cédula para enviarla a firma.'
      : `Tu ${nombre} está pendiente de firma.`
    return { mensaje: `${etapa} Podrás descargarla en el expediente cuando se emita.` }
  }
  if (estado === 'emitido') return { mensaje: 'El trámite concluyó. Puedes consultar el resultado en el expediente.' }
  if (tipo === 'cambio_propietario') {
    return {
      mensaje: estado === 'en_controversia'
        ? 'Catastro está revisando una oposición antes de autorizar el cambio de propietario.'
        : 'El cambio de propietario tiene un periodo de oposición de 15 días hábiles antes de que Dirección pueda autorizarlo.',
    }
  }
  if (['alta', 'fusion', 'subdivision'].includes(tipo)) {
    if (estado === 'por_autorizar') return { mensaje: 'El plano está en revisión para autorización de Dirección.' }
    const programada = caso?.visitas.find((visita) => visita.procede == null && visita.programada)?.programada
    if (programada) {
      return { mensaje: `Tu visita está programada para el ${formatoFecha(programada)}.`, accion: 'Ver detalles de la visita', hash: 'datos-del-tramite' }
    }
    if (caso?.visitas[0]?.procede) return { mensaje: 'El Gestor continúa con el trazo para enviarlo a autorización.' }
    if (caso) return { mensaje: 'Un Gestor programará la visita a tu terreno. Te avisaremos por correo cuando tenga fecha.' }
    return { mensaje: 'Consulta el estado de la visita, el trazo y la autorización en tu expediente.' }
  }
  return { mensaje: 'Consulta el estado del trámite y los próximos pasos en tu expediente.' }
}

export function SiguientePasoPago({ tramite }: { tramite: DetalleTramiteOutput }) {
  const consultaCaso = useQuery(getCasoTramiteQueryOptions(tramite.folio, {
    query: { enabled: tramite.estado === 'pagado' && ['alta', 'fusion', 'subdivision'].includes(tramite.tipo) },
  }))
  const { mensaje, accion, hash, aRecibos } = siguientePaso(tramite, consultaCaso.data?.data)

  return (
    <div className="flex flex-col items-start gap-2 border-t pt-4">
      <h3 className="font-semibold text-foreground">Siguiente paso</h3>
      <p className="text-sd text-muted-foreground">{mensaje}</p>
      {tramite.estado !== 'emitido' && <p className="text-sd text-muted-foreground">Fecha límite de atención del trámite: {formatoDia(tramite.fecha_limite)}.</p>}
      {aRecibos ? (
        <Button variant="outline" asChild>
          <Link to="/recibos">{accion}</Link>
        </Button>
      ) : (
        <Button asChild>
          <Link to="/mis-tramites/$folio" params={{ folio: tramite.folio }} hash={hash}>
            {accion ?? 'Ver avance del trámite'}
          </Link>
        </Button>
      )}
    </div>
  )
}
