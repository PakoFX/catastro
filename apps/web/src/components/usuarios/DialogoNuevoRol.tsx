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
import { useCrearRol } from '@/lib/api/endpoints/administracion/administracion'
import { CrearRolBody } from '@/lib/api/modelos'
import { aplicarErrorApi } from '@/lib/formulario'

type Rol = { clave: string; nombre: string; base: string; sistema: boolean; permisos: { permiso: string }[] }

// Mismas reglas que catastro_core::administracion::NuevoRol; la API manda.
const esquema = CrearRolBody.omit({ permisos: true }).extend({
  clave: z
    .string()
    .trim()
    .toUpperCase()
    .regex(/^[A-Z]{3}$/, 'Tres letras, p. ej. SUP'),
  nombre: z.string().trim().min(3, 'Mínimo 3 caracteres').max(60, 'Máximo 60 caracteres'),
  descripcion: z.string().trim().max(200, 'Máximo 200 caracteres').optional(),
  base: z.string().min(1, 'Elige el rol base'),
})
type Datos = z.input<typeof esquema>

/**
 * RF-ADM-01: rol nuevo a partir de uno del personal. La base decide qué ve y qué pasos del
 * flujo da; arranca con los permisos de la base y luego se ajustan con "Editar permisos".
 */
export function DialogoNuevoRol({ roles, onCreado }: { roles: Rol[]; onCreado: (nombre: string) => void }) {
  const [abierto, setAbierto] = useState(false)
  const crear = useCrearRol()
  const bases = roles.filter((r) => r.sistema && r.base !== 'CIU' && r.base !== 'MOR')
  const form = useForm<Datos, unknown, z.output<typeof esquema>>({
    resolver: zodResolver(esquema),
    mode: 'onTouched',
    defaultValues: { clave: '', nombre: '', descripcion: '', base: '' },
  })

  async function enviar(datos: z.output<typeof esquema>) {
    const permisos = bases.find((b) => b.clave === datos.base)?.permisos.map((p) => p.permiso) ?? []
    try {
      await crear.mutateAsync({ data: { ...datos, descripcion: datos.descripcion || undefined, permisos } })
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
    onCreado(datos.nombre)
  }

  return (
    <Dialog open={abierto} onOpenChange={setAbierto}>
      <DialogTrigger asChild>
        <Button>Nuevo rol</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-xl">
        <DialogHeader>
          <DialogTitle>Nuevo rol</DialogTitle>
          <DialogDescription>
            Parte de un rol del personal: hereda lo que ese rol ve y los pasos del trámite que puede dar. Empieza con sus permisos; después los ajustas.
          </DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
            <div className="grid gap-x-4 sm:grid-cols-[8rem_1fr]">
              <Campo control={form.control} name="clave" etiqueta="Clave" className="font-mono uppercase" maxLength={3} autoComplete="off" />
              <Campo control={form.control} name="nombre" etiqueta="Nombre" autoComplete="off" />
            </div>
            <Campo control={form.control} name="descripcion" etiqueta="Descripción" opcional autoComplete="off" />
            <FormField
              control={form.control}
              name="base"
              render={({ field }) => (
                <FormItem>
                  <FormLabel>Rol base</FormLabel>
                  <Select value={field.value} onValueChange={field.onChange}>
                    <FormControl>
                      <SelectTrigger className="w-full sm:w-72">
                        <SelectValue placeholder="Elige el rol base" />
                      </SelectTrigger>
                    </FormControl>
                    <SelectContent>
                      {bases.map((b) => (
                        <SelectItem key={b.clave} value={b.clave}>
                          {b.nombre}
                        </SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                  <FormMessage />
                </FormItem>
              )}
            />
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" disabled={form.formState.isSubmitting}>
                Crear rol
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
