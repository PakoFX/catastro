import { zodResolver } from '@hookform/resolvers/zod'
import { CreditCard } from 'lucide-react'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { aplicarErrorApi } from '@/lib/formulario'
import { tokenizar } from '@/lib/openpay'

import { SelloOpenpay, TarjetasAceptadas } from './LogosPago'
import { usePagar } from './usePagar'

const digitos = (s: string) => s.replace(/\D/g, '')

const esquema = z.object({
  titular: z.string().trim().min(3, 'Escribe el nombre como aparece en la tarjeta').max(80),
  numero: z
    .string()
    .transform(digitos)
    .refine((n) => n.length >= 13 && n.length <= 19, 'Número de tarjeta incompleto'),
  mes: z.string().regex(/^(0[1-9]|1[0-2])$/, 'MM, de 01 a 12'),
  anio: z.string().regex(/^\d{2}$/, 'AA, dos dígitos'),
  cvv: z.string().regex(/^\d{3,4}$/, '3 o 4 dígitos'),
})

const VACIO = { titular: '', numero: '', mes: '', anio: '', cvv: '' }

/**
 * RF-PAG-02: pago con tarjeta. Openpay.js tokeniza en el navegador; los datos de la
 * tarjeta nunca llegan a la API ni se guardan. Si el banco pide 3D Secure, se redirige.
 */
export function DialogoTarjeta({ folio, onCargo }: { folio: string; onCargo: () => void }) {
  const [abierto, setAbierto] = useState(false)
  const pagar = usePagar(folio)
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: VACIO })

  async function enviar(t: z.output<typeof esquema>) {
    try {
      const token = await tokenizar({
        holder_name: t.titular,
        card_number: t.numero,
        expiration_month: t.mes,
        expiration_year: t.anio,
        cvv2: t.cvv,
      })
      const r = await pagar.mutateAsync({ metodo: 'card', ...token })
      form.reset(VACIO)
      if (r.data.url_3ds) {
        window.location.assign(r.data.url_3ds)
        return
      }
      setAbierto(false)
      onCargo()
    } catch (e) {
      form.reset({ ...t, numero: '', cvv: '' }, { keepErrors: false })
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog
      open={abierto}
      onOpenChange={(a) => {
        setAbierto(a)
        if (!a) form.reset(VACIO)
      }}
    >
      <DialogTrigger asChild>
        <Button>
          <CreditCard aria-hidden /> Tarjeta
        </Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Pagar con tarjeta</DialogTitle>
          <DialogDescription>
            Ambiente de pruebas de Openpay: usa una tarjeta de prueba (p. ej. 4111 1111 1111 1111). No se cobra dinero real.
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2" autoComplete="off">
            <TarjetasAceptadas />
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <Campo control={form.control} name="titular" etiqueta="Nombre del titular" autoComplete="cc-name" />
            <Campo control={form.control} name="numero" etiqueta="Número de tarjeta" inputMode="numeric" autoComplete="cc-number" />
            <div className="grid grid-cols-3 gap-3">
              <Campo control={form.control} name="mes" etiqueta="Mes" placeholder="MM" inputMode="numeric" maxLength={2} autoComplete="cc-exp-month" />
              <Campo control={form.control} name="anio" etiqueta="Año" placeholder="AA" inputMode="numeric" maxLength={2} autoComplete="cc-exp-year" />
              <Campo control={form.control} name="cvv" etiqueta="CVV" inputMode="numeric" maxLength={4} autoComplete="cc-csc" type="password" />
            </div>
            <SelloOpenpay />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                {form.formState.isSubmitting ? 'Procesando…' : 'Pagar'}
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
