import { zodResolver } from '@hookform/resolvers/zod'
import { Link, createFileRoute } from '@tanstack/react-router'
import { Building2, MailCheck, ShieldCheck, User } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { ReenviarEnlace } from '@/components/acceso/ReenviarEnlace'
import { Button } from '@/components/ui/button'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { useRegistrar } from '@/lib/api/endpoints/cuentas/cuentas'
import { celular, correo, curp, rfc } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { saltarSiHaySesion } from '@/lib/sesion-guardia'
import { cn } from '@/lib/utils'

export const Route = createFileRoute('/_publico/registro')({
  // Con sesión abierta no se crea otra cuenta: se va al inicio del rol.
  beforeLoad: ({ context }) => saltarSiHaySesion(context.queryClient),
  head: () => ({ meta: [{ title: 'Crear cuenta · Catastro Coatzacoalcos' }] }),
  component: Registro,
})

const obligatorio = (campo: string) => z.string().trim().min(1, `Escribe tu ${campo}`)

const rfcMoral = z
  .string()
  .trim()
  .toUpperCase()
  .regex(/^[A-ZÑ&]{3}\d{6}[A-Z\d]{3}$/, 'El RFC de persona moral debe tener 12 caracteres (ej. IGO890101AB1)')

const baseCampos = {
  correo,
  celular,
  contrasena: z.string().min(12, 'Usa al menos 12 caracteres').max(128, 'Máximo 128 caracteres'),
  confirmar_contrasena: z.string().min(1, 'Confirma tu contraseña'),
  aviso: z.literal(true, 'Necesitamos que aceptes la declaratoria legal'),
}

const esquemaFisica = z.object({
  tipo_persona: z.literal('fisica'),
  razon_social: z.string().nullish(),
  nombre: obligatorio('nombre'),
  primer_apellido: obligatorio('primer apellido'),
  segundo_apellido: z.string().trim().optional(),
  curp,
  rfc: rfc.or(z.literal('')).optional(),
  ...baseCampos,
})

const esquemaMoral = z.object({
  tipo_persona: z.literal('moral'),
  razon_social: z.string().trim().min(1, 'Escribe la razón social'),
  rfc: rfcMoral,
  nombre: obligatorio('nombre del representante legal'),
  primer_apellido: obligatorio('primer apellido del representante legal'),
  segundo_apellido: z.string().trim().optional(),
  curp,
  ...baseCampos,
})

const esquema = z
  .discriminatedUnion('tipo_persona', [esquemaFisica, esquemaMoral])
  .refine((data) => data.contrasena === data.confirmar_contrasena, {
    message: 'Las contraseñas no coinciden',
    path: ['confirmar_contrasena'],
  })

type Datos = z.input<typeof esquema>

export function Registro() {
  const registrar = useRegistrar()
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: {
      tipo_persona: 'fisica',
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

  const tipoPersona = form.watch('tipo_persona')

  async function enviar({ aviso: _, confirmar_contrasena: __, rfc, segundo_apellido, razon_social, ...datos }: z.output<typeof esquema>) {
    try {
      await registrar.mutateAsync({
        data: {
          ...datos,
          tipo_persona: datos.tipo_persona,
          razon_social: datos.tipo_persona === 'moral' ? razon_social || null : null,
          rfc: rfc || null,
          segundo_apellido: segundo_apellido || null,
        },
      })
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  if (registrar.isSuccess) {
    return (
      <LayoutAcceso panelAmplio>
        <div role="status" className="flex flex-col items-center gap-4 py-6 text-center">
          <MailCheck className="size-14 text-primary" aria-hidden />
          <h1 className="font-serif text-h2 font-normal">Revisa tu correo</h1>
          <p className="text-muted-foreground">
            Te enviamos un enlace a <strong className="text-foreground">{form.getValues('correo')}</strong> para confirmar tu
            cuenta. Vence en 24 horas.
          </p>
          <ReenviarEnlace correo={form.getValues('correo')} />
          <Button asChild variant="outline">
            <Link to="/ingreso">Ir a iniciar sesión</Link>
          </Button>
        </div>
      </LayoutAcceso>
    )
  }

  const c = form.control
  return (
    <LayoutAcceso panelAmplio>
      <div className="flex flex-col gap-1">
        <h1 className="font-serif text-h2 font-normal">Registro de Contribuyente</h1>
        <p className="text-muted-foreground text-sd">Padrón Catastral Oficial · Coatzacoalcos, Ver.</p>
      </div>

      {/* Selector de Persona Física / Persona Moral */}
      <div className="flex rounded-lg bg-muted p-1 gap-1" role="tablist" aria-label="Tipo de contribuyente">
        <button
          type="button"
          role="tab"
          aria-selected={tipoPersona === 'fisica'}
          onClick={() => {
            form.setValue('tipo_persona', 'fisica')
            form.clearErrors()
          }}
          className={cn(
            'flex flex-1 items-center justify-center gap-2 rounded-md py-2.5 text-sd font-medium transition-colors',
            tipoPersona === 'fisica'
              ? 'bg-card text-card-foreground shadow-sm font-semibold'
              : 'text-muted-foreground hover:text-foreground hover:bg-card/50'
          )}
        >
          <User className="size-4 shrink-0" aria-hidden />
          <span>Persona Física</span>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={tipoPersona === 'moral'}
          onClick={() => {
            form.setValue('tipo_persona', 'moral')
            form.clearErrors()
          }}
          className={cn(
            'flex flex-1 items-center justify-center gap-2 rounded-md py-2.5 text-sd font-medium transition-colors',
            tipoPersona === 'moral'
              ? 'bg-card text-card-foreground shadow-sm font-semibold'
              : 'text-muted-foreground hover:text-foreground hover:bg-card/50'
          )}
        >
          <Building2 className="size-4 shrink-0" aria-hidden />
          <span>Persona Moral</span>
        </button>
      </div>

      <Form {...form}>
        <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-3">
          <ErrorFormulario mensaje={form.formState.errors.root?.message} />

          {tipoPersona === 'moral' ? (
            <>
              <Campo
                control={c}
                name="razon_social"
                etiqueta="Razón Social"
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
                placeholder="Ej. Roberto"
                autoComplete="given-name"
              />
              <div className="grid gap-x-4 sm:grid-cols-2">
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
                placeholder="Ej. Roberto"
                autoComplete="given-name"
              />
              <div className="grid gap-x-4 sm:grid-cols-2">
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
              <div className="grid gap-x-4 sm:grid-cols-2">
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
                  etiqueta="RFC (Opcional, 13 car.)"
                  placeholder="HEMR780412XYZ"
                  opcional
                  className="font-mono uppercase"
                  maxLength={13}
                  autoComplete="off"
                />
              </div>
            </>
          )}

          <div className="grid gap-x-4 sm:grid-cols-2">
            <Campo
              control={c}
              name="correo"
              etiqueta="Correo Electrónico"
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
            placeholder="Minimo 12 caracteres oficiales"
            autoComplete="new-password"
          >
            {(p) => <CampoContrasena {...p} />}
          </Campo>

          <Campo
            control={c}
            name="confirmar_contrasena"
            etiqueta="Confirmar contraseña"
            placeholder="Repite tu contraseña"
            autoComplete="new-password"
          >
            {(p) => <CampoContrasena {...p} />}
          </Campo>

          <div className="flex items-center gap-2 py-1 text-xs text-muted-foreground">
            <ShieldCheck className="size-4 shrink-0 text-primary" aria-hidden />
            <span>Cifrado obligatorio con Argon2id / bcrypt (RF-AUT-01).</span>
          </div>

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

          <Button type="submit" className="mt-2 w-full h-12 text-cta font-semibold" disabled={form.formState.isSubmitting}>
            {form.formState.isSubmitting ? 'Completando registro…' : 'Completar Registro Catastral'}
          </Button>
        </form>
      </Form>

      <p className="text-center text-sd text-muted-foreground">
        ¿Ya tienes una cuenta?{' '}
        <Link to="/ingreso" className="font-semibold text-primary underline-offset-4 hover:underline">
          Inicia sesión
        </Link>
      </p>
    </LayoutAcceso>
  )
}
