import { zodResolver } from '@hookform/resolvers/zod'
import { useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form, FormControl, FormField, FormItem, FormLabel, FormMessage } from '@/components/ui/form'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useAltaPersonal } from '@/lib/api/endpoints/administracion/administracion'
import { AltaPersonalBody } from '@/lib/api/modelos'
import { celular, correo, curp, rfc } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'
import { OPCIONES_ROL } from '@/lib/usuarios'

// Ciudadanos se registran solos y la notaría necesita su notaría asignada: aquí solo personal.
const ROLES_PERSONAL = OPCIONES_ROL.filter((r) => r.valor !== 'CIU' && r.valor !== 'NOT')
const obligatorio = (campo: string) => z.string().trim().min(1, `Escribe el ${campo}`)

const esquema = AltaPersonalBody.extend({
  nombre: obligatorio('nombre'),
  primer_apellido: obligatorio('primer apellido'),
  segundo_apellido: z.string().trim().optional(),
  curp,
  rfc: rfc.or(z.literal('')).optional(),
  correo,
  celular,
  rol: z.string().min(1, 'Elige el rol'),
})
type Datos = z.input<typeof esquema>

/** RF-ADM-01: alta de una cuenta del personal; la persona elige su contraseña con el enlace del correo. */
export function DialogoAltaPersonal({ onCreada }: { onCreada: (id: number, correo: string) => void }) {
  const [abierto, setAbierto] = useState(false)
  const alta = useAltaPersonal()
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { nombre: '', primer_apellido: '', segundo_apellido: '', curp: '', rfc: '', correo: '', celular: '', rol: '' },
  })

  async function enviar(datos: z.output<typeof esquema>) {
    try {
      const { data } = await alta.mutateAsync({ data: { ...datos, rfc: datos.rfc || undefined } })
      setAbierto(false)
      form.reset()
      onCreada(data.id, datos.correo)
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button>Nueva cuenta de personal</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>Nueva cuenta de personal</DialogTitle>
          <DialogDescription>
            Le llegará un correo para elegir su contraseña (vence en 72 horas). Al entrar activará su segundo factor.
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <ErrorFormulario mensaje={form.formState.errors.root?.message} />
            <div className="grid gap-x-4 sm:grid-cols-3">
              <Campo control={form.control} name="nombre" etiqueta="Nombre(s)" autoComplete="off" />
              <Campo control={form.control} name="primer_apellido" etiqueta="Primer apellido" autoComplete="off" />
              <Campo control={form.control} name="segundo_apellido" etiqueta="Segundo apellido" opcional autoComplete="off" />
            </div>
            <div className="grid gap-x-4 sm:grid-cols-2">
              <Campo control={form.control} name="curp" etiqueta="CURP" className="font-mono uppercase" autoComplete="off" />
              <Campo control={form.control} name="rfc" etiqueta="RFC" opcional className="font-mono uppercase" autoComplete="off" />
              <Campo control={form.control} name="correo" etiqueta="Correo institucional" type="email" autoComplete="off" />
              <Campo control={form.control} name="celular" etiqueta="Celular" type="tel" inputMode="tel" autoComplete="off" />
            </div>
            <FormField
              control={form.control}
              name="rol"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>Rol</FormLabel>
                  <Select value={field.value} onValueChange={field.onChange}>
                    <FormControl>
                      <SelectTrigger className="w-full sm:w-72">
                        <SelectValue placeholder="Elige el rol" />
                      </SelectTrigger>
                    </FormControl>
                    <SelectContent>
                      {ROLES_PERSONAL.map((r) => (
                        <SelectItem key={r.valor} value={r.valor}>
                          {r.etiqueta}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <FormMessage />
                </FormItem>
              )}
            />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Crear cuenta y enviar invitación
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
