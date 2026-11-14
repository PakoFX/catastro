import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Form } from '@/components/ui/form'
import { aplicarErrorApi } from '@/lib/formulario'
import { tokenizar } from '@/lib/openpay'

import { TarjetasAceptadas } from './LogosPago'
import { usePagar } from './usePagar'

const digitos = (s: string) => s.replace(/\D/g, '')

const esquema = z.object({
  numero: z
    .string()
    .transform(digitos)
    .refine((n) => n.length >= 13 && n.length <= 19, 'Número de tarjeta incompleto'),
  titular: z.string().trim().min(3, 'Escribe el nombre como aparece en la tarjeta').max(80),
  vencimiento: z.string().regex(/^(0[1-9]|1[0-2])\/?\d{2}$/, 'MM/AA, p. ej. 08/29'),
  cvv: z.string().regex(/^\d{3,4}$/, '3 o 4 dígitos'),
})

const VACIO = { numero: '', titular: '', vencimiento: '', cvv: '' }

/** `id` del `<form>`: el botón «Pagar» de la orden lo envía con `form={FORMULARIO_TARJETA}`. */
export const FORMULARIO_TARJETA = 'formulario-tarjeta'

/**
 * RF-PAG-02: Openpay.js tokeniza en el navegador; a la API solo van `source_id` y
 * `device_session_id`. Si el banco pide 3D Secure, se redirige.
 */
export function FormularioTarjeta({ folio, onCargo, onEnviando }: { folio: string; onCargo: () => void; onEnviando: (b: boolean) => void }) {
  const pagar = usePagar(folio)
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: VACIO })

  async function enviar(t: z.output<typeof esquema>) {
    onEnviando(true)
    const v = digitos(t.vencimiento)
    try {
      const token = await tokenizar({
        holder_name: t.titular,
        card_number: t.numero,
        expiration_month: v.slice(0, 2),
        expiration_year: v.slice(2),
        cvv2: t.cvv,
      })
      const r = await pagar.mutateAsync({ metodo: 'card', ...token })
      form.reset(VACIO)
      if (r.data.url_3ds) {
        window.location.assign(r.data.url_3ds)
        return
      }
      onCargo()
    } catch (e) {
      form.reset({ ...t, numero: '', cvv: '' }, { keepErrors: false })
      aplicarErrorApi(form, e)
    } finally {
      onEnviando(false)
    }
  }

  return (
    <Form {...form}>
      <form id={FORMULARIO_TARJETA} onSubmit={form.handleSubmit(enviar)} noValidate autoComplete="off" className="flex flex-col gap-1">
        <TarjetasAceptadas />
        <Campo control={form.control} name="numero" etiqueta="Número de tarjeta" inputMode="numeric" autoComplete="cc-number" />
        <Campo control={form.control} name="titular" etiqueta="Nombre como aparece en la tarjeta" autoComplete="cc-name" />
        <div className="grid items-start gap-3 sm:grid-cols-2">
          <Campo control={form.control} name="vencimiento" etiqueta="Vencimiento" placeholder="MM/AA" inputMode="numeric" maxLength={5} autoComplete="cc-exp" />
          <Campo control={form.control} name="cvv" etiqueta="CVV" ayuda="3 dígitos al reverso" inputMode="numeric" maxLength={4} autoComplete="cc-csc" type="password" />
        </div>
        {/* Espacio reservado (1 renglón) para el error de Openpay o de la API: no empuja nada. */}
        <p role="alert" className="min-h-5 text-sd text-destructive">
          {form.formState.errors.root?.message}
        </p>
      </form>
    </Form>
  )
}
