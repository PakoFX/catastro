import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { CreditCard, FileCheck2, FileText, HousePlus, Layers, MapPinOff, PanelsTopLeft, ReceiptText, Link2, UserRound } from 'lucide-react'

import { FichaServicio } from '@/components/inicio/FichaServicio'
import { IniciarServicio } from '@/components/servicios/IniciarServicio'
import { Button } from '@/components/ui/button'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { getMisPrediosQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { MiIdentidad } from '@/lib/api/modelos/miIdentidad.zod'
import { accesoServicio, FICHAS_SERVICIOS, gruposTramites, plazoTramite, textoImporte, type TipoServicio } from '@/lib/fichas-servicios'
import { puedeAbrirServicio } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'

const iconos = {
  cedula: FileText, no_adeudo: FileCheck2, predial: CreditCard,
  alta: HousePlus, cambio_propietario: UserRound,
  fusion: Layers, subdivision: PanelsTopLeft, baja: MapPinOff,
}

/**
 * #1073: por qué una cuenta ciudadana todavía no puede iniciar un trámite (o nada si sí puede). Sin sesión, el botón
 * lleva a entrar; un predio con un movimiento en curso se avisa al elegirlo (#1072).
 */
function useBloqueoServicio() {
  const sesion = useQuery(consultaSesion()).data?.data
  const ciudadano = !!sesion && !esPersonal(sesion.rol)
  const identidad = MiIdentidad.safeParse(useQuery({ ...getMiIdentidadQueryOptions(), enabled: ciudadano, retry: false }).data?.data)
  const confirmada = identidad.success && identidad.data.probada
  const predios = useQuery({ ...getMisPrediosQueryOptions(), enabled: ciudadano && confirmada, retry: false }).data?.data
  return (tipo: TipoServicio): { visible: boolean; motivo?: string } => {
    if (!sesion) return { visible: true }
    if (!puedeAbrirServicio(sesion, tipo)) return { visible: false }
    if (identidad.success && !identidad.data.probada) return { visible: true, motivo: 'Primero confirma tu identidad en «Mi identidad».' }
    const pidePredio = tipo !== 'alta' && tipo !== 'cambio_propietario'
    if (pidePredio && Array.isArray(predios) && predios.length === 0) return { visible: true, motivo: 'Primero vincula un predio a tu cuenta.' }
    return { visible: true }
  }
}

/** Todos los trámites, por grupo, y las consultas: la página «Trámites en línea». */
export function ServiciosDelPredio() {
  return (
    <>
      {gruposTramites.map(({ nombre, tipos }) => <GrupoTramites key={nombre} nombre={nombre} tipos={tipos} />)}
      <ConsultasYVinculacion />
    </>
  )
}

/** Un grupo de trámites con su título: tres tarjetas por fila desde `lg`. */
export function GrupoTramites({ nombre, tipos }: { nombre: string; tipos: readonly (keyof typeof iconos)[] }) {
  const tarifas = useQuery(getTarifasVigentesQueryOptions())
  const bloqueo = useBloqueoServicio()
  return (
    <div className="grid gap-4">
      <h3 className="text-xl font-semibold text-primary">{nombre}</h3>
      <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
        {tipos.map((tipo) => {
          const { titulo, descripcion } = FICHAS_SERVICIOS[tipo]
          const monto = tarifas.data?.data.elementos.find((t) => t.tipo_tramite === tipo)?.monto
          const { visible, motivo } = bloqueo(tipo)
          const idMotivo = `motivo-${tipo}`
          const etiqueta = <>Iniciar trámite<span className="sr-only"> de {titulo}</span></>
          return (
            <FichaServicio key={tipo} icono={iconos[tipo]} titulo={titulo} descripcion={descripcion}
              enlace={<Link to="/servicios/$tipo" params={{ tipo }}>Ver más<span className="sr-only"> sobre {titulo}</span></Link>}
              accion={visible && (motivo ? (
                <div className="grid gap-1">
                  <Button disabled aria-describedby={idMotivo} className="h-auto min-h-12 w-full whitespace-normal">{etiqueta}</Button>
                  <p id={idMotivo} className="text-sd text-muted-foreground">{motivo}</p>
                </div>
              ) : <IniciarServicio tipo={tipo} className="w-full">{etiqueta}</IniciarServicio>)}>
              <p>{accesoServicio(tipo)}</p>
              <p className="font-semibold">{tipo === 'predial'
                ? 'Según tu saldo · El tiempo depende del medio de pago'
                : <>{textoImporte(tipo, monto, tarifas.isPending)} · {plazoTramite(tipo)}</>}</p>
            </FichaServicio>
          )
        })}
      </div>
    </div>
  )
}

/**
 * #1133: recibos del predial y vincular un predio, con la misma tarjeta que los trámites (ícono, descripción, qué se
 * necesita, botón y «Ver más»). No son trámites: no se cobran ni abren expediente. Sin sesión, la pantalla pide entrar.
 */
export function ConsultasYVinculacion() {
  const sesion = useQuery(consultaSesion()).data?.data
  const personal = !!sesion && esPersonal(sesion.rol)
  const vincula = !sesion || sesion.permisos.includes('predio:vincular:propios')
  return (
    <div className="grid gap-4">
      <h3 className="text-xl font-semibold text-primary">Consultas y vinculación</h3>
      <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
        <FichaServicio icono={ReceiptText} titulo="Consultar mis recibos" descripcion={FICHAS_SERVICIOS.recibos.descripcion}
          enlace={<Link to="/servicios/$tipo" params={{ tipo: 'recibos' }}>Ver más<span className="sr-only"> sobre Consultar mis recibos</span></Link>}
          accion={!personal && (
            <Button asChild className="w-full"><Link to="/recibos">Consultar mis recibos</Link></Button>
          )}>
          <p>Necesitas una cuenta con un predio vinculado.</p>
          <p className="font-semibold">Sin costo · Inmediato</p>
        </FichaServicio>
        <FichaServicio icono={Link2} titulo="Vincular un predio" descripcion="Agrega a tu cuenta un predio registrado con el folio de su último recibo predial."
          enlace={<Link to="/ayuda" search={{ pregunta: 'vincular-predio' }}>Ver más<span className="sr-only"> sobre Vincular un predio</span></Link>}
          accion={!personal && vincula && (
            <Button asChild className="w-full"><Link to="/mis-predios/vincular">Vincular un predio</Link></Button>
          )}>
          <p>Necesitas una cuenta, la CURP o el RFC del propietario y el folio del último recibo predial.</p>
          <p className="font-semibold">Sin costo · Inmediato</p>
        </FichaServicio>
      </div>
    </div>
  )
}
