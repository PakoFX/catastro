import { zodResolver } from '@hookform/resolvers/zod'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { celular } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

// MIG-5 (#237): lo que se deja vacío no cambia; el nombre va completo. Pantalla temporal, el diseño lo decide Kat.
const esquema = z
  .object({
    nombre: z.string().trim().max(100, 'Hasta 100 caracteres'),
    primer_apellido: z.string().trim().max(100, 'Hasta 100 caracteres'),
    segundo_apellido: z.string().trim().max(100, 'Hasta 100 caracteres'),
    celular: z.union([z.literal(''), celular]),
  })
  .superRefine((d, ctx) => {
    const conNombre = Boolean(d.nombre || d.primer_apellido || d.segundo_apellido)
    if (conNombre && !d.nombre) ctx.addIssue({ code: 'custom', path: ['nombre'], message: 'Escribe el nombre' })
    if (conNombre && !d.primer_apellido) ctx.addIssue({ code: 'custom', path: ['primer_apellido'], message: 'Escribe el primer apellido' })
    if (!conNombre && !d.celular) ctx.addIssue({ code: 'custom', path: ['celular'], message: 'Escribe el nombre completo o el celular nuevo' })
  })

type Datos = z.infer<typeof esquema>
export type EdicionUsuario = { nombre?: string; primer_apellido?: string; segundo_apellido?: string; celular?: string }

/** El nombre de una persona moral es su razón social: la API responde 409 y el aviso sale arriba del formulario. */
export function DialogoEditarUsuario({ disparador, accion }: { disparador: ReactNode; accion: (e: EdicionUsuario) => Promise<unknown> }) {
  const [abierto, setAbierto] = useState(false)
  const form = useForm<Datos>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { nombre: '', primer_apellido: '', segundo_apellido: '', celular: '' },
  })

  async function enviar(d: Datos) {
    const e: EdicionUsuario = d.nombre ? { nombre: d.nombre, primer_apellido: d.primer_apellido, segundo_apellido: d.segundo_apellido } : {}
    if (d.celular) e.celular = d.celular
    try {
      await accion(e)
    } catch (err) {
      // Lo que no tiene campo (409 de cuenta en baja o persona moral) va arriba del formulario.
      const otros = Object.entries(aplicarErrorApi(form, err).campos).filter(([c]) => !(c in d))
      if (otros.length > 0) form.setError('root', { message: otros.map(([, m]) => m).join(' ') })
      return
    }
    setAbierto(false)
    form.reset()
  }

  return (
    <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a || form.reset())}>
      <DialogTrigger asChild>{disparador}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Editar datos</DialogTitle>
          <DialogDescription>Lo que dejes vacío no cambia. Un celular nuevo vuelve a quedar sin verificar. El cambio queda en la bitácora.</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <Campo control={form.control} name="nombre" etiqueta="Nombre(s)" autoComplete="off" />
            <Campo control={form.control} name="primer_apellido" etiqueta="Primer apellido" autoComplete="off" />
            <Campo control={form.control} name="segundo_apellido" etiqueta="Segundo apellido" opcional autoComplete="off" />
            <Campo control={form.control} name="celular" etiqueta="Celular" inputMode="tel" autoComplete="off" />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Guardar
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
