import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { toast } from 'sonner'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { textoError } from '@/lib/api/cliente'
import {
  getConsultaQueryKey,
  getConsultasQueryKey,
  useCerrarConsulta,
  useEscribirConsulta,
} from '@/lib/api/endpoints/tramites/tramites'
import type { ConsultaOutput } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

/** #923: siempre visible arriba del chat del ciudadano. */
export const AVISO_DATOS =
  'No escribas datos personales (CURP, INE, domicilio, datos de pago, contraseñas). Por aquí no se resuelve ni se hace ningún trámite: el Gestor te orienta y te dice qué trámite seguir.'

/** #923: antes de enviar. El plazo es el de la API (`ReglasConsulta.DiasRespuesta`). */
export const AVISO_ESPERA =
  'Un Gestor te responderá en horario de atención (lunes a viernes de 8:00 a 15:00). Puede tardar hasta 2 días hábiles. Te avisaremos por correo cuando conteste.'

export const TEXTO_MAXIMO = 1000

/** #923: estado de la consulta en palabras, para la lista del ciudadano y la del Gestor. */
export function estadoConsulta(c: { estado: string; espera_gestor: boolean; atrasada: boolean }, personal: boolean) {
  if (c.estado === 'cerrada') return { etiqueta: 'Cerrada', tono: 'neutro' as const }
  if (!c.espera_gestor) return { etiqueta: personal ? 'Respondida' : 'Te respondieron', tono: 'exito' as const }
  if (personal && c.atrasada) return { etiqueta: 'Atrasada', tono: 'error' as const }
  return { etiqueta: personal ? 'Por responder' : 'Esperando respuesta', tono: 'aviso' as const }
}

export function AvisoDatos() {
  return <p role="note" className="rounded-md border border-warning-fg bg-warning-bg p-3 text-sd text-warning-fg">{AVISO_DATOS}</p>
}

/**
 * #923 (RF-CAS-07): la conversación de una consulta. El ciudadano escribe por turnos y hasta 5 veces; el Gestor que la
 * atiende contesta (con un enlace opcional a una pantalla del portal) y la cierra con una nota opcional.
 */
export function Conversacion({ consulta: c, personal }: { consulta: ConsultaOutput; personal: boolean }) {
  const queryClient = useQueryClient()
  const escribir = useEscribirConsulta()
  const cerrar = useCerrarConsulta()
  const [texto, setTexto] = useState('')
  const [enlace, setEnlace] = useState('')
  const [nota, setNota] = useState('')
  const abierta = c.estado === 'abierta'
  const puedeContestar = personal && c.mia && abierta
  const turnoCiudadano = !personal && abierta && !c.espera_gestor && c.mensajes_restantes > 0

  async function refrescar() {
    await Promise.all([
      queryClient.invalidateQueries({ queryKey: getConsultaQueryKey(c.id) }),
      queryClient.invalidateQueries({ queryKey: getConsultasQueryKey() }),
    ])
  }

  function enviar() {
    const t = texto.trim()
    if (t.length < 2) return void toast.error('Escribe tu mensaje')
    void escribir
      .mutateAsync({ id: c.id, data: { texto: t, enlace: personal && enlace.trim() ? enlace.trim() : null } })
      .then(async () => {
        setTexto('')
        setEnlace('')
        await refrescar()
        toast.success(personal ? 'Respuesta enviada; le avisamos por correo' : 'Mensaje enviado')
      }, (e: unknown) => toast.error(textoError(e)))
  }

  return (
    <div className="flex flex-col gap-4">
      {!personal && <AvisoDatos />}
      <Panel titulo="Conversación" className="min-w-0 gap-3">
        <ol aria-label="Mensajes" className="flex flex-col gap-3">
          {c.mensajes.map((m) => (
            <li key={m.id}
              className={`flex max-w-[85%] flex-col gap-1 rounded-lg border p-3 ${m.del_personal === personal ? 'self-end bg-muted' : 'self-start'}`}>
              <span className="text-sd font-semibold">{m.autor}</span>
              <p className="wrap-anywhere whitespace-pre-wrap">{m.texto}</p>
              {m.enlace && (
                <a href={m.enlace} className="text-sd font-semibold text-primary underline">Abrir la pantalla que te sugiere</a>
              )}
              <span className="text-xs text-muted-foreground">{formatoFecha(m.creado_en)}</span>
            </li>
          ))}
        </ol>
        {!abierta ? (
          <p className="text-sd text-muted-foreground">
            Consulta cerrada{c.cerrada_en ? ` el ${formatoFecha(c.cerrada_en)}` : ''}.{c.nota_cierre ? ` ${c.nota_cierre}` : ''}
            {!personal && ' Si tienes otra duda, abre otra consulta.'}
          </p>
        ) : personal && !c.mia ? (
          <p className="text-sd text-muted-foreground">La atiende {c.gestor ?? 'otro Gestor'}; aquí solo puedes leerla.</p>
        ) : !personal && c.espera_gestor ? (
          <p role="status" className="text-sd text-muted-foreground">{AVISO_ESPERA}</p>
        ) : !personal && c.mensajes_restantes === 0 ? (
          <p className="text-sd text-muted-foreground">Ya enviaste los 5 mensajes de esta consulta; el Gestor la cerrará o te dirá qué trámite seguir.</p>
        ) : (puedeContestar || turnoCiudadano) && (
          <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); enviar() }}>
            <div className="grid gap-1.5">
              <Label htmlFor="consulta-texto">{personal ? 'Tu respuesta' : 'Tu mensaje'}</Label>
              <Textarea id="consulta-texto" value={texto} maxLength={TEXTO_MAXIMO} rows={4} onChange={(e) => setTexto(e.target.value)} />
              <span className="text-xs text-muted-foreground">
                {texto.length} de {TEXTO_MAXIMO} caracteres
                {!personal && ` · Te ${c.mensajes_restantes === 1 ? 'queda 1 mensaje' : `quedan ${c.mensajes_restantes} mensajes`} en esta consulta`}
              </span>
            </div>
            {personal && (
              <div className="grid gap-1.5">
                <Label htmlFor="consulta-enlace">Enlace a una pantalla del portal (opcional)</Label>
                <Input id="consulta-enlace" value={enlace} placeholder="/tramites/cedula" onChange={(e) => setEnlace(e.target.value)} />
              </div>
            )}
            {!personal && <p className="text-sd text-muted-foreground">{AVISO_ESPERA}</p>}
            <Button type="submit" className="self-start" disabled={escribir.isPending}>{personal ? 'Enviar respuesta' : 'Enviar'}</Button>
          </form>
        )}
      </Panel>
      {puedeContestar && (
        <Panel titulo="Cerrar la consulta" className="min-w-0 gap-3">
          <p className="text-sd text-muted-foreground">Ciérrala cuando la duda quede resuelta. El ciudadano ya no podrá escribir en ella.</p>
          <div className="grid gap-1.5">
            <Label htmlFor="consulta-nota">Nota (opcional)</Label>
            <Input id="consulta-nota" value={nota} maxLength={500} onChange={(e) => setNota(e.target.value)} />
          </div>
          <Button variant="outline" className="self-start" disabled={cerrar.isPending}
            onClick={() => void cerrar.mutateAsync({ id: c.id, data: { nota: nota.trim() || null } })
              .then(async () => { setNota(''); await refrescar(); toast.success('Consulta cerrada') }, (e: unknown) => toast.error(textoError(e)))}>
            Cerrar consulta
          </Button>
        </Panel>
      )}
    </div>
  )
}

export function ChipConsulta({ consulta, personal }: { consulta: { estado: string; espera_gestor: boolean; atrasada: boolean }; personal: boolean }) {
  const e = estadoConsulta(consulta, personal)
  return <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
}
