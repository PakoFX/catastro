import { zodResolver } from '@hookform/resolvers/zod'
import { Link, createFileRoute } from '@tanstack/react-router'
import { MailCheck } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { useSolicitarRecuperacion } from '@/lib/api/endpoints/cuentas/cuentas'
import { identificador } from '@/lib/esquemas/comunes'
import { useEspera } from '@/lib/espera'
import { aplicarErrorApi } from '@/lib/formulario'

export const Route = createFileRoute('/_publico/recuperar')({
  head: () => ({ meta: [{ title: 'Recuperar contraseña · Catastro Coatzacoalcos' }] }),
  component: Recuperar,
})

const esquema = z.object({ correo: identificador })

/** RF-CTA-07: un enlace por minuto por cuenta; la API ignora los demás, así que la pantalla espera lo mismo (#772). */
const ESPERA_S = 60

function Recuperar() {
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { correo: '' } })
  const quien = form.watch('correo').trim().toLowerCase()
  const espera = useEspera(`recuperar:${quien}`)
  const solicitar = useSolicitarRecuperacion({ mutation: { onSuccess: () => espera.esperar(ESPERA_S) } })

  return (
    <LayoutAcceso>
      {solicitar.isSuccess ? (
        // La API contesta 202 exista o no la cuenta: no revelamos qué cuentas existen.
        <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
          <MailCheck className="size-14 text-primary" aria-hidden />
          <h1 className="font-serif text-h2 font-normal">Revisa tu correo</h1>
          <p className="text-muted-foreground">
            Si <strong className="text-foreground">{form.getValues('correo')}</strong> tiene una cuenta, llegará un enlace a su
            correo para cambiar la contraseña. Vence en 30 minutos y solo sirve el último que pidas: uno nuevo anula al anterior.
          </p>
          <div className="flex w-full flex-col gap-1">
            <Button
              variant="outline"
              disabled={solicitar.isPending || espera.segundos > 0}
              onClick={() => solicitar.mutate({ data: { correo: form.getValues('correo') } })}
            >
              {solicitar.isPending ? 'Enviando…' : 'Pedir otro enlace'}
            </Button>
            <p role="timer" aria-live="off" className="min-h-5 text-sd text-muted-foreground">
              {espera.segundos > 0 && (
                <>
                  Si no llega, puedes pedir otro en <span className="font-semibold tabular-nums">{espera.texto}</span>.
                </>
              )}
            </p>
          </div>
          <Button asChild variant="ghost">
            <Link to="/ingreso">Volver a iniciar sesión</Link>
          </Button>
        </div>
      ) : (
        <>
          <div className="flex flex-col gap-1">
            <h1 className="font-serif text-h2 font-normal">Recupera tu contraseña</h1>
            <p className="text-muted-foreground">Escribe tu correo, CURP o RFC. Te enviaremos un enlace para cambiar tu contraseña.</p>
          </div>
          <Form {...form}>
            <form
              onSubmit={form.handleSubmit((data) => solicitar.mutateAsync({ data }).catch((e) => aplicarErrorApi(form, e)))}
              noValidate
              className="flex flex-col gap-2"
            >
              <Campo control={form.control} name="correo" etiqueta="Correo, CURP o RFC" autoComplete="username" />
              <Button type="submit" className="w-full" disabled={form.formState.isSubmitting}>
                Enviar enlace
              </Button>
            </form>
          </Form>
          <Link to="/ingreso" className="text-center text-sd font-semibold text-primary underline-offset-4 hover:underline">
            Volver a iniciar sesión
          </Link>
          <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
        </>
      )}
    </LayoutAcceso>
  )
}
