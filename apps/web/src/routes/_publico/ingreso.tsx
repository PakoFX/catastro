import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute, useNavigate } from '@tanstack/react-router'
import { Lock } from 'lucide-react'
import { useEffect, useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { CrearCuenta } from '@/components/acceso/CrearCuenta'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { ReenviarEnlace } from '@/components/acceso/ReenviarEnlace'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { useIniciarSesion } from '@/lib/api/endpoints/cuentas/cuentas'
import { IniciarSesionBody } from '@/lib/api/modelos'
import { identificador } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { MAX_INTENTOS, MINUTOS_BLOQUEO, conFallo, cuentaRegresiva, estadoIntentos, guardarIntentos, leerIntentos, sinFallos } from '@/lib/intentos-ingreso'
import { consultaSesion } from '@/lib/sesion'
import { destinoConSesion } from '@/lib/roles'
import { saltarSiHaySesion } from '@/lib/sesion-guardia'

// Solo rutas internas: un `?volver=https://otro.sitio` no redirige fuera.
const busqueda = z.object({ volver: z.string().regex(/^\/(?!\/)/).optional().catch(undefined) })

export const Route = createFileRoute('/_publico/ingreso')({
  validateSearch: busqueda,
  // Con sesión abierta no se muestra el formulario: se va a `volver` o al inicio del rol.
  beforeLoad: ({ context, search }) => saltarSiHaySesion(context.queryClient, search.volver),
  head: () => ({ meta: [{ title: 'Iniciar sesión · Catastro Coatzacoalcos' }] }),
  component: Ingreso,
})

const esquema = IniciarSesionBody.extend({
  correo: identificador,
  contrasena: z.string().min(1, 'Escribe tu contraseña'),
})
type Datos = z.infer<typeof esquema>

function Ingreso() {
  const { volver } = Route.useSearch()
  const navegar = useNavigate()
  const queryClient = useQueryClient()
  const iniciar = useIniciarSesion()
  // #592: la API solo dice que la cuenta está dada de baja a quien ya dio la contraseña correcta.
  const [dadaDeBaja, setDadaDeBaja] = useState(false)
  // #622: igual con la que nunca confirmó su correo: aquí mismo puede pedir otro enlace.
  const [porVerificar, setPorVerificar] = useState<string | null>(null)
  const form = useForm<Datos>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { correo: '', contrasena: '' } })
  // Intentos que quedan con lo escrito en «Correo, CURP o RFC» (lib/intentos-ingreso: la API no lo dice).
  const [intentos, setIntentos] = useState(leerIntentos)
  const [ahora, setAhora] = useState(Date.now)
  const identificadorEscrito = form.watch('correo')
  const { restantes, bloqueadaHasta } = estadoIntentos(intentos, identificadorEscrito, ahora)
  // Mientras está bloqueada, el reloj avanza cada segundo: el botón cuenta lo que falta y se libera a su hora.
  useEffect(() => {
    if (bloqueadaHasta === null) return
    const reloj = setInterval(() => setAhora(Date.now()), 1000)
    return () => clearInterval(reloj)
  }, [bloqueadaHasta])

  async function enviar(datos: Datos) {
    setDadaDeBaja(false)
    setPorVerificar(null)
    try {
      await iniciar.mutateAsync({ data: datos })
    } catch (e) {
      const momento = Date.now()
      const error = aplicarErrorApi(form, e)
      if (error.status === 403 && /dada de baja/i.test(error.detalle ?? '')) {
        setDadaDeBaja(true)
        form.setError('root', { message: 'La administración dio de baja esta cuenta.' })
      }
      if (error.status === 403 && /verifica tu correo/i.test(error.detalle ?? '')) {
        setPorVerificar(datos.correo.includes('@') ? datos.correo : '')
        form.setError('root', { message: 'Confirma tu correo antes de iniciar sesión. Si ya no tienes el enlace, pide otro.' })
      }
      if (error.status === 401) {
        form.clearErrors('root')
        // La API no distingue una cuenta bloqueada de datos incorrectos (RF-CTA-10): la cuenta de intentos la lleva la pantalla.
        const nuevos = conFallo(intentos, datos.correo, momento)
        guardarIntentos(nuevos)
        setIntentos(nuevos)
        setAhora(momento)
        const quedan = estadoIntentos(nuevos, datos.correo, momento).restantes
        if (quedan > 0) {
          form.setError(
            'contrasena',
            {
              // #621: si otra cuenta declaró la misma CURP o RFC, solo se entra con el correo. Se dice siempre, exista o no.
              // Cuántos intentos quedan lo dice la línea junto al botón.
              message: 'Los datos de acceso no coinciden.' + (datos.correo.includes('@') ? '' : ' Si entras con tu CURP o RFC, prueba con tu correo.'),
            },
            { shouldFocus: true },
          )
        }
      }
      return
    }
    const limpios = sinFallos(intentos, datos.correo)
    guardarIntentos(limpios)
    setIntentos(limpios)
    await queryClient.invalidateQueries({ queryKey: consultaSesion().queryKey })
    const { data: sesion } = await queryClient.fetchQuery(consultaSesion())
    const destino = destinoConSesion(sesion, volver)
    // #1132: el ingreso ocupa el lugar de la página que lo pidió; así «Regresar» vuelve a la de antes y no a este formulario.
    if (destino.tipo === 'segundo-factor') return navegar({ to: '/segundo-factor', search: { volver: destino.volver }, replace: true })
    return navegar({ href: destino.href, replace: true })
  }

  return (
    <LayoutAcceso>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Te damos la bienvenida</h1>
        <p className="text-muted-foreground">Usa tu correo, CURP o RFC junto con tu contraseña.</p>
      </div>
      <Form {...form}>
        <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
          <FormField
            control={form.control}
            name="correo"
            render={({ field }) => (
              <FormItem>
                <FormLabel>Correo, CURP o RFC</FormLabel>
                <FormControl>
                  <Input autoComplete="username" autoCapitalize="none" spellCheck={false} {...field} />
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />
          <FormField
            control={form.control}
            name="contrasena"
            render={({ field }) => (
              <FormItem>
                <FormLabel>Contraseña</FormLabel>
                <FormControl>
                  <CampoContrasena autoComplete="current-password" {...field} />
                </FormControl>
                <FormMessage />
              </FormItem>
            )}
          />
          <div className="flex flex-wrap items-center justify-between gap-x-3 text-sd">
            <Link to="/recuperar" className="font-semibold text-primary underline-offset-4 hover:underline">
              ¿Olvidaste tu contraseña?
            </Link>
            <CrearCuenta etiqueta="Crear cuenta" variante="link" className="text-sd [&:has(>svg)]:px-0" />
          </div>
          <p className="mt-2 text-sd text-muted-foreground">
            Al iniciar sesión aceptas el{' '}
            <Link to="/privacidad" className="text-primary underline">
              aviso de privacidad
            </Link>
            . Tus datos se usan solo para trámites catastrales.
          </p>
          {bloqueadaHasta !== null ? (
            // Texto fijo para el lector de pantalla; la cuenta regresiva va en el botón, que no se anuncia a cada segundo.
            // La hora, en la de Coatzacoalcos, como el correo que avisa del bloqueo.
            <p role="alert" className="mt-2 rounded-md border border-destructive/40 bg-destructive/10 p-3 text-sd text-destructive">
              <span className="font-semibold">Ya no puedes intentar con esta cuenta.</span> Por seguridad se bloqueó {MINUTOS_BLOQUEO} minutos y
              a su correo le llegó un aviso. Podrás volver a intentar a las {new Date(bloqueadaHasta).toLocaleTimeString('es-MX', { hour: 'numeric', minute: '2-digit', timeZone: 'America/Mexico_City' }).replace(/\.$/, '')}.
            </p>
          ) : restantes < MAX_INTENTOS && (
            <p className="mt-2 text-sd font-semibold text-destructive">
              {restantes === 1 ? 'Te queda 1 intento' : `Te quedan ${restantes} intentos`} antes de que la cuenta se bloquee {MINUTOS_BLOQUEO} minutos.
            </p>
          )}
          <Button type="submit" className="mt-2 w-full" disabled={form.formState.isSubmitting || bloqueadaHasta !== null}>
            {bloqueadaHasta !== null ? (
              <>
                <Lock aria-hidden />
                Bloqueada · <span className="font-mono tabular-nums">{cuentaRegresiva(bloqueadaHasta - ahora)}</span>
              </>
            ) : form.formState.isSubmitting ? 'Entrando…' : 'Iniciar sesión'}
          </Button>
        </form>
      </Form>
      <p className="border-t pt-4 text-center text-sd text-muted-foreground">
        ¿Trabajas en el Ayuntamiento? Entra con tu correo institucional; te pediremos tu código de verificación.
      </p>
      <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
      {porVerificar !== null && <ReenviarEnlace correoInicial={porVerificar} />}
      {dadaDeBaja && (
        <Button asChild variant="outline">
          <Link to="/reactivar-cuenta" search={{ token: '' }}>
            Pedir que reactiven mi cuenta
          </Link>
        </Button>
      )}
    </LayoutAcceso>
  )
}
