import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { ShieldCheck } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { useConfirmarTotp, useIniciarTotp, useSegundoFactor } from '@/lib/api/endpoints/cuentas/cuentas'
import { codigoTotp } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { consultaSesion } from '@/lib/sesion'

export const Route = createFileRoute('/_publico/segundo-factor')({
  validateSearch: z.object({ volver: z.string().regex(/^\/(?!\/)/).optional().catch(undefined) }),
  head: () => ({ meta: [{ title: 'Código de verificación · Catastro Coatzacoalcos' }] }),
  component: SegundoFactor,
})

const esquema = z.object({ codigo: codigoTotp })
type Datos = z.infer<typeof esquema>

function SegundoFactor() {
  const { volver } = Route.useSearch()
  const navegar = useNavigate()
  const queryClient = useQueryClient()
  const verificar = useSegundoFactor()
  const iniciarTotp = useIniciarTotp()
  const confirmar = useConfirmarTotp()
  const [alta, setAlta] = useState<{ secreto: string; uri: string; qr_png: string }>()
  const form = useForm<Datos>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { codigo: '' } })

  async function configurar() {
    form.clearErrors()
    try {
      const { data } = await iniciarTotp.mutateAsync()
      form.reset({ codigo: '' })
      setAlta(data)
      iniciarTotp.reset()
    } catch (e) {
      if (aplicarErrorApi(form, e).status === 401) navegar({ to: '/ingreso', search: { volver } })
    }
  }

  async function enviar({ codigo }: Datos) {
    try {
      if (alta) await confirmar.mutateAsync({ data: { codigo, secreto: alta.secreto } })
      else await verificar.mutateAsync({ data: { codigo } })
    } catch (e) {
      const error = aplicarErrorApi(form, e)
      // 409 = la cuenta aún no tiene TOTP: se da de alta aquí mismo.
      if (error.status === 409 && !alta) {
        await configurar()
      }
      if (error.status === 401) navegar({ to: '/ingreso', search: { volver } })
      return
    }
    await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
    navegar({ to: volver ?? '/personal' })
  }

  return (
    <LayoutAcceso>
      <div className="flex items-start gap-4">
        <ShieldCheck className="size-10 shrink-0 text-primary" aria-hidden />
        <div className="flex flex-col gap-1">
          <h1 className="font-serif text-h2 font-normal">{alta ? 'Activa tu segundo factor' : 'Código de verificación'}</h1>
          <p className="text-muted-foreground">
            {alta
              ? 'El personal del Ayuntamiento entra con contraseña y un código de su app autenticadora.'
              : 'Escribe el código de 6 dígitos de tu app autenticadora.'}
          </p>
        </div>
      </div>
      {alta && (
        <ol className="flex list-decimal flex-col gap-2 rounded-lg bg-secondary p-4 pl-9 text-sd text-secondary-foreground">
          <li>
            Escanea este QR con Google Authenticator, Microsoft Authenticator o una app similar.
            <img
              src={`data:image/png;base64,${alta.qr_png}`}
              alt="QR para configurar la app autenticadora de Catastro"
              className="mx-auto mt-2 size-52 max-w-full object-contain"
            />
          </li>
          <li>
            Agrega una cuenta con esta clave:{' '}
            <code className="break-all font-mono font-semibold">{alta.secreto.match(/.{1,4}/g)?.join(' ')}</code>
            {' '}o{' '}
            <a href={alta.uri} className="font-semibold underline">
              ábrela en tu teléfono
            </a>
            .
          </li>
          <li>Escribe abajo el código que te muestre.</li>
        </ol>
      )}
      <Form {...form}>
        <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
          <ErrorFormulario mensaje={form.formState.errors.root?.message} />
          <FormField
            control={form.control}
            name="codigo"
            render={({ field }) => (
              <FormItem>
                <FormLabel>Código</FormLabel>
                <FormControl>
                  <Input
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    maxLength={6}
                    className="font-mono text-sh1 tracking-[0.5em]"
                    {...field}
                  />
                </FormControl>
                <FormDescription className="sr-only">6 dígitos</FormDescription>
                <FormMessage />
              </FormItem>
            )}
          />
          <Button type="submit" className="w-full" disabled={form.formState.isSubmitting || iniciarTotp.isPending}>
            {alta ? 'Activar y entrar' : 'Verificar'}
          </Button>
          {!alta && (
            <Button type="button" variant="outline" onClick={configurar} disabled={form.formState.isSubmitting || iniciarTotp.isPending}>
              Configurar app autenticadora
            </Button>
          )}
        </form>
      </Form>
    </LayoutAcceso>
  )
}
