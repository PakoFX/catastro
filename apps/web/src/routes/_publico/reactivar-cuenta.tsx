import { zodResolver } from '@hookform/resolvers/zod'
import { Link, createFileRoute } from '@tanstack/react-router'
import { MailCheck, Send } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { usePedirEnlaceReactivacion, usePedirReactivacion } from '@/lib/api/endpoints/cuentas/cuentas'
import { identificador } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

/**
 * #592: una cuenta dada de baja pide que la reactiven. Sin `token`, la persona escribe su correo, CURP o RFC y le llega
 * el enlace; con el `token` del enlace, cuenta por qué la quiere de vuelta y el Administrador decide.
 */
export const Route = createFileRoute('/_publico/reactivar-cuenta')({
  validateSearch: z.object({ token: z.string().catch('') }),
  head: () => ({ meta: [{ title: 'Reactivar mi cuenta · Catastro Coatzacoalcos' }] }),
  component: ReactivarCuenta,
})

function ReactivarCuenta() {
  const { token } = Route.useSearch()
  return <LayoutAcceso>{token ? <Solicitud token={token} /> : <PedirEnlace />}</LayoutAcceso>
}

const Volver = () => (
  <Link to="/ingreso" className="text-center text-sd font-semibold text-primary underline-offset-4 hover:underline">
    Volver a iniciar sesión
  </Link>
)

const esquemaEnlace = z.object({ correo: identificador })

function PedirEnlace() {
  const pedir = usePedirEnlaceReactivacion()
  const form = useForm({ resolver: zodResolver(esquemaEnlace), mode: 'onTouched', defaultValues: { correo: '' } })

  if (pedir.isSuccess) {
    // La API contesta 202 exista o no la cuenta, y esté o no dada de baja: no revelamos nada.
    return (
      <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
        <MailCheck className="size-14 text-primary" aria-hidden />
        <h1 className="font-serif text-h2 font-normal">Revisa tu correo</h1>
        <p className="text-muted-foreground">
          Si la cuenta de <strong className="text-foreground">{form.getValues('correo')}</strong> está dada de baja, llegará a su
          correo un enlace para pedir que la reactiven. Vence en 24 horas.
        </p>
        <Button asChild variant="outline">
          <Link to="/ingreso">Volver a iniciar sesión</Link>
        </Button>
      </div>
    )
  }

  return (
    <>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Reactiva tu cuenta</h1>
        <p className="text-muted-foreground">
          Si la administración dio de baja tu cuenta, puedes pedir que la reactiven. Escribe tu correo, CURP o RFC y te mandamos un
          enlace al correo de tu cuenta.
        </p>
      </div>
      <Form {...form}>
        <form
          onSubmit={form.handleSubmit((data) => pedir.mutateAsync({ data }).catch((e) => aplicarErrorApi(form, e)))}
          noValidate
          className="flex flex-col gap-2"
        >
          <Campo control={form.control} name="correo" etiqueta="Correo, CURP o RFC" autoComplete="username" />
          <Button type="submit" className="w-full" disabled={form.formState.isSubmitting}>
            Enviar enlace
          </Button>
        </form>
      </Form>
      <Volver />
      <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
    </>
  )
}

const esquemaSolicitud = z.object({
  motivo: z
    .string()
    .trim()
    .min(10, 'Cuéntanos por qué quieres tu cuenta de vuelta (al menos 10 caracteres)')
    .max(1000, 'Máximo 1000 caracteres'),
})

function Solicitud({ token }: { token: string }) {
  const pedir = usePedirReactivacion()
  const form = useForm({ resolver: zodResolver(esquemaSolicitud), mode: 'onTouched', defaultValues: { motivo: '' } })

  if (pedir.isSuccess) {
    return (
      <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
        <Send className="size-14 text-primary" aria-hidden />
        <h1 className="font-serif text-h2 font-normal">Recibimos tu solicitud</h1>
        <p className="text-muted-foreground">
          La administración del Catastro la revisa y te avisa por correo. Mientras tanto no necesitas hacer nada más.
        </p>
        <Button asChild variant="outline">
          <Link to="/">Ir al inicio</Link>
        </Button>
      </div>
    )
  }

  return (
    <>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Pide que reactiven tu cuenta</h1>
        <p className="text-muted-foreground">
          La administración revisa cada solicitud. Si la aprueba, vuelves a entrar con tu correo y tu contraseña de siempre.
        </p>
      </div>
      <Form {...form}>
        <form
          onSubmit={form.handleSubmit(({ motivo }) =>
            pedir.mutateAsync({ data: { token, motivo } }).catch((e) => aplicarErrorApi(form, e)),
          )}
          noValidate
          className="flex flex-col gap-2"
        >
          <FormField
            control={form.control}
            name="motivo"
            render={({ field }) => (
              <FormItem>
                <FormLabel>¿Por qué quieres tu cuenta de vuelta?</FormLabel>
                <FormControl>
                  <Textarea rows={5} maxLength={1000} {...field} />
                </FormControl>
                <FormDescription>Por ejemplo: me dieron de baja por error y sigo teniendo trámites o predios en el Catastro.</FormDescription>
                <FormMessage />
              </FormItem>
            )}
          />
          <Button type="submit" className="w-full" disabled={form.formState.isSubmitting}>
            Enviar solicitud
          </Button>
        </form>
      </Form>
      <Volver />
      <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
    </>
  )
}
