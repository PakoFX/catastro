import { zodResolver } from '@hookform/resolvers/zod'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'
import { useReenviarVerificacion } from '@/lib/api/endpoints/cuentas/cuentas'

const esquema = z.object({ correo: z.string().trim().pipe(z.email('Escribe un correo válido')) })

/** RF-CTA-04: pide otro enlace de verificación. La respuesta es la misma exista o no la cuenta. */
export function ReenviarEnlace({ correo = '' }: { correo?: string }) {
  const reenviar = useReenviarVerificacion()
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { correo } })
  return (
    <Form {...form}>
      <form onSubmit={form.handleSubmit((data) => reenviar.mutate({ data }))} noValidate className="flex w-full flex-col gap-2 text-left">
        <Campo control={form.control} name="correo" etiqueta="Correo de tu registro" type="email" autoComplete="email" />
        <Button type="submit" variant="outline" disabled={reenviar.isPending}>
          Enviar otro enlace
        </Button>
        <p role="status" className="min-h-10 text-sd text-muted-foreground">
          {reenviar.isSuccess && 'Si la cuenta está por verificar, te llegará un enlace nuevo. Espera 2 minutos para pedir otro.'}
          {reenviar.isError && 'No se pudo enviar; intenta de nuevo.'}
        </p>
      </form>
    </Form>
  )
}
