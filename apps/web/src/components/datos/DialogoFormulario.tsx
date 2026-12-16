import { zodResolver } from '@hookform/resolvers/zod'
import { Fragment, useMemo, useState, type ComponentProps, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoBuscable, CampoOpciones } from '@/components/acceso/CampoOpciones'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { useFormularioUnico } from '@/lib/envio'
import { aplicarErrorApi } from '@/lib/formulario'

export type CampoDialogo = {
  nombre: string
  etiqueta: string
  ayuda?: string
  sufijo?: string
  /** `area` = varios renglones; `opciones` = lista; `buscable` = lista con buscador; lo demás, tipos de `<input>`. */
  tipo?: 'text' | 'area' | 'opciones' | 'buscable' | 'number' | 'date' | 'datetime-local'
  opciones?: { valor: string; etiqueta: string }[]
  opcional?: boolean
  minimo?: number
  inicial?: string
  /** Lo que se muestra bajo el campo según lo escrito (#696: el predio de la clave). */
  vista?: (valor: string) => ReactNode
}

/** Diálogo con un formulario corto. Los valores llegan como texto; `accion` lanza y el error se pinta en su campo. */
export function DialogoFormulario({
  disparador,
  titulo,
  descripcion,
  confirmar,
  campos,
  variante = 'default',
  accion,
}: {
  disparador: ReactNode
  titulo: string
  descripcion: string
  confirmar: string
  campos: CampoDialogo[]
  variante?: ComponentProps<typeof Button>['variant']
  accion: (valores: Record<string, string>) => Promise<unknown>
}) {
  const [abierto, setAbierto] = useState(false)
  const esquema = useMemo(
    () =>
      z.object(
        Object.fromEntries(
          campos.map((c) => {
            const texto = z.string().trim().max(2000, 'Máximo 2000 caracteres')
            const minimo = c.minimo ?? 1
            return [c.nombre, c.opcional ? texto : texto.min(minimo, minimo > 1 ? `Al menos ${minimo} caracteres` : 'Este dato es obligatorio')]
          }),
        ),
      ),
    [campos],
  )
  const iniciales = useMemo(() => Object.fromEntries(campos.map((c) => [c.nombre, c.inicial ?? ''])), [campos])
  const form = useForm<Record<string, string>>({ resolver: zodResolver(esquema), mode: 'onTouched', values: iniciales })

  const unaVez = useFormularioUnico()
  async function enviar(valores: Record<string, string>) {
    try {
      await accion(valores)
    } catch (e) {
      aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
  }

  return (
    <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a || form.reset())}>
      <DialogTrigger asChild>{disparador}</DialogTrigger>
      <DialogContent className="sm:max-w-xl [&_[data-slot=select-trigger]]:h-auto [&_[data-slot=select-trigger]]:min-h-12 [&_[data-slot=select-value]]:line-clamp-none [&_[data-slot=select-value]]:whitespace-normal [&_[data-slot=select-value]]:wrap-anywhere">
        <DialogHeader>
          <DialogTitle>{titulo}</DialogTitle>
          <DialogDescription>{descripcion}</DialogDescription>
        </DialogHeader>
        <Form {...form}>
          <form onSubmit={unaVez(form.handleSubmit(enviar))} noValidate className="flex min-w-0 flex-col gap-2 [&>*]:min-w-0">
            {campos.map((c) => (
              <Fragment key={c.nombre}>
              {c.tipo === 'buscable' ? (
                <CampoBuscable key={c.nombre} control={form.control} name={c.nombre} etiqueta={c.etiqueta} opciones={c.opciones ?? []} />
              ) : c.tipo === 'opciones' ? (
                <CampoOpciones key={c.nombre} control={form.control} name={c.nombre} etiqueta={c.etiqueta} opciones={c.opciones ?? []} />
              ) : (
                <Campo
                  key={c.nombre}
                  control={form.control}
                  name={c.nombre}
                  etiqueta={c.etiqueta}
                  ayuda={c.ayuda}
                  sufijo={c.sufijo}
                  opcional={c.opcional}
                  type={c.tipo === 'area' ? undefined : c.tipo}
                  step={c.tipo === 'number' ? 'any' : undefined}
                >
                  {c.tipo === 'area' ? (p) => <Textarea rows={3} {...(p as ComponentProps<'textarea'>)} /> : undefined}
                </Campo>
              )}
              {c.vista?.(form.watch(c.nombre) ?? '')}
              </Fragment>
            ))}
            {/* #1052: el error va junto a los botones y no reserva espacio. */}
            <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
            <DialogFooter>
              <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                Cancelar
              </Button>
              <Button type="submit" variant={variante} disabled={form.formState.isSubmitting}>
                {confirmar}
              </Button>
            </DialogFooter>
          </form>
        </Form>
      </DialogContent>
    </Dialog>
  )
}
