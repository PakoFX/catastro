import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useEffect, useReducer } from 'react'
import { toast } from 'sonner'

import { Chip } from '@/components/datos/Chip'
import { DialogoFormulario } from '@/components/datos/DialogoFormulario'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError, textoError } from '@/lib/api/cliente'
import {
  getCasoTramiteQueryKey,
  getCasoTramiteQueryOptions,
  useOponerseEnVentanilla,
  usePedirDocumento,
  useRetirarDocumento,
  useProgramarVisita,
  useRechazarTramite,
  useRegistrarVisita,
  useReenviarAAutorizacion,
  useSoltarCaso,
  useTomarCaso,
} from '@/lib/api/endpoints/tramites/tramites'
import { ResultadoVisita, SolicitudVisita, type CasoTramiteOutput, type DetalleTramiteOutput } from '@/lib/api/modelos'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { motivoCaso } from '@/lib/motivo'
import { MOTIVOS_RECHAZO_TRAMITE } from '@/lib/motivos-sugeridos'
import { MOTIVOS_CAMBIO } from '@/lib/ordenes'
import { DIAS_AVISO_PLAZO, estadoTramite, textoEspera, textoLleva, textoPlazo } from '@/lib/tramites'

import { ChipPrioridad } from './ChipPrioridad'

export const CAUSAS_BAJA: Record<string, string> = {
  duplicado: 'Predio duplicado',
  error_registro: 'Error de registro',
  via_publica: 'Pasó a vía pública',
  sentencia: 'Sentencia de un juez',
}

const CERRADOS = ['emitido', 'rechazado', 'vencido', 'cancelado']

/** Lo que distingue al trámite y sus visitas. Lo ven el solicitante y el personal. */
export function DatosCaso({ folio }: { folio: string }) {
  const c = useQuery(getCasoTramiteQueryOptions(folio)).data?.data
  if (!c || !(c.visitas.length || c.motivo_cambio || c.causa_baja)) return null
  return (
    <Panel titulo="Datos del trámite">
      <dl className="grid gap-2 text-sd">
        {c.motivo_cambio && (
          <div>
            <dt className="text-muted-foreground">Motivo</dt>
            <dd className="font-semibold">
              {MOTIVOS_CAMBIO[c.motivo_cambio] ?? c.motivo_cambio} · {c.porcentaje ?? 100} %{c.transmite && ` · transmite ${c.transmite}`}
            </dd>
          </div>
        )}
        {c.clave_solicitada && (
          <div>
            <dt className="text-muted-foreground">Clave catastral del predio</dt>
            <dd className="font-mono font-semibold">{formatoClave(c.clave_solicitada)}</dd>
          </div>
        )}
        {c.causa_baja && (
          <div>
            <dt className="text-muted-foreground">Causa de la baja</dt>
            <dd className="font-semibold">{CAUSAS_BAJA[c.causa_baja] ?? c.causa_baja}</dd>
          </div>
        )}
        {c.visitas.map((v) => (
          <div key={v.id}>
            <dt className="text-muted-foreground">Visita al predio</dt>
            <dd className="font-semibold">{formatoFecha(v.programada)}</dd>
            {v.nota && <dd>Nota: {v.nota}</dd>}
            <dd>{v.resultado ? `Resultado: ${v.procede ? 'procede' : 'no procede'}. ${v.resultado}` : 'Todavía no se realiza.'}</dd>
          </div>
        ))}
      </dl>
    </Panel>
  )
}

/** Habilita el resultado al llegar la hora aunque el expediente siga abierto. */
function useVisitaVencida(programada?: string | null) {
  const [, actualizar] = useReducer((n: number) => n + 1, 0)
  const falta = programada ? Date.parse(programada) - Date.now() : null
  useEffect(() => {
    if (falta == null || falta <= 0) return
    // Una cita puede quedar a 90 días, más de lo que admite un solo temporizador.
    const reloj = window.setTimeout(actualizar, Math.min(falta, 86_400_000))
    return () => window.clearTimeout(reloj)
  }, [falta])
  return falta != null && falta <= 0
}

/** RF-CAS-01..04: el Gestor toma el caso, pide documentos, programa visitas y rechaza; el Director también rechaza. */
export function CasoTramite({ tramite: t, gestor, director, onCambio }: { tramite: DetalleTramiteOutput; gestor: boolean; director: boolean; onCambio: () => Promise<unknown> }) {
  const { folio } = t
  const queryClient = useQueryClient()
  const consulta = useQuery(getCasoTramiteQueryOptions(folio))
  const [tomar, soltar, pedir, retirar, programar, registrar, rechazar, oponerse, reenviar] = [
    useTomarCaso(),
    useSoltarCaso(),
    usePedirDocumento(),
    useRetirarDocumento(),
    useProgramarVisita(),
    useRegistrarVisita(),
    useRechazarTramite(),
    useOponerseEnVentanilla(),
    useReenviarAAutorizacion(),
  ]
  const c = consulta.data?.data
  const pendiente = c?.visitas.find((v) => v.procede == null)
  const yaLlego = useVisitaVencida(pendiente?.programada)
  if (CERRADOS.includes(t.estado)) return null
  if (consulta.isError) return <ErrorConsulta consulta={consulta} />
  if (!c) return <Skeleton className="h-36 w-full" />

  async function listo(nuevo: CasoTramiteOutput | null, mensaje: string) {
    if (nuevo) queryClient.setQueryData(getCasoTramiteQueryKey(folio), { ...consulta.data!, data: nuevo })
    toast.success(mensaje)
    await onCambio()
  }
  const directo = (p: Promise<{ data: CasoTramiteOutput }>, mensaje: string) =>
    void p.then(
      (r) => listo(r.data, mensaje),
      fallo,
    )
  // #682: con un 409 el caso ya cambió (otro Gestor lo tomó, el Director lo reasignó…): se dice por qué y se vuelve a cargar.
  async function fallo(e: unknown) {
    toast.error(textoError(e))
    if (interpretarError(e).status === 409) await Promise.all([consulta.refetch(), onCambio()])
  }
  // En un diálogo, el 409 lo cierra: los botones que quedan son los del estado nuevo. Lo demás se pinta en el diálogo.
  const conConflicto =
    <A extends unknown[]>(accion: (...a: A) => Promise<unknown>) =>
    async (...a: A) => {
      try {
        await accion(...a)
      } catch (e) {
        if (interpretarError(e).status !== 409) throw e
        await fallo(e)
      }
    }

  // RF-MOV-10: quien abrió el alta de un bien exento la traza, pero nadie atiende su propio trámite: la API daría 403.
  const propio = gestor && t.cancelacion != null
  const trabajable = gestor && !propio && (c.mio || !c.asignado)
  const movimiento = ['alta', 'fusion', 'subdivision'].includes(t.tipo)
  const tituloVisita = pendiente ? 'Cambiar fecha de visita' : 'Programar visita'
  const llevaVisita = t.tipo !== 'no_adeudo' && (movimiento ? ['pagado', 'por_autorizar'] : ['en_revision', 'pagado', 'por_autorizar']).includes(t.estado)
  // RF-CAS-04 (#236): baja o cambio de propietario que el Director devolvió; el Gestor pide lo que falte y lo reenvía.
  // Las demás devoluciones (cobros, trazo, cédula, constancia; MIG-9) solo muestran el motivo.
  const devuelto = t.orden?.estado === 'devuelta'
  // #764 (ERS §8.1): también en observaciones y por pagar, donde el solicitante ya no cancela.
  const rechaza =
    (trabajable && !devuelto && ['en_revision', 'observaciones', 'por_pagar'].includes(t.estado))
    || (director && t.estado === 'por_autorizar' && ['cedula', 'no_adeudo'].includes(t.tipo))
  const estado = estadoTramite(t.estado)
  const dias = t.dias_habiles ?? null
  return (
    <Panel titulo="Caso" className="gap-3">
      {/* #685: estado y plazo también aquí, junto a las acciones. */}
      <p className="flex flex-wrap items-center gap-x-3 gap-y-1 text-sd">
        <Chip tono={estado.tono} tamano="chico">{estado.etiqueta}</Chip>
        <ChipPrioridad prioridad={t.prioridad} />
        <span className={dias !== null && dias <= DIAS_AVISO_PLAZO ? 'font-semibold text-destructive' : 'text-muted-foreground'}>
          {dias !== null ? `${textoPlazo(dias)} · ` : ''}vence el {formatoDia(t.fecha_limite)}
        </span>
        {/* #927: desde cuándo se pidió y cuánto lleva esperando su documento, en días hábiles. */}
        <span className="text-muted-foreground">
          Solicitado el {formatoFecha(t.fecha_solicitud)}{t.dias_transcurridos != null && ` · ${textoLleva(t.dias_transcurridos)}`}
        </span>
        {t.documento_esperando != null && <span className="text-muted-foreground">{textoEspera(t.documento_esperando)}</span>}
      </p>
      <p className="wrap-anywhere text-b1">{propio && !c.asignado ? 'Lo abriste tú.' : gestor && c.mio ? 'Lo llevas tú.' : c.asignado ? `Gestor asignado: ${c.asignado}.` : gestor ? 'Está libre.' : 'El caso aún no tiene Gestor asignado.'}</p>
      {gestor && c.mio && c.soltar_pedido && (
        <p className="wrap-anywhere text-b1">
          <span className="font-semibold">Pediste soltarlo el {formatoFecha(c.soltar_pedido.pedido_en)}:</span> {c.soltar_pedido.motivo}. Lo sigues llevando hasta que el Director decida.
        </p>
      )}
      {c.devolucion && (
        <p className="text-b1">
          <span className="font-semibold">El Director lo devolvió:</span> {c.devolucion}
        </p>
      )}
      {gestor && !propio && !c.mio && c.asignado && (
        <p className="text-sd text-muted-foreground">
          Puedes aprobar o rechazar los documentos del expediente sin tomar el caso; el responsable sigue siendo {c.asignado}.
        </p>
      )}
      {/* Todas las acciones del caso en una sola fila, separadas del texto. */}
      <div className="flex flex-wrap items-center gap-3 border-t border-border pt-3 empty:hidden">
        {/* #926: el Gestor pide soltarlo; lo sigue llevando hasta que el Director decide. */}
        {gestor && (c.mio ? (
          !c.soltar_pedido && (
            <DialogoMotivo
              disparador={<Button variant="outline">Pedir soltar el caso</Button>}
              titulo="Pedir soltar el caso"
              descripcion="El Director decide: si lo aprueba, el caso pasa a otro Gestor; si no, sigue contigo. Mientras tanto lo sigues llevando. El motivo queda en el historial del caso."
              confirmar="Enviar solicitud"
              variante="default"
              regla={motivoCaso}
              accion={conConflicto(async (motivo: string) => listo((await soltar.mutateAsync({ folio, data: { motivo } })).data, 'Solicitud enviada al Director'))}
            />
          )
        ) : (
          !propio && !c.asignado && (
            <Button disabled={tomar.isPending} onClick={() => directo(tomar.mutateAsync({ folio }), 'El caso es tuyo')}>
              Tomar caso
            </Button>
          )
        ))}
        {trabajable && devuelto && ['en_revision', 'pagado'].includes(t.estado) && (
          <Button disabled={reenviar.isPending} onClick={() => directo(reenviar.mutateAsync({ folio }), 'Reenviado al Director')}>
            Reenviar a autorización
          </Button>
        )}
        {/* #989: sin nada que pedir (una cédula con todo entregado) no se ofrece una lista vacía. */}
        {trabajable && c.tipos_documento.length > 0 && (['en_revision', 'observaciones'].includes(t.estado) || (devuelto && t.estado === 'pagado')) && (
          <DialogoFormulario
            disparador={<Button variant="outline">Pedir documento</Button>}
            titulo="Pedir un documento"
            descripcion={
              devuelto
                ? 'El solicitante recibe un aviso y lo ve en su expediente. Si el documento ya estaba aprobado, lo vuelve a subir.'
                : 'El solicitante recibe un aviso y lo ve en su expediente.'
            }
            confirmar="Pedir"
            campos={[
              { nombre: 'clave', etiqueta: 'Documento', tipo: 'opciones', opciones: c.tipos_documento.map((d) => ({ valor: d.clave, etiqueta: d.nombre })) },
              { nombre: 'motivo', etiqueta: 'Para qué se necesita', tipo: 'area', minimo: 5 },
            ]}
            accion={conConflicto(async (v: Record<string, string>) => listo((await pedir.mutateAsync({ folio, data: { clave: v.clave!, motivo: v.motivo! } })).data, 'Documento pedido'))}
          />
        )}
        {/* #766: lo pedido por error se retira mientras el solicitante no haya subido nada. */}
        {trabajable && ['en_revision', 'observaciones'].includes(t.estado) && (c.retirables?.length ?? 0) > 0 && (
          <DialogoFormulario
            disparador={<Button variant="outline">Retirar documento pedido</Button>}
            titulo="Retirar un documento pedido"
            descripcion="Solo lo que el solicitante todavía no sube. Si no queda nada más por corregir, el trámite vuelve a revisión."
            confirmar="Retirar"
            variante="destructive"
            campos={[{ nombre: 'clave', etiqueta: 'Documento', tipo: 'opciones', opciones: (c.retirables ?? []).map((d) => ({ valor: d.clave, etiqueta: d.nombre })) }]}
            accion={conConflicto(async (v: Record<string, string>) => listo((await retirar.mutateAsync({ folio, clave: v.clave! })).data, 'Petición retirada'))}
          />
        )}
        {trabajable && llevaVisita && (
          <DialogoFormulario
            disparador={<Button variant="outline">{tituloVisita}</Button>}
            titulo={tituloVisita}
            descripcion={`${pendiente ? `La visita figura para el ${formatoFecha(pendiente.programada)}. ` : ''}Días hábiles de 8:00 a 15:00, hora de Coatzacoalcos. Solo se avisa por correo si la fecha es futura.`}
            confirmar="Programar"
            campos={[
              { nombre: 'fecha', etiqueta: 'Fecha y hora', tipo: 'datetime-local', ayuda: 'Si la visita ya se hizo, elige su fecha y registra el resultado.' },
              { nombre: 'nota', etiqueta: 'Indicaciones', tipo: 'area', opcional: true },
            ]}
            accion={conConflicto(async (v: Record<string, string>) => {
              const data = SolicitudVisita.parse({ fecha: new Date(`${v.fecha}-06:00`).toISOString(), nota: v.nota || null })
              await listo((await programar.mutateAsync({ folio, data })).data, 'Fecha de visita guardada')
            })}
          />
        )}
        {trabajable && pendiente && yaLlego && (
          <DialogoFormulario
            disparador={<Button variant="outline">Registrar visita</Button>}
            titulo="Resultado de la visita"
            descripcion="Queda en el expediente y lo ve el solicitante."
            confirmar="Registrar"
            campos={[
              {
                nombre: 'procede',
                etiqueta: '¿El terreno coincide?',
                tipo: 'opciones',
                opciones: [
                  { valor: 'si', etiqueta: 'Sí, procede' },
                  { valor: 'no', etiqueta: 'No procede' },
                ],
              },
              { nombre: 'resultado', etiqueta: 'Qué se encontró', tipo: 'area', minimo: 5 },
            ]}
            accion={conConflicto(async (v: Record<string, string>) => {
              const data = ResultadoVisita.parse({ procede: v.procede === 'si', resultado: v.resultado })
              await listo((await registrar.mutateAsync({ folio, id: pendiente.id, data })).data, 'Visita registrada')
            })}
          />
        )}
        {gestor && t.tipo === 'cambio_propietario' && (t.estado === 'por_autorizar' || devuelto) && (
          <DialogoFormulario
            disparador={<Button variant="outline">Registrar oposición</Button>}
            titulo="Oposición en ventanilla"
            descripcion="Revisa la identificación del dueño antes de registrarla. El predio queda en controversia."
            confirmar="Registrar"
            campos={[
              { nombre: 'identificador', etiqueta: 'CURP o RFC del dueño' },
              { nombre: 'motivo', etiqueta: 'Por qué se opone', tipo: 'area', minimo: 5 },
            ]}
            accion={async (v) => {
              await oponerse.mutateAsync({ folio, data: { identificador: v.identificador!, motivo: v.motivo! } })
              await listo(null, 'Oposición registrada')
            }}
          />
        )}
        {rechaza && (
          <DialogoMotivo
            disparador={
              <Button variant="outline" className="text-destructive hover:bg-destructive hover:text-destructive-foreground">
                Rechazar trámite
              </Button>
            }
            titulo="Rechazar en definitiva"
            descripcion={`El trámite termina y el solicitante ve el motivo. No se puede reabrir.${t.estado === 'por_pagar' ? ' Su orden de pago se cancela: la referencia ya no se cobra.' : ''}`}
            cuando={director && t.estado === 'por_autorizar'
              ? `Solo si no tiene arreglo. Si se puede corregir, usa «${t.tipo === 'cedula' ? 'Devolver al Gestor' : 'Regresar con observaciones'}».`
              : 'Solo si no tiene arreglo. Si falta o está mal un documento, recházalo en el expediente o pídelo: el trámite sigue abierto.'}
            sugerencias={MOTIVOS_RECHAZO_TRAMITE}
            confirmar="Rechazar"
            regla={motivoCaso}
            accion={conConflicto(async (motivo: string) => {
              await rechazar.mutateAsync({ folio, data: { motivo } })
              await listo(null, 'Trámite rechazado')
            })}
          />
        )}
      </div>
    </Panel>
  )
}
