import { zodResolver } from '@hookform/resolvers/zod'
import { Link, createFileRoute } from '@tanstack/react-router'
import { MailCheck } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { useRegistrar } from '@/lib/api/endpoints/cuentas/cuentas'
import { RegistrarBody } from '@/lib/api/modelos'
import { celular, correo, curp, rfc } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

export const Route = createFileRoute('/_publico/registro')({
  head: () => ({ meta: [{ title: 'Crear cuenta · Catastro Coatzacoalcos' }] }),
  component: Registro,
})

const obligatorio = (campo: string) => z.string().trim().min(1, `Escribe tu ${campo}`)

const esquema = RegistrarBody.extend({
  curp,
  nombre: obligatorio('nombre'),
  primer_apellido: obligatorio('primer apellido'),
  segundo_apellido: z.string().trim().optional(),
  correo,
  celular,
  contrasena: z.string().min(12, 'Usa al menos 12 caracteres').max(128, 'Máximo 128 caracteres'),
  rfc: rfc.or(z.literal('')).optional(),
  aviso: z.literal(true, 'Necesitamos que aceptes el aviso de privacidad'),
})
type Datos = z.input<typeof esquema>

function Registro() {
  const registrar = useRegistrar()
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { curp: '', nombre: '', primer_apellido: '', segundo_apellido: '', correo: '', celular: '', contrasena: '', rfc: '' },
  })

  async function enviar({ aviso: _, rfc, segundo_apellido, ...datos }: z.output<typeof esquema>) {
    try {
      await registrar.mutateAsync({ data: { ...datos, rfc: rfc || null, segundo_apellido: segundo_apellido || null } })
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  if (registrar.isSuccess) {
    return (
      <LayoutAcceso>
        <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
          <MailCheck className="size-14 text-primary" aria-hidden />
          <h1 className="font-serif text-h2 font-normal">Revisa tu correo</h1>
          <p className="text-muted-foreground">
            Te enviamos un enlace a <strong className="text-foreground">{form.getValues('correo')}</strong> para confirmar tu
            cuenta. Vence en 24 horas.
          </p>
          <Button asChild variant="outline">
            <Link to="/ingreso">Ir a iniciar sesión</Link>
          </Button>
        </div>
      </LayoutAcceso>
    )
  }

  const c = form.control
  return (
    <LayoutAcceso>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Tu cuenta catastral</h1>
        <p className="text-muted-foreground">Ten a la mano tu CURP, un correo y un celular que uses.</p>
      </div>
      <Form {...form}>
        <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
          <ErrorFormulario mensaje={form.formState.errors.root?.message} />
          <Campo control={c} name="curp" etiqueta="CURP" className="font-mono uppercase" autoComplete="off" maxLength={18} />
          <Campo control={c} name="nombre" etiqueta="Nombre(s)" autoComplete="given-name" />
          <div className="grid gap-x-4 sm:grid-cols-2">
            <Campo control={c} name="primer_apellido" etiqueta="Primer apellido" autoComplete="family-name" />
            <Campo control={c} name="segundo_apellido" etiqueta="Segundo apellido" opcional autoComplete="additional-name" />
          </div>
          <Campo control={c} name="correo" etiqueta="Correo electrónico" type="email" autoComplete="email" inputMode="email" />
          <Campo
            control={c}
            name="celular"
            etiqueta="Celular"
            type="tel"
            autoComplete="tel-national"
            ayuda="10 dígitos. Te enviaremos avisos de tus trámites."
          />
          <Campo control={c} name="contrasena" etiqueta="Contraseña" autoComplete="new-password" ayuda="Al menos 12 caracteres.">
            {(p) => <CampoContrasena {...p} />}
          </Campo>
          <Campo control={c} name="rfc" etiqueta="RFC" opcional className="font-mono uppercase" maxLength={13} />
          <FormField
            control={c}
            name="aviso"
            render={({ field }) => (
              <FormItem>
                <div className="flex items-start gap-3">
                  <FormControl>
                    <input
                      type="checkbox"
                      checked={field.value === true}
                      onChange={(e) => field.onChange(e.target.checked)}
                      onBlur={field.onBlur}
                      ref={field.ref}
                      className="mt-0.5 size-5 shrink-0 accent-primary"
                    />
                  </FormControl>
                  <FormLabel className="font-normal">
                    Acepto el aviso de privacidad y el uso de mis datos para trámites catastrales
                  </FormLabel>
                </div>
                <FormMessage />
              </FormItem>
            )}
          />
          <Button type="submit" className="mt-2 w-full" disabled={form.formState.isSubmitting}>
            {form.formState.isSubmitting ? 'Creando cuenta…' : 'Crear cuenta'}
          </Button>
        </form>
      </Form>
      <p className="text-center text-sd text-muted-foreground">
        ¿Ya tienes cuenta?{' '}
        <Link to="/ingreso" className="font-semibold text-primary underline-offset-4 hover:underline">
          Inicia sesión
        </Link>
      </p>
    </LayoutAcceso>
  )
}
