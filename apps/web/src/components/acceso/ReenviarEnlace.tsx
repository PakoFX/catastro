import { zodResolver } from '@hookform/resolvers/zod'
import { useId, useState } from 'react'
import { useForm } from 'react-hook-form'
import type { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { useReenviarVerificacion } from '@/lib/api/endpoints/cuentas/cuentas'
import { ReenviarVerificacionBody } from '@/lib/api/modelos/reenviarVerificacionBody.zod'
import { correo as correoValido } from '@/lib/esquemas/comunes'
import { guardarEspera, leerEspera, useEspera } from '@/lib/espera'

const esquema = ReenviarVerificacionBody.extend({ correo: correoValido })
const ESPERA_S = 120
const normalizar = (correo: string) => correo.trim().toLowerCase()
const clave = (correo: string) => `verificacion:${normalizar(correo)}`

/**
 * RF-CTA-04: pide otro enlace de verificación. La respuesta es la misma exista o no la cuenta. #772: la espera de cada
 * correo se guarda en la pestaña (recargar no la reinicia) y el aviso dice lo que de verdad pasa: el enlace nuevo
 * anula el anterior, y si se pidió otro hace menos de 2 minutos no sale uno más.
 */
export function ReenviarEnlace({ correoEnviado, correoInicial }: {
  /** Al que se le acaba de mandar uno: empieza con la espera. */
  correoEnviado?: string
  /** Solo llena el campo. */
  correoInicial?: string
}) {
  const relojId = useId()
  // Recién registrada, el primer enlace acaba de salir: la espera empieza ya (una sola vez por correo).
  useState(() => {
    if (correoEnviado && !leerEspera(clave(correoEnviado))) guardarEspera(clave(correoEnviado), Date.now() + ESPERA_S * 1000)
  })
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { correo: correoEnviado ?? correoInicial ?? '' } })
  const correoActual = normalizar(form.watch('correo'))
  const espera = useEspera(clave(correoActual))
  const reenviar = useReenviarVerificacion({ mutation: { onSuccess: () => espera.esperar(ESPERA_S) } })

  function solicitar(data: z.output<typeof esquema>) {
    if (reenviar.isPending || espera.segundos > 0) return
    reenviar.mutate({ data })
  }

  const mismoCorreo = normalizar(reenviar.variables?.data.correo ?? '') === correoActual
  const error = mismoCorreo && reenviar.isError
  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit(solicitar)} noValidate className="flex w-full flex-col gap-2 text-left">
        <Campo control={form.control} name="correo" etiqueta="Correo de tu registro" type="email" autoComplete="email" />
        <Button type="submit" variant="outline" disabled={reenviar.isPending || espera.segundos > 0} aria-describedby={espera.segundos > 0 ? relojId : undefined}>
          {reenviar.isPending ? 'Enviando…' : 'Enviar otro enlace'}
        </Button>
        <p id={relojId} role="timer" aria-live="off" className="min-h-5 text-sd text-muted-foreground">
          {espera.segundos > 0 && <>Puedes reenviar en <span className="font-semibold tabular-nums">{espera.texto}</span>.</>}
        </p>
        <p role={error ? 'alert' : 'status'} className="min-h-10 text-sd text-muted-foreground">
          {mismoCorreo && reenviar.isSuccess && 'Si la cuenta está por verificar, te llegará un enlace nuevo y el anterior dejará de servir.'}
          {error && 'No se pudo enviar. Intenta de nuevo.'}
        </p>
      </form>
    </Form>
  )
}
