import { useEffect, useId, useRef, useState } from 'react'
import { toast } from 'sonner'
import { useQuery, useQueryClient } from '@tanstack/react-query'

import { DialogoFormulario } from '@/components/datos/DialogoFormulario'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { getCasoTramiteQueryKey, getCasoTramiteQueryOptions, useAceptarConstancia, useEnviarCodigoAceptacion } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'

/** #676: un minuto entre envíos, el mismo que exige la API. */
const ESPERA_MS = 60_000

/** RF-TRA-12: la constancia se acepta con el código que llega al correo. */
export function AceptarConstancia({ folio, onAceptada }: { folio: string; onAceptada: (t: DetalleTramiteOutput) => Promise<void> }) {
  const queryClient = useQueryClient()
  const relojId = useId()
  const caso = useQuery(getCasoTramiteQueryOptions(folio)).data?.data
  const enviar = useEnviarCodigoAceptacion()
  const aceptar = useAceptarConstancia()
  // #676: el candado se pone en el mismo clic, antes de que React vuelva a pintar; así un doble clic manda un solo código.
  const enviando = useRef(false)
  const [enviado, setEnviado] = useState(false)
  const [limite, setLimite] = useState(0)
  const [ahora, setAhora] = useState(Date.now)
  const segundos = Math.max(0, Math.ceil((limite - ahora) / 1000))

  useEffect(() => {
    if (!limite) return
    let reloj: number | undefined
    const actualizar = () => {
      const instante = Date.now()
      setAhora(instante)
      const restante = limite - instante
      if (restante > 0) reloj = window.setTimeout(actualizar, restante % 1000 || 1000)
    }
    actualizar()
    return () => window.clearTimeout(reloj)
  }, [limite])

  function pedirCodigo() {
    if (enviando.current || Date.now() < limite) return
    enviando.current = true
    const inicio = Date.now()
    setAhora(inicio)
    setLimite(inicio + ESPERA_MS)
    void enviar
      .mutateAsync({ folio })
      .then(
        () => {
          setEnviado(true)
          toast.success('Código enviado')
        },
        (e) => {
          // Si la API dice que ya hay uno reciente, la espera sigue; si fue otro error, se puede volver a intentar.
          const error = interpretarError(e)
          if (error.status !== 409) setLimite(0)
          toast.error(error.detalle ?? error.message)
        },
      )
      .finally(() => {
        enviando.current = false
      })
  }

  if (!caso?.falta_aceptar) return null
  return (
    <Panel titulo="Acepta tu solicitud">
      <p>
        {enviado
          ? 'Te mandamos un código de 6 dígitos a tu correo. Sin aceptarla no se puede enviar.'
          : 'Pide tu código de 6 dígitos con «Enviar código»; te llega al correo. Sin aceptarla no se puede enviar.'}
      </p>
      <div className="flex flex-wrap gap-3">
        <Button variant="outline" disabled={enviar.isPending || segundos > 0} aria-describedby={segundos > 0 ? relojId : undefined} onClick={pedirCodigo}>
          Enviar código
        </Button>
        <DialogoFormulario
          disparador={<Button>Ya tengo el código</Button>}
          titulo="Aceptar la solicitud"
          descripcion="Al aceptar confirmas que pides la constancia de no adeudo."
          confirmar="Aceptar"
          campos={[{ nombre: 'codigo', etiqueta: 'Código', minimo: 6 }]}
          accion={async (v) => {
            const r = await aceptar.mutateAsync({ folio, data: { codigo: v.codigo! } })
            await queryClient.invalidateQueries({ queryKey: getCasoTramiteQueryKey(folio) })
            await onAceptada(r.data)
            toast.success('Solicitud aceptada')
          }}
        />
      </div>
      <p id={relojId} role="timer" aria-live="off" className="min-h-5 text-sd text-muted-foreground">
        {segundos > 0 && <>Puedes pedir otro en <span className="font-semibold tabular-nums">{segundos} s</span>.</>}
      </p>
    </Panel>
  )
}
