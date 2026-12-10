import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { FileKey2, ShieldCheck, Smartphone } from 'lucide-react'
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
import { destinoConSesion } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

export const Route = createFileRoute('/_publico/segundo-factor')({
  validateSearch: z.object({
    volver: z.string().regex(/^\/(?!\/)/).optional().catch(undefined),
    // RF-CTA-08: llegó aquí porque una operación sensible pidió confirmar otra vez el segundo factor.
    motivo: z.literal('reciente').optional().catch(undefined),
  }),
  head: () => ({ meta: [{ title: 'Verificación de seguridad · Catastro Coatzacoalcos' }] }),
  component: SegundoFactor,
})

const esquema = z.object({ codigo: codigoTotp })
type Datos = z.infer<typeof esquema>

const metodos = [
  { id: 'totp', nombre: 'Código TOTP', icono: Smartphone },
  { id: 'efirma', nombre: 'e.firma', icono: FileKey2 },
] as const

function SegundoFactor() {
  const { volver, motivo } = Route.useSearch()
  const navegar = useNavigate()
  const queryClient = useQueryClient()
  const verificar = useSegundoFactor()
  const iniciarTotp = useIniciarTotp()
  const confirmar = useConfirmarTotp()
  const retoEfirma = useRetoEfirma()
  const confirmarEfirma = useConfirmarEfirma()
  const [modo, setModo] = useState<'totp' | 'efirma'>('totp')
  const [alta, setAlta] = useState<{ secreto: string; uri: string; qr_png: string }>()
  const [totpActivo, setTotpActivo] = useState(false)
  const [registrarEfirma, setRegistrarEfirma] = useState(false)
  const [cer, setCer] = useState<File>()
  const [key, setKey] = useState<File>()
  const [errorEfirma, setErrorEfirma] = useState<string>()
  const sesion = useQuery(consultaSesion()).data?.data
  const puedeUsarEfirma = sesion?.tiene_efirma || sesion?.segundo_factor
  const form = useForm<Datos>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { codigo: '' } })

  async function irAlDestino() {
    await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
    const { data: sesionActual } = await queryClient.fetchQuery(consultaSesion())
    const destino = destinoConSesion(sesionActual, volver)
    if (destino.tipo === 'segundo-factor') return navegar({ to: '/segundo-factor', search: { volver: destino.volver } })
    return navegar({ href: destino.href })
  }

  async function configurar() {
    form.clearErrors()
    setErrorEfirma(undefined)
    try {
      const { data } = await iniciarTotp.mutateAsync()
      form.reset({ codigo: '' })
      setAlta(data)
      iniciarTotp.reset()
    } catch (e) {
      if (interpretarError(e).status === 409) {
        setTotpActivo(true)
        return
      }
      if (aplicarErrorApi(form, e).status === 401) navegar({ to: '/ingreso', search: { volver } })
    }
  }

  async function entrarConEfirma() {
    setErrorEfirma(undefined)
    form.clearErrors()
    if (!puedeUsarEfirma) return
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
    await irAlDestino()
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
    if (registrarEfirma) {
      await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
      setAlta(undefined)
      setModo('efirma')
      setRegistrarEfirma(false)
      return
    }
    await irAlDestino()
  }

  return (
    <LayoutAcceso>
      <header className="mx-auto flex w-full max-w-sm items-center gap-3">
        <ShieldCheck className="size-10 shrink-0 text-primary" aria-hidden />
        <h1 className="font-serif text-h2 leading-tight font-normal">{alta ? 'Activa tu segundo factor' : 'Verificación de seguridad'}</h1>
      </header>

      <div className="mx-auto flex w-full max-w-sm flex-col gap-4">
        {!alta && motivo === 'reciente' && (
          <p role="status" className="rounded-lg bg-secondary p-4 text-sd text-secondary-foreground">
            Por seguridad, firmar, autorizar, cambiar roles o cancelar recibos pide confirmar tu identidad si pasaron más de 30 minutos. Confírmala y vuelve a intentar la operación.
          </p>
        )}
        {!alta && (
          <div role="group" aria-label="Método de verificación"
            className="grid grid-cols-2 gap-1 rounded-xl bg-muted p-1">
            {metodos.map(({ id, nombre, icono: Icono }) => (
              <Button key={id} type="button" variant={modo === id ? 'default' : 'ghost'} aria-pressed={modo === id}
                onClick={() => setModo(id)}
                className="h-12 min-w-0 px-2 text-sm has-[>svg]:px-2">
                <Icono aria-hidden className="hidden size-4 shrink-0 min-[380px]:block" /> {nombre}
              </Button>
            ))}
          </div>
        )}

        {modo === 'totp' && (
          <>
            {!alta && (
              <p role="status" className="text-sd text-muted-foreground">
                {totpActivo
                  ? 'Tu app autenticadora ya está configurada. Abre la app e ingresa el código actual de seis dígitos.'
                  : 'Ingresa el código de seis dígitos de tu app autenticadora.'}
              </p>
            )}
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
                {!alta && !totpActivo && (
                  <Button type="button" variant="outline" onClick={configurar} disabled={form.formState.isSubmitting || iniciarTotp.isPending}>
                    Configurar app autenticadora
                  </Button>
                )}
                <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
              </form>
            </Form>
          </>
        )}

        {modo === 'efirma' && !alta && !puedeUsarEfirma && (
          <div className="grid gap-3 rounded-lg border bg-muted p-4 text-sd">
            <p>Para registrar tu e.firma por primera vez, confirma el acceso con el código de tu app autenticadora. Si ya está configurada, usa el código que muestra ahora.</p>
            <Button type="button" variant="outline" onClick={() => {
              setRegistrarEfirma(true)
              setModo('totp')
            }}>Usar código TOTP</Button>
          </div>
        )}

        {modo === 'efirma' && !alta && puedeUsarEfirma && (
          <div className="flex flex-col gap-4">
            <p className="text-sd text-muted-foreground">Selecciona tu certificado y tu llave para confirmar el acceso.</p>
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
            <p className="text-sd text-muted-foreground">Tu navegador usa la llave para firmar el reto localmente. Para la demostración, usa la llave de prueba.</p>
            <Button type="button" className="w-full" onClick={entrarConEfirma} disabled={retoEfirma.isPending || confirmarEfirma.isPending}>
              {retoEfirma.isPending || confirmarEfirma.isPending ? 'Verificando...' : 'Entrar con e.firma'}
            </Button>
            <ErrorFormulario className="min-h-0 empty:hidden" mensaje={errorEfirma ?? form.formState.errors.root?.message} />
          </div>
        )}
      </div>
    </LayoutAcceso>
  )
}
