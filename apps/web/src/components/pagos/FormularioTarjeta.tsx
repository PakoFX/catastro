import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Form } from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { aplicarErrorApi } from '@/lib/formulario'
import { ErrorTarjeta, tokenizar } from '@/lib/openpay'
import { problemaNumero } from '@/lib/rechazoTarjeta'

import type { CargoCreadoOutput } from '@/lib/api/modelos'
import { errorCobro } from './errorCobro'
import { TarjetasAceptadas } from './LogosPago'
import { usePagar } from './usePagar'

const digitos = (s: string) => s.replace(/\D/g, '')

const esquema = z.object({
  numero: z
    .string()
    .transform(digitos)
    .superRefine((n, ctx) => {
      const problema = problemaNumero(n)
      if (problema) ctx.addIssue({ code: 'custom', message: problema })
    }),
  titular: z.string().trim().min(3, 'Escribe el nombre como aparece en la tarjeta').max(80),
  vencimiento: z.string()
    .regex(/^(0[1-9]|1[0-2])\/\d{2}$/, 'Usa MM/AA con un mes del 01 al 12')
    .refine((v) => {
      const hoy = new Date()
      const anio = 2000 + Number(v.slice(3))
      return anio > hoy.getFullYear() || (anio === hoy.getFullYear() && Number(v.slice(0, 2)) >= hoy.getMonth() + 1)
    }, 'La tarjeta está vencida'),
  // Solo Visa y Mastercard (TarjetasAceptadas): su CVV es de 3 dígitos. Openpay rechaza 4 (#490).
  cvv: z.string().regex(/^\d{3}$/, 'Son 3 dígitos'),
})

const VACIO = { numero: '', titular: '', vencimiento: '', cvv: '' }

/** `id` del `<form>`: el botón «Pagar» de la orden lo envía con `form={FORMULARIO_TARJETA}`. */
export const FORMULARIO_TARJETA = 'formulario-tarjeta'

/**
 * RF-PAG-02: Openpay.js tokeniza en el navegador; a la API solo van `source_id` y
 * `device_session_id`. Si el banco pide 3D Secure, se redirige.
 */
export function FormularioTarjeta({ folio, onCargo, onEnviando, onVerificar }: {
  folio: string
  onCargo: (cargo: CargoCreadoOutput) => void | Promise<void>
  onEnviando: (b: boolean) => void
  onVerificar: (mensaje: string) => void
}) {
  const pagar = usePagar(folio)
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: VACIO })

  async function enviar(t: z.output<typeof esquema>) {
    onEnviando(true)
    let enviandoCargo = false
    try {
      const token = await tokenizar({
        holder_name: t.titular,
        card_number: t.numero,
        expiration_month: t.vencimiento.slice(0, 2),
        expiration_year: t.vencimiento.slice(3),
        cvv2: t.cvv,
      })
      enviandoCargo = true
      const r = await pagar.mutateAsync({ metodo: 'card', ...token })
      if (r.data.estado === 'failed' || r.data.estado === 'cancelled') {
        throw new ErrorTarjeta(r.data.motivo_rechazo ?? 'El pago con tarjeta no se completó.')
      }
      form.reset(VACIO)
      if (r.data.url_3ds) {
        window.location.assign(r.data.url_3ds)
        return
      }
      await onCargo(r.data)
    } catch (e) {
      form.reset({ ...t, numero: '', cvv: '' }, { keepErrors: false })
      if (e instanceof ErrorTarjeta) {
        form.setError('root', { message: e.message })
      } else if (enviandoCargo) {
        const error = errorCobro(e)
        if (error.verificar) onVerificar(error.mensaje)
        else aplicarErrorApi(form, e)
      } else {
        form.setError('root', { message: 'No se pudo conectar con el servicio para validar la tarjeta.' })
      }
    } finally {
      onEnviando(false)
    }
  }

  return (
    <Form {...form}>
      <form id={FORMULARIO_TARJETA} onSubmit={form.handleSubmit(enviar)} noValidate autoComplete="off" className="flex flex-col gap-1">
        <TarjetasAceptadas />
        <Campo control={form.control} name="numero" etiqueta="Número de tarjeta">
          {(campo) => (
            <Input {...campo} inputMode="numeric" autoComplete="cc-number" onChange={(e) => {
              e.currentTarget.value = digitos(e.currentTarget.value).slice(0, 16).match(/.{1,4}/g)?.join(' ') ?? ''
              campo.onChange?.(e)
            }} />
          )}
        </Campo>
        <Campo control={form.control} name="titular" etiqueta="Nombre como aparece en la tarjeta" autoComplete="cc-name" />
        <div className="grid items-start gap-3 sm:grid-cols-2">
          <Campo control={form.control} name="vencimiento" etiqueta="Vencimiento">
            {(campo) => (
              <Input {...campo} placeholder="MM/AA" inputMode="numeric" maxLength={5} autoComplete="cc-exp" onChange={(e) => {
                // Solo 4 dígitos (MMAA) y la diagonal la pone el campo.
                const d = digitos(e.currentTarget.value).slice(0, 4)
                e.currentTarget.value = d.length > 2 ? `${d.slice(0, 2)}/${d.slice(2)}` : d
                campo.onChange?.(e)
              }} />
            )}
          </Campo>
          <Campo control={form.control} name="cvv" etiqueta="CVV" ayuda="3 dígitos al reverso" inputMode="numeric" maxLength={3} autoComplete="cc-csc" type="password" />
        </div>
        <p role="alert" className="min-h-10 text-sd text-destructive">
          {form.formState.errors.root?.message}
        </p>
      </form>
    </Form>
  )
}
