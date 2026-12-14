import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { zodResolver } from '@hookform/resolvers/zod'
import { Link, createFileRoute } from '@tanstack/react-router'
import { AlertTriangle, ArrowRight, Building2, CircleCheck, CircleX, FileCheck2, MailCheck, User } from 'lucide-react'
import { useEffect, useId, useState } from 'react'
import { useForm, useWatch, type Control } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { ReenviarEnlace } from '@/components/acceso/ReenviarEnlace'
import { useRevalidarConfirmacion } from '@/components/acceso/useRevalidarConfirmacion'
import { Button } from '@/components/ui/button'
import { DialogoIne } from '@/components/tramites/SubirIne'
import { Form, FormControl, FormDescription, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { useRegistrar, useSubirIneRegistro } from '@/lib/api/endpoints/cuentas/cuentas'
import { celular, contrasenaNueva, correo, curp, nombre, rfc } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { saltarSiHaySesion } from '@/lib/sesion-guardia'
import { cn } from '@/lib/utils'

export const Route = createFileRoute('/_publico/registro')({
  validateSearch: z.object({ tipo: z.enum(['fisica', 'moral']).optional().catch(undefined) }),
  // Con sesión abierta no se crea otra cuenta: se va al inicio del rol.
  beforeLoad: ({ context }) => saltarSiHaySesion(context.queryClient),
  head: () => ({ meta: [{ title: 'Crear cuenta · Catastro Coatzacoalcos' }] }),
  component: Registro,
})

const obligatorio = (campo: string) => nombre(100).min(1, `Escribe tu ${campo}`)

const rfcMoral = z
  .string()
  .trim()
  .toUpperCase()
  .regex(/^[A-ZÑ&]{3}\d{6}[A-Z\d]{3}$/, 'El RFC de persona moral debe tener 12 caracteres (ej. IGO890101AB1)')

const baseCampos = {
  correo,
  celular,
  contrasena: contrasenaNueva,
  confirmar_contrasena: z.string().min(1, 'Confirma tu contraseña'),
  aviso: z.literal(true, 'Necesitamos que aceptes la declaratoria legal'),
  // #966: la INE se pide al crear la cuenta; se sube enseguida con el token que devuelve el registro.
  ine: z.instanceof(File, { error: 'Sube tu INE' }),
}

const esquemaFisica = z.object({
  tipo_persona: z.literal('fisica'),
  razon_social: z.string().nullish(),
  nombre: obligatorio('nombre'),
  primer_apellido: obligatorio('primer apellido'),
  segundo_apellido: nombre(100).optional(),
  curp,
  rfc: rfc.or(z.literal('')).optional(),
  ...baseCampos,
})

const esquemaMoral = z.object({
  tipo_persona: z.literal('moral'),
  razon_social: nombre(200).min(1, 'Escribe la razón social'),
  rfc: rfcMoral,
  nombre: obligatorio('nombre del representante legal'),
  primer_apellido: obligatorio('primer apellido del representante legal'),
  segundo_apellido: nombre(100).optional(),
  curp,
  ...baseCampos,
})

const NO_COINCIDEN = 'Las contraseñas no coinciden'

const esquema = z
  .discriminatedUnion('tipo_persona', [esquemaFisica, esquemaMoral])
  .refine((data) => data.contrasena === data.confirmar_contrasena, {
    message: NO_COINCIDEN,
    path: ['confirmar_contrasena'],
  })

type Datos = z.input<typeof esquema>

function ConfirmacionContrasena({ control }: { control: Control<Datos> }) {
  const contrasena = useWatch({ control, name: 'contrasena' })
  const avisoId = useId()

  return (
    <FormField
      control={control}
      name="confirmar_contrasena"
      render={({ field, fieldState }) => {
        const coinciden = Boolean(contrasena && contrasena === field.value)
        const distintas = Boolean(contrasena && field.value && !coinciden)
        const error = fieldState.error?.message
        const errorVigente = coinciden && error === NO_COINCIDEN ? undefined : error
        const aviso = errorVigente ?? (distintas ? NO_COINCIDEN : undefined)
        const exito = coinciden && !aviso
        const Icono = exito ? CircleCheck : CircleX

        return (
          <FormItem>
            <FormLabel>Confirmar contraseña</FormLabel>
            <FormControl aria-describedby={avisoId} aria-invalid={!!aviso}>
              <CampoContrasena {...field} placeholder="Repite tu contraseña" autoComplete="new-password" />
            </FormControl>
            <p id={avisoId} role="status" className={cn('flex min-h-[19px] items-center gap-1.5 text-sd', exito ? 'text-success-fg' : 'text-destructive')}>
              {(exito || aviso) && <Icono className="size-4 shrink-0" aria-hidden />}
              {exito ? 'Las contraseñas coinciden' : aviso}
            </p>
          </FormItem>
        )
      }}
    />
  )
}

/** #966: la INE del registro. Se elige aquí y se sube al crear la cuenta. */
function CampoIne({ control, moral }: { control: Control<Datos>; moral: boolean }) {
  return (
    <FormField
      control={control}
      name="ine"
      render={({ field }) => (
        <FormItem>
          <FormLabel>{moral ? 'INE del representante legal' : 'Tu INE'}</FormLabel>
          <FormDescription>
            Los dos lados: dos fotos o un PDF, hasta 15 MB. El Gestor la revisa para validar {moral ? 'la cuenta' : 'tu identidad'}.
          </FormDescription>
          <div className="flex flex-wrap items-center gap-3">
            {field.value instanceof File && (
              <span className="flex min-w-0 items-center gap-1.5 text-sd">
                <FileCheck2 className="size-4 shrink-0 text-success-fg" aria-hidden />
                <span className="truncate">{field.value.name}</span>
              </span>
            )}
            <DialogoIne
              nombre={moral ? 'INE del representante legal' : 'INE'}
              etiqueta={field.value instanceof File ? 'Cambiar INE' : 'Agregar INE'}
              reemplazo={field.value instanceof File}
              ocupado={false}
              subir={async (archivo) => {
                field.onChange(archivo)
                return true
              }}
            />
          </div>
          <FormMessage />
        </FormItem>
      )}
    />
  )
}

/** #772: a qué correo se mandó el enlace; así «Revisa tu correo» sigue ahí si se recarga la página. */
const CLAVE_ENVIADO = 'catastro:registro-enviado'
const leerEnviado = () => {
  try {
    return sessionStorage.getItem(CLAVE_ENVIADO)
  } catch {
    return null
  }
}

export function Registro() {
  const { tipo } = Route.useSearch()
  const [enviadoAntes, setEnviadoAntes] = useState(leerEnviado)
  // #966: si la INE no se pudo guardar, la cuenta ya existe y la sube en «Mi identidad» al iniciar sesión.
  const [ineGuardada, setIneGuardada] = useState<boolean>()
  const subirIne = useSubirIneRegistro()
  const registrar = useRegistrar({
    mutation: {
      onSuccess: (_, { data }) => {
        try {
          sessionStorage.setItem(CLAVE_ENVIADO, data.correo)
        } catch {
          // Sin almacenamiento: la pantalla solo dura hasta recargar.
        }
      },
    },
  })
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: {
      tipo_persona: tipo ?? 'fisica',
      razon_social: '',
      curp: '',
      nombre: '',
      primer_apellido: '',
      segundo_apellido: '',
      correo: '',
      celular: '',
      contrasena: '',
      confirmar_contrasena: '',
      rfc: '',
      aviso: true,
    },
  })

  useEffect(() => {
    if (tipo && form.getValues('tipo_persona') !== tipo) {
      form.setValue('tipo_persona', tipo)
      form.clearErrors()
    }
  }, [form, tipo])

  useRevalidarConfirmacion(form, 'contrasena', 'confirmar_contrasena')
  const tipoPersona = form.watch('tipo_persona')

  async function enviar({ aviso: _, confirmar_contrasena: __, ine, rfc, segundo_apellido, razon_social, ...datos }: z.output<typeof esquema>) {
    let token: string
    try {
      const r = await registrar.mutateAsync({
        data: {
          ...datos,
          tipo_persona: datos.tipo_persona,
          razon_social: datos.tipo_persona === 'moral' ? razon_social || null : null,
          rfc: rfc || null,
          segundo_apellido: segundo_apellido || null,
        },
      })
      token = r.data.token_identidad
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    try {
      await subirIne.mutateAsync({ data: { token, archivo: ine } })
      setIneGuardada(true)
    } catch {
      setIneGuardada(false)
    }
  }

  if (registrar.isSuccess || enviadoAntes) {
    const correoEnviado = registrar.isSuccess ? form.getValues('correo') : enviadoAntes!
    // #606: el correo, el celular, el RFC y la CURP probada repetidos se marcan en su campo y no dejan seguir; una CURP
    // solo declarada en otra cuenta sí deja registrarse, y se señala aquí.
    const avisos = registrar.data?.data.curp_en_otra_cuenta
      ? ['Esa CURP también aparece en otra cuenta. Le avisamos por correo; si no eres tú, acude al Catastro.']
      : []
    if (ineGuardada === false) avisos.push('No pudimos guardar tu INE. Al iniciar sesión, súbela en «Mi identidad».')
    const moral = form.getValues('tipo_persona') === 'moral'
    return (
      <LayoutAcceso>
        <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
          <MailCheck className="size-14 text-primary" aria-hidden />
          <h1 className="font-serif text-h2 font-normal">Revisa tu correo</h1>
          <p className="text-muted-foreground">
            Te enviamos un enlace a <strong className="text-foreground">{correoEnviado}</strong>. Vence en 24 horas.
          </p>
          <ol className="w-full list-decimal space-y-2 pl-5 text-left text-sd">
            <li>Abre el correo de Catastro. Si no lo encuentras en tu bandeja de entrada, revisa el correo no deseado.</li>
            <li>Abre el enlace del mensaje para confirmar tu correo. Si ya venció, solicita otro abajo.</li>
            <li>Inicia sesión con ese correo y la contraseña que acabas de elegir.</li>
            {ineGuardada && (
              <li>
                {moral
                  ? 'Recibimos la INE del representante. En «Mi identidad» sube el acta constitutiva, el poder y la constancia de situación fiscal para que el Gestor valide la cuenta.'
                  : 'Recibimos tu INE: el Gestor la revisa para validar tu identidad. Mientras tanto ya puedes entrar.'}
              </li>
            )}
          </ol>
          {avisos.length > 0 && (
            <ul className="flex w-full flex-col gap-2 text-left" aria-label="Avisos del registro">
              {avisos.map((a) => (
                <li key={a} className="flex items-start gap-2 rounded-lg bg-warning-bg px-3 py-2 text-sd text-warning-fg">
                  <AlertTriangle aria-hidden className="mt-0.5 size-4 shrink-0" />
                  {a}
                </li>
              ))}
            </ul>
          )}
          <ReenviarEnlace correoEnviado={correoEnviado} />
          <Button asChild variant="outline">
            <Link to="/ingreso" search={{ volver: '/mis-predios' }}>Ir a iniciar sesión</Link>
          </Button>
          {!registrar.isSuccess && (
            <Button
              variant="ghost"
              onClick={() => {
                try {
                  sessionStorage.removeItem(CLAVE_ENVIADO)
                } catch {
                  // Nada que borrar.
                }
                setEnviadoAntes(null)
              }}
            >
              Crear otra cuenta
            </Button>
          )}
        </div>
      </LayoutAcceso>
    )
  }

  const c = form.control
  return (
    <LayoutAcceso>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Registro de Contribuyente</h1>
        <p className="text-muted-foreground text-sd">
          Elige «Persona Física» si la cuenta es para ti o «Persona Moral» si representas a una empresa u organización.
        </p>
      </div>

      <Tabs value={tipoPersona} onValueChange={(valor) => {
        if (valor !== 'fisica' && valor !== 'moral') return
        form.setValue('tipo_persona', valor)
        form.clearErrors()
      }}>
        <TabsList aria-label="Tipo de contribuyente" className="grid w-full grid-cols-2">
          <TabsTrigger value="fisica"><User aria-hidden /> Persona Física</TabsTrigger>
          <TabsTrigger value="moral"><Building2 aria-hidden /> Persona Moral</TabsTrigger>
        </TabsList>
        <TabsContent value={tipoPersona}>
          <Form {...form}>
            <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-1 [&_[data-slot=form-item]]:gap-1">
              {tipoPersona === 'moral' ? (
                <>
                  <Campo
                    control={c}
                    name="razon_social"
                    etiqueta="Razón Social"
                    ayuda="Escríbela como aparece en la constancia del RFC de la empresa."
                    placeholder="Ej. Inmobiliaria del Golfo S.A. de C.V."
                    autoComplete="organization"
                  />
                  <Campo
                    control={c}
                    name="rfc"
                    etiqueta="RFC de la empresa (12 car.)"
                    placeholder="Ej. IGO890101AB1"
                    className="font-mono uppercase"
                    maxLength={12}
                    autoComplete="off"
                  />

                  <div className="border-t pt-3 mt-1">
                    <span className="text-xs font-semibold uppercase tracking-wider text-muted-foreground">
                      Datos del Representante Legal
                    </span>
                  </div>

                  <Campo
                    control={c}
                    name="nombre"
                    etiqueta="Nombre(s) del representante"
                    ayuda="Escribe el nombre y los apellidos como aparecen en su identificación."
                    placeholder="Ej. Roberto"
                    autoComplete="given-name"
                  />
                  <div className="grid items-start gap-x-4 gap-y-1 sm:grid-cols-2">
                    <Campo
                      control={c}
                      name="primer_apellido"
                      etiqueta="Primer Apellido"
                      placeholder="Hernández"
                      autoComplete="family-name"
                    />
                    <Campo
                      control={c}
                      name="segundo_apellido"
                      etiqueta="Segundo Apellido"
                      placeholder="Morales"
                      opcional
                      autoComplete="additional-name"
                    />
                  </div>
                  <Campo
                    control={c}
                    name="curp"
                    etiqueta="CURP del representante (18 car.)"
                    placeholder="HEMR780412HVERRN04"
                    className="font-mono uppercase"
                    autoComplete="off"
                    maxLength={18}
                  />

                  <div className="border-t pt-3 mt-1">
                    <span className="text-xs font-semibold uppercase tracking-wider text-muted-foreground">
                      Datos de Acceso
                    </span>
                  </div>
                </>
              ) : (
                <>
                  <Campo
                    control={c}
                    name="nombre"
                    etiqueta="Nombre(s)"
                    ayuda="Como aparecen en tu identificación."
                    placeholder="Ej. Roberto"
                    autoComplete="given-name"
                  />
                  <div className="grid items-start gap-x-4 gap-y-1 sm:grid-cols-2">
                    <Campo
                      control={c}
                      name="primer_apellido"
                      etiqueta="Primer Apellido"
                      placeholder="Hernández"
                      autoComplete="family-name"
                    />
                    <Campo
                      control={c}
                      name="segundo_apellido"
                      etiqueta="Segundo Apellido"
                      placeholder="Morales"
                      opcional
                      autoComplete="additional-name"
                    />
                  </div>
                  <div className="grid items-start gap-x-4 gap-y-1 sm:grid-cols-2">
                    <Campo
                      control={c}
                      name="curp"
                      etiqueta="CURP (18 car.)"
                      placeholder="HEMR780412HVERRN04"
                      className="font-mono uppercase"
                      autoComplete="off"
                      maxLength={18}
                    />
                    <Campo
                      control={c}
                      name="rfc"
                      etiqueta="RFC (13 caracteres)"
                      placeholder="HEMR780412XYZ"
                      opcional
                      className="font-mono uppercase"
                      maxLength={13}
                      autoComplete="off"
                    />
                  </div>
                </>
              )}

              <div className="grid items-start gap-x-4 gap-y-1 sm:grid-cols-2">
                <Campo
                  control={c}
                  name="correo"
                  etiqueta="Correo Electrónico"
                  ayuda="Aquí recibirás el enlace de confirmación."
                  placeholder={tipoPersona === 'moral' ? 'contacto@empresa.com' : 'nombre@ejemplo.com'}
                  type="email"
                  autoComplete="email"
                  inputMode="email"
                />
                <Campo
                  control={c}
                  name="celular"
                  etiqueta="Celular (10 dígitos)"
                  placeholder="9211234567"
                  type="tel"
                  autoComplete="tel-national"
                />
              </div>

              <Campo
                control={c}
                name="contrasena"
                etiqueta="Contraseña (Mínimo 12 caracteres)"
                placeholder="Mínimo 12 caracteres"
                autoComplete="new-password"
              >
                {(p) => <CampoContrasena {...p} />}
              </Campo>

              <ConfirmacionContrasena control={c} />

              <CampoIne control={c} moral={tipoPersona === 'moral'} />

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
                      <FormLabel className="font-normal text-sd leading-snug">
                        Al registrarte, declaras bajo protesta de decir verdad conforme a la Ley de Catastro de Veracruz.
                      </FormLabel>
                    </div>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <p className="text-sd text-muted-foreground">Comprueba tu nombre y tu correo antes de crear la cuenta.</p>
              <Button type="submit" className="mt-2 h-auto min-h-12 w-full justify-between px-4 text-left whitespace-normal transition-colors motion-reduce:transition-none" disabled={form.formState.isSubmitting}>
                {form.formState.isSubmitting ? 'Completando registro…' : 'Completar Registro Catastral'}
                <ArrowRight className="size-5" aria-hidden />
              </Button>
              <ErrorFormulario className="min-h-0 empty:hidden" mensaje={form.formState.errors.root?.message} />
            </form>
          </Form>
        </TabsContent>
      </Tabs>

      <p className="text-center text-sd text-muted-foreground">
        ¿Ya tienes una cuenta?{' '}
        <Link to="/ingreso" className="font-semibold text-primary underline-offset-4 hover:underline">
          Inicia sesión
        </Link>
      </p>
    </LayoutAcceso>
  )
}
