import { zodResolver } from '@hookform/resolvers/zod'
import { useEffect, useId, useState } from 'react'
import { useForm } from 'react-hook-form'
import type { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { useReenviarVerificacion } from '@/lib/api/endpoints/cuentas/cuentas'
import { ReenviarVerificacionBody } from '@/lib/api/modelos/reenviarVerificacionBody.zod'
import { correo as correoValido } from '@/lib/esquemas/comunes'

const esquema = ReenviarVerificacionBody.extend({ correo: correoValido })
const ESPERA_MS = 120_000
const normalizar = (correo: string) => correo.trim().toLowerCase()

/** RF-CTA-04: pide otro enlace de verificación. La respuesta es la misma exista o no la cuenta. */
export function ReenviarEnlace({ correoEnviado, correoInicial }: {
  /** Al que se le acaba de mandar uno: empieza con la espera. */
  correoEnviado?: string
  /** Solo llena el campo. */
  correoInicial?: string
}) {
  const relojId = useId()
  const [ahora, setAhora] = useState(Date.now)
  const [esperas, setEsperas] = useState(() => new Map(
    correoEnviado ? [[normalizar(correoEnviado), ahora + ESPERA_MS]] : [],
  ))
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { correo: correoEnviado ?? correoInicial ?? '' } })
  const correoActual = normalizar(form.watch('correo'))
  const limite = esperas.get(correoActual) ?? 0
  const segundos = Math.max(0, Math.ceil((limite - ahora) / 1000))
  const tiempo = `${String(Math.floor(segundos / 60)).padStart(2, '0')}:${String(segundos % 60).padStart(2, '0')}`
  const reenviar = useReenviarVerificacion({
    mutation: {
      onSuccess: (_, { data }) => {
        const inicio = Date.now()
        setAhora(inicio)
        setEsperas((anteriores) => new Map(anteriores).set(normalizar(data.correo), inicio + ESPERA_MS))
      },
    },
  })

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

  function solicitar(data: z.output<typeof esquema>) {
    if (reenviar.isPending || Date.now() < (esperas.get(normalizar(data.correo)) ?? 0)) return
    reenviar.mutate({ data })
  }

  const mismoCorreo = normalizar(reenviar.variables?.data.correo ?? '') === correoActual
  const error = mismoCorreo && reenviar.isError
  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit(solicitar)} noValidate className="flex w-full flex-col gap-2 text-left">
        <Campo control={form.control} name="correo" etiqueta="Correo de tu registro" type="email" autoComplete="email" />
        <Button type="submit" variant="outline" disabled={reenviar.isPending || segundos > 0} aria-describedby={segundos > 0 ? relojId : undefined}>
          Enviar otro enlace
        </Button>
        <p id={relojId} role="timer" aria-live="off" className="min-h-5 text-sd text-muted-foreground">
          {segundos > 0 && <>Puedes reenviar en <span className="font-semibold tabular-nums">{tiempo}</span>.</>}
        </p>
        <p role={error ? 'alert' : 'status'} className="min-h-10 text-sd text-muted-foreground">
          {mismoCorreo && reenviar.isSuccess && 'Si la cuenta está por verificar, te llegará un enlace nuevo.'}
          {error && 'No se pudo enviar. Intenta de nuevo.'}
        </p>
      </form>
    </Form>
  )
}
