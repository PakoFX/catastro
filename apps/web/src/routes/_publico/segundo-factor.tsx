import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { KeyRound, ShieldCheck, Smartphone } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { CodigosRecuperacion, POCOS_CODIGOS } from '@/components/acceso/CodigosRecuperacion'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { interpretarError } from '@/lib/api/cliente'
import { useConfirmarTotp, useIniciarTotp, useQuitarTotp, useRegenerarCodigosRecuperacion, useSegundoFactor } from '@/lib/api/endpoints/cuentas/cuentas'
import { CodigosRecuperacionNuevos } from '@/lib/api/modelos'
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

/** RF-CTA-15 (#889): un código de recuperación, con o sin guion. La API revisa si es de la cuenta y si ya se usó. */
const esquemaRecuperacion = z.object({
  codigo: z.string().trim().regex(/^[2-9a-hj-np-z]{4}[\s-]?[2-9a-hj-np-z]{4}$/i, 'Escribe uno de tus códigos de recuperación, como 7K3M-QX9P'),
})

/** Después de verificar: si entró con un código de recuperación o le quedan pocos, se le dice antes de seguir. */
type Aviso = { usado: boolean; restantes: number }

function SegundoFactor() {
  const { volver, motivo } = Route.useSearch()
  const navegar = useNavigate()
  const queryClient = useQueryClient()
  const verificar = useSegundoFactor()
  const iniciarTotp = useIniciarTotp()
  const confirmar = useConfirmarTotp()
  const quitarTotp = useQuitarTotp()
  const regenerar = useRegenerarCodigosRecuperacion()
  const [recuperacion, setRecuperacion] = useState(false)
  const [codigosNuevos, setCodigosNuevos] = useState<string[]>()
  const [aviso, setAviso] = useState<Aviso>()
  const [errorAviso, setErrorAviso] = useState<string>()
  const [alta, setAlta] = useState<{ secreto: string; uri: string; qr_png: string }>()
  const [totpActivo, setTotpActivo] = useState(false)
  const sesion = useQuery(consultaSesion()).data?.data
  // #979: `codigos_recuperacion` es null solo si la cuenta no tiene app autenticadora. Así se sabe antes de pedir un código.
  const sinTotp = !!sesion && sesion.codigos_recuperacion == null && !totpActivo
  const conTotp = totpActivo || (!!sesion && sesion.codigos_recuperacion != null)
  const vinculacionIniciada = useRef(false)
  const form = useForm<Datos>({
    resolver: (valores, contexto, opciones) => zodResolver(recuperacion ? esquemaRecuperacion : esquema)(valores, contexto, opciones),
    mode: 'onTouched',
    defaultValues: { codigo: '' },
  })

  function cambiarARecuperacion(si: boolean) {
    setRecuperacion(si)
    form.reset({ codigo: '' })
  }

  /** Los códigos que devolvió la API (Zod en la frontera); sin forma válida, se avisa en lugar de mostrar algo roto. */
  function mostrarCodigos(datos: unknown) {
    const codigos = CodigosRecuperacionNuevos.safeParse(datos)
    if (!codigos.success) {
      setErrorAviso('La respuesta del servidor no tiene el formato esperado.')
      form.setError('root', { message: 'La respuesta del servidor no tiene el formato esperado.' })
      return
    }
    setAviso(undefined)
    setCodigosNuevos(codigos.data.codigos)
  }

  /** Tras guardar los códigos o leer el aviso, a su destino. */
  async function continuar() {
    setAviso(undefined)
    setCodigosNuevos(undefined)
    setErrorAviso(undefined)
    await irAlDestino()
  }

  /** RF-CTA-15: si usó un código de recuperación o le quedan pocos, se le dice; si no, sigue. */
  async function despuesDeVerificar(usoCodigo: boolean) {
    await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
    const { data: actual } = await queryClient.fetchQuery(consultaSesion())
    const restantes = actual.codigos_recuperacion
    if (usoCodigo || (restantes != null && restantes <= POCOS_CODIGOS)) {
      setAviso({ usado: usoCodigo, restantes: restantes ?? 0 })
      return
    }
    await continuar()
  }

  async function generarCodigos() {
    setErrorAviso(undefined)
    try {
      mostrarCodigos((await regenerar.mutateAsync()).data)
    } catch (e) {
      const error = interpretarError(e)
      setErrorAviso(error.detalle ?? error.message)
    }
  }

  /** Perdió la app: se quita la vieja con sus códigos y se configura otra, que trae códigos nuevos. */
  async function reconfigurar() {
    setErrorAviso(undefined)
    try {
      await quitarTotp.mutateAsync()
    } catch (e) {
      const error = interpretarError(e)
      setErrorAviso(error.detalle ?? error.message)
      return
    }
    setAviso(undefined)
    setTotpActivo(false)
    cambiarARecuperacion(false)
    await configurar()
  }

  async function irAlDestino() {
    await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
    const { data: sesionActual } = await queryClient.fetchQuery(consultaSesion())
    const destino = destinoConSesion(sesionActual, volver)
    // #1132: el ingreso ocupa el lugar de la página que lo pidió; así «Regresar» vuelve a la de antes y no a este formulario.
    if (destino.tipo === 'segundo-factor') return navegar({ to: '/segundo-factor', search: { volver: destino.volver }, replace: true })
    return navegar({ href: destino.href, replace: true })
  }

  async function configurar() {
    form.clearErrors()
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

  // #979: sin app autenticadora no hay código que pedir; se abre la vinculación (QR y código de confirmación).
  useEffect(() => {
    if (!sinTotp || alta || vinculacionIniciada.current) return
    vinculacionIniciada.current = true
    void configurar()
  })

  async function enviar({ codigo }: Datos) {
    let activada: unknown
    try {
      if (alta) activada = (await confirmar.mutateAsync({ data: { codigo, secreto: alta.secreto } })).data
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
    if (alta) {
      // RF-CTA-15: la app quedó activa; antes de seguir, sus códigos de recuperación (solo esta vez).
      setAlta(undefined)
      form.reset({ codigo: '' })
      mostrarCodigos(activada)
      return
    }
    await despuesDeVerificar(recuperacion)
  }

  return (
    <LayoutAcceso compacto>
      <header className="flex w-full items-center gap-3">
        <ShieldCheck className="size-10 shrink-0 text-primary" aria-hidden />
        <h1 className="font-serif text-h2 leading-tight font-normal">
          {codigosNuevos ? 'Códigos de recuperación' : alta ? 'Activa tu segundo factor' : 'Verificación de seguridad'}
        </h1>
      </header>

      {codigosNuevos && (
        <div className="flex w-full flex-col gap-4">
          <CodigosRecuperacion codigos={codigosNuevos} onContinuar={continuar} />
        </div>
      )}

      {!codigosNuevos && aviso && (
        <div className="flex w-full flex-col gap-4">
          <div role="status" className="flex flex-col gap-1 rounded-lg bg-secondary p-4 text-sd text-secondary-foreground">
            <p className="font-semibold">
              {aviso.usado
                ? 'Entraste con un código de recuperación'
                : aviso.restantes === 0
                  ? 'Aún no tienes códigos de recuperación'
                  : `Te ${aviso.restantes === 1 ? 'queda 1 código' : `quedan ${aviso.restantes} códigos`} de recuperación`}
            </p>
            <p>
              {aviso.usado
                ? `Te ${aviso.restantes === 1 ? 'queda 1 código' : `quedan ${aviso.restantes} códigos`}. Si perdiste tu app autenticadora, configúrala otra vez; trae códigos nuevos.`
                : 'Con ellos entras si pierdes tu app autenticadora. Genera otros ahora; los que tengas dejarán de servir.'}
            </p>
          </div>
          {aviso.usado && (
            <Button type="button" onClick={reconfigurar} disabled={quitarTotp.isPending || iniciarTotp.isPending}>
              Volver a configurar mi app autenticadora
            </Button>
          )}
          <Button type="button" variant={aviso.usado ? 'outline' : 'default'} onClick={generarCodigos} disabled={regenerar.isPending}>
            {aviso.usado ? 'Generar códigos nuevos' : 'Generar códigos'}
          </Button>
          <Button type="button" variant="ghost" onClick={continuar}>
            {aviso.usado ? 'Seguir sin cambiar nada' : 'Ahora no'}
          </Button>
          <ErrorFormulario className="min-h-0 empty:hidden" mensaje={errorAviso} />
        </div>
      )}

      {!codigosNuevos && !aviso && (
        <div className="flex w-full flex-col gap-4">
          {!alta && motivo === 'reciente' && (
            <p role="status" className="rounded-lg bg-secondary p-4 text-sd text-secondary-foreground">
              Por seguridad, firmar, autorizar, cambiar roles o cancelar recibos pide confirmar tu identidad si pasaron más de 30 minutos. Confírmala y vuelve a intentar la operación.
            </p>
          )}
          {/* #1137: el segundo factor es solo el código de la app autenticadora (o uno de recuperación). */}
              {!alta && (
                <p role="status" className="text-sd text-muted-foreground">
                  {sinTotp
                    ? 'Aún no vinculas una app autenticadora. Vincúlala para continuar: escaneas un QR y escribes el código que te muestre.'
                    : recuperacion
                      ? 'Escribe uno de los códigos de recuperación que guardaste al activar tu app autenticadora. Cada uno sirve una sola vez.'
                      : totpActivo
                        ? 'Tu app autenticadora ya está configurada. Abre la app e ingresa el código actual de seis dígitos.'
                        : 'Ingresa el código de seis dígitos de tu app autenticadora.'}
                </p>
              )}
              {!alta && sinTotp && (
                <>
                  <Button type="button" onClick={configurar} disabled={iniciarTotp.isPending}>
                    {iniciarTotp.isPending ? 'Preparando el QR…' : 'Vincular app autenticadora'}
                  </Button>
                  <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
                </>
              )}
              {/* En el alta, el QR a la izquierda y el código a la derecha: la tarjeta se usa completa. */}
              <div className={alta ? 'grid gap-6 md:grid-cols-2 md:items-start' : 'contents'}>
              {alta && (
                <ol className="flex list-decimal flex-col gap-2 rounded-lg bg-secondary p-4 pl-9 text-b1 text-secondary-foreground">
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
                  <li>Escribe el código que te muestre.</li>
                </ol>
              )}
              {(alta || !sinTotp) && <Form {...form}>
                <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
                  <FormField
                    control={form.control}
                    name="codigo"
                    render={({ field }) => (
                      <FormItem>
                        <FormLabel>{recuperacion ? 'Código de recuperación' : 'Código'}</FormLabel>
                        <FormControl>
                          {recuperacion ? (
                            <Input enviarConEnter autoComplete="off" autoCapitalize="characters" spellCheck={false} maxLength={11}
                              className="font-mono text-sh1 tracking-widest uppercase" {...field} />
                          ) : (
                            <Input
                              enviarConEnter
                              inputMode="numeric"
                              autoComplete="one-time-code"
                              maxLength={6}
                              className="font-mono text-sh1 tracking-[0.5em]"
                              {...field}
                            />
                          )}
                        </FormControl>
                        <FormDescription className="sr-only">{recuperacion ? 'Ocho letras y números, como 7K3M-QX9P' : '6 dígitos'}</FormDescription>
                        <FormMessage />
                      </FormItem>
                    )}
                  />
                  <Button type="submit" className="w-full" disabled={form.formState.isSubmitting || iniciarTotp.isPending}>
                    {alta ? 'Activar y entrar' : 'Verificar'}
                  </Button>
                  {!alta && !conTotp && !recuperacion && (
                    <Button type="button" variant="outline" onClick={configurar} disabled={form.formState.isSubmitting || iniciarTotp.isPending}>
                      Configurar app autenticadora
                    </Button>
                  )}
                  {!alta && (
                    <div className="mt-4 flex flex-col items-center">
                      {/* Antes del enlace, para quien no tiene a la mano su app autenticadora. */}
                      {!recuperacion && <p className="text-sd text-muted-foreground">¿No puedes acceder a tu app autenticadora?</p>}
                      <Button type="button" variant="link" onClick={() => cambiarARecuperacion(!recuperacion)}>
                        {recuperacion ? <Smartphone aria-hidden /> : <KeyRound aria-hidden />}
                        {recuperacion ? 'Usar el código de mi app autenticadora' : 'Usar un código de recuperación'}
                      </Button>
                    </div>
                  )}
                  <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
                </form>
              </Form>}
              </div>
        </div>
      )}
    </LayoutAcceso>
  )
}
