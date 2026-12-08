import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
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
import { interpretarError } from '@/lib/api/cliente'
import { useConfirmarEfirma, useConfirmarTotp, useIniciarTotp, useRetoEfirma, useSegundoFactor } from '@/lib/api/endpoints/cuentas/cuentas'
import { ConfirmarEfirmaSolicitud } from '@/lib/api/modelos'
import { firmarRetoEfirma } from '@/lib/efirma'
import { codigoTotp } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { consultaSesion } from '@/lib/sesion'

export const Route = createFileRoute('/_publico/segundo-factor')({
  validateSearch: z.object({ volver: z.string().regex(/^\/(?!\/)/).optional().catch(undefined) }),
  head: () => ({ meta: [{ title: 'Verificacion de seguridad - Catastro Coatzacoalcos' }] }),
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
  const retoEfirma = useRetoEfirma()
  const confirmarEfirma = useConfirmarEfirma()
  const [modo, setModo] = useState<'totp' | 'efirma'>('totp')
  const [alta, setAlta] = useState<{ secreto: string; uri: string; qr_png: string }>()
  const [cer, setCer] = useState<File>()
  const [key, setKey] = useState<File>()
  const [errorEfirma, setErrorEfirma] = useState<string>()
  const sesion = useQuery(consultaSesion()).data?.data
  const puedePrimerRegistro = !sesion || sesion.tiene_efirma || sesion.segundo_factor
  const form = useForm<Datos>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { codigo: '' } })

  async function configurar() {
    form.clearErrors()
    setErrorEfirma(undefined)
    try {
      const { data } = await iniciarTotp.mutateAsync()
      form.reset({ codigo: '' })
      setAlta(data)
      iniciarTotp.reset()
    } catch (e) {
      if (aplicarErrorApi(form, e).status === 401) navegar({ to: '/ingreso', search: { volver } })
    }
  }

  async function entrarConEfirma() {
    setErrorEfirma(undefined)
    form.clearErrors()
    if (!puedePrimerRegistro) {
      setErrorEfirma('Primero activa tu app autenticadora (TOTP) para registrar tu e.firma.')
      return
    }
    if (!cer || !key) {
      setErrorEfirma('Selecciona tu certificado (.cer) y tu llave (.key).')
      return
    }
    try {
      const { data: reto } = await retoEfirma.mutateAsync()
      const firmado = await firmarRetoEfirma({ cer, key }, reto.reto)
      const cuerpo = ConfirmarEfirmaSolicitud.safeParse({ reto_id: reto.reto_id, ...firmado })
      if (!cuerpo.success) {
        setErrorEfirma('La respuesta del servidor no tiene el formato esperado.')
        return
      }
      await confirmarEfirma.mutateAsync({ data: cuerpo.data })
    } catch (e) {
      const error = interpretarError(e)
      if (error.status === 401) {
        navegar({ to: '/ingreso', search: { volver } })
        return
      }
      setErrorEfirma(
        error.status === 0 && e instanceof Error
          ? e.message
          : (error.detalle ?? Object.values(error.campos)[0] ?? error.message),
      )
      return
    }
    await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
    navegar({ to: volver ?? '/personal' })
  }

  async function enviar({ codigo }: Datos) {
    try {
      if (alta) await confirmar.mutateAsync({ data: { codigo, secreto: alta.secreto } })
      else await verificar.mutateAsync({ data: { codigo } })
    } catch (e) {
      const error = aplicarErrorApi(form, e)
      // 409 = la cuenta aun no tiene TOTP: se da de alta aqui mismo.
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
    <LayoutAcceso panelAmplio>
      <div className="flex items-start gap-4">
        <ShieldCheck className="size-10 shrink-0 text-primary" aria-hidden />
        <div className="flex flex-col gap-1">
          <h1 className="font-serif text-h2 font-normal">{alta ? 'Activa tu segundo factor' : 'Verificacion de seguridad'}</h1>
          <p className="text-muted-foreground">
            {modo === 'efirma'
              ? 'Usa tu e.firma (certificado .cer y llave .key). La llave privada nunca se envia al servidor.'
              : alta
                ? 'El personal del Ayuntamiento entra con contrasena y un codigo de su app autenticadora.'
                : 'Elige como confirmar tu acceso: codigo TOTP o e.firma.'}
          </p>
        </div>
      </div>

      {!alta && (
        <>
          <div className="flex gap-2">
            <Button type="button" variant={modo === 'totp' ? 'default' : 'outline'} onClick={() => setModo('totp')}>
              Codigo TOTP
            </Button>
            <Button
              type="button"
              variant={modo === 'efirma' ? 'default' : 'outline'}
              onClick={() => setModo('efirma')}
              disabled={!puedePrimerRegistro}
            >
              e.firma
            </Button>
          </div>
          {sesion && !puedePrimerRegistro && (
            <p className="text-sd text-muted-foreground">
              Para registrar tu e.firma por primera vez, primero activa tu app autenticadora (TOTP). Despues podras entrar con e.firma sin el codigo.
            </p>
          )}
        </>
      )}

      {modo === 'totp' && (
        <>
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
                  abrela en tu telefono
                </a>
                .
              </li>
              <li>Escribe abajo el codigo que te muestre.</li>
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
                    <FormLabel>Codigo</FormLabel>
                    <FormControl>
                      <Input
                        inputMode="numeric"
                        autoComplete="one-time-code"
                        maxLength={6}
                        className="font-mono text-sh1 tracking-[0.5em]"
                        {...field}
                      />
                    </FormControl>
                    <FormDescription className="sr-only">6 digitos</FormDescription>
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
        </>
      )}

      {modo === 'efirma' && !alta && (
        <div className="flex flex-col gap-3">
          <ErrorFormulario mensaje={errorEfirma ?? form.formState.errors.root?.message} />
          {[
            { id: 'efirma-cer', extension: '.cer', etiqueta: 'Seleccionar certificado (.cer)', archivo: cer, seleccionar: setCer },
            { id: 'efirma-key', extension: '.key', etiqueta: 'Seleccionar llave privada (.key)', archivo: key, seleccionar: setKey },
          ].map(({ id, extension, etiqueta, archivo, seleccionar }) => (
            <div key={id} className="grid gap-1.5">
              <input id={id} type="file" accept={extension} className="peer sr-only"
                aria-describedby={`${id}-estado`} onChange={(e) => seleccionar(e.target.files?.[0])} />
              <label htmlFor={id} className="flex h-12 w-full cursor-pointer items-center rounded-sm border border-input bg-card px-3 text-sm font-medium text-foreground peer-focus-visible:ring-2 peer-focus-visible:ring-ring">
                {etiqueta}
              </label>
              <p id={`${id}-estado`} className="min-w-0 break-all text-sm text-muted-foreground" aria-live="polite">
                {archivo?.name ?? 'Sin archivo seleccionado'}
              </p>
            </div>
          ))}
          <p className="text-sd text-muted-foreground">La llave se usa solo en tu navegador para firmar un reto; no se envia al servidor. Compatible con llave PKCS8 sin cifrar (demo).</p>
          <Button type="button" className="w-full" onClick={entrarConEfirma} disabled={!puedePrimerRegistro || retoEfirma.isPending || confirmarEfirma.isPending}>
            {retoEfirma.isPending || confirmarEfirma.isPending ? 'Verificando...' : 'Entrar con e.firma'}
          </Button>
        </div>
      )}
    </LayoutAcceso>
  )
}
