import { zodResolver } from '@hookform/resolvers/zod'
import { Link, createFileRoute } from '@tanstack/react-router'
import { CircleCheck } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { useRevalidarConfirmacion } from '@/components/acceso/useRevalidarConfirmacion'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { interpretarError } from '@/lib/api/cliente'
import { useEnviarCodigo, useRestablecer } from '@/lib/api/endpoints/cuentas/cuentas'
import { codigoTotp } from '@/lib/esquemas/comunes'
import { useEspera } from '@/lib/espera'
import { aplicarErrorApi } from '@/lib/formulario'

export const Route = createFileRoute('/_publico/restablecer')({
  validateSearch: z.object({ token: z.string().catch('') }),
  head: () => ({ meta: [{ title: 'Nueva contraseña · Catastro Coatzacoalcos' }] }),
  component: Restablecer,
})

const esquema = z
  .object({
    codigo: codigoTotp,
    contrasena: z.string().min(12, 'Usa al menos 12 caracteres').max(128, 'Máximo 128 caracteres'),
    confirmacion: z.string(),
  })
  .refine((d) => d.contrasena === d.confirmacion, { path: ['confirmacion'], message: 'Las contraseñas no coinciden' })

function Restablecer() {
  const { token } = Route.useSearch()
  const restablecer = useRestablecer()
  // #772: la API espacia los códigos 60 s y dice cuánto falta; el botón se apaga mientras tanto, también al recargar.
  const espera = useEspera(`codigo:${token.slice(0, 16)}`)
  const enviarCodigo = useEnviarCodigo({ mutation: { onSuccess: (r) => espera.esperar(r.data.espera_segundos) } })
  const errorCodigo = enviarCodigo.isError ? interpretarError(enviarCodigo.error) : null
  const avisoCodigo = errorCodigo
    ? (errorCodigo.campos.token ?? errorCodigo.detalle ?? errorCodigo.message)
    : enviarCodigo.data
      ? enviarCodigo.data.data.enviado
        ? 'Te mandamos un código al correo de tu cuenta. Si pides otro, solo sirve el último.'
        : 'Ya te mandamos un código hace poco: revisa tu correo antes de pedir otro.'
      : 'Pide el código; llega al correo de tu cuenta.'
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { codigo: '', contrasena: '', confirmacion: '' } })
  useRevalidarConfirmacion(form, 'contrasena', 'confirmacion')

  if (restablecer.isSuccess) {
    return (
      <LayoutAcceso>
        <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
          <CircleCheck className="size-14 text-primary" aria-hidden />
          <h1 className="font-serif text-h2 font-normal">Contraseña actualizada</h1>
          <p className="text-muted-foreground">Por seguridad cerramos tus otras sesiones.</p>
          <Button asChild>
            <Link to="/ingreso">Iniciar sesión</Link>
          </Button>
        </div>
      </LayoutAcceso>
    )
  }

  return (
    <LayoutAcceso>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Elige una contraseña nueva</h1>
        <p className="text-muted-foreground">Al menos 12 caracteres. Una frase larga es más fácil de recordar.</p>
      </div>
      <Form {...form}>
        <form
          onSubmit={form.handleSubmit(({ codigo, contrasena }) =>
            restablecer.mutateAsync({ data: { codigo, contrasena, token } }).catch((e) => aplicarErrorApi(form, e)),
          )}
          noValidate
          className="flex flex-col gap-2"
        >
          <div className="flex items-end gap-2">
            <div className="flex-1">
              <Campo control={form.control} name="codigo" etiqueta="Código de 6 dígitos" inputMode="numeric" autoComplete="one-time-code" />
            </div>
            <Button
              type="button"
              variant="outline"
              className="mb-6"
              disabled={enviarCodigo.isPending || espera.segundos > 0}
              onClick={() => enviarCodigo.mutate({ data: { token } })}
            >
              {enviarCodigo.isPending ? 'Enviando…' : espera.segundos > 0 ? `Otro en ${espera.texto}` : 'Enviar código'}
            </Button>
          </div>
          <p role={errorCodigo ? 'alert' : 'status'} className="min-h-5 text-sd text-muted-foreground">
            {avisoCodigo}
            {errorCodigo && (errorCodigo.status === 409 || errorCodigo.status === 422) && (
              <>
                {' '}
                <Link to="/recuperar" className="font-semibold text-primary underline underline-offset-4">
                  Pedir un enlace nuevo
                </Link>
              </>
            )}
          </p>
          <Campo control={form.control} name="contrasena" etiqueta="Contraseña nueva" autoComplete="new-password">
            {(p) => <CampoContrasena {...p} />}
          </Campo>
          <Campo control={form.control} name="confirmacion" etiqueta="Repite la contraseña" autoComplete="new-password">
            {(p) => <CampoContrasena {...p} />}
          </Campo>
          <Button type="submit" className="w-full" disabled={form.formState.isSubmitting}>
            Guardar contraseña
          </Button>
          <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
        </form>
      </Form>
    </LayoutAcceso>
  )
}
