import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { useState, type ReactNode } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Button } from '@/components/ui/button'
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { getMiIdentidadQueryKey, useCambiarCelular, useSolicitarCambioCorreo } from '@/lib/api/endpoints/cuentas/cuentas'
import { CambiarCelularBody } from '@/lib/api/modelos/cambiarCelularBody.zod'
import { SolicitarCambioCorreoBody } from '@/lib/api/modelos/solicitarCambioCorreoBody.zod'
import { celular, correo } from '@/lib/esquemas/comunes'
import { aplicarErrorApi } from '@/lib/formulario'

const esquemaCorreo = SolicitarCambioCorreoBody.extend({
  correo_nuevo: correo,
  contrasena: z.string().min(1, 'Escribe tu contraseña'),
})
const esquemaCelular = CambiarCelularBody.extend({ celular: celular.pipe(CambiarCelularBody.shape.celular) })

function DialogoContacto({ titulo, ayuda, children }: {
  titulo: string
  ayuda: string
  children: (cerrar: () => void) => ReactNode
}) {
  const [abierto, abrir] = useState(false)
  return (
    <Dialog open={abierto} onOpenChange={abrir}>
      <DialogTrigger asChild>
        <Button variant="outline" className="mt-auto self-start" aria-label={titulo}>Cambiar</Button>
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>{titulo}</DialogTitle>
          <DialogDescription>{ayuda}</DialogDescription>
        </DialogHeader>
        {children(() => abrir(false))}
      </DialogContent>
    </Dialog>
  )
}

function Acciones({ texto, enviando }: { texto: string; enviando: boolean }) {
  return (
    <DialogFooter>
      <DialogClose asChild><Button variant="outline" type="button">Cancelar</Button></DialogClose>
      <Button type="submit" disabled={enviando}>{texto}</Button>
    </DialogFooter>
  )
}

function FormularioCorreo() {
  const cliente = useQueryClient()
  const cambio = useSolicitarCambioCorreo({ mutation: { gcTime: 0 } })
  const form = useForm({ resolver: zodResolver(esquemaCorreo), mode: 'onTouched', defaultValues: { correo_nuevo: '', contrasena: '' } })
  const [enviado, guardarEnviado] = useState('')

  async function enviar(data: z.infer<typeof esquemaCorreo>) {
    try {
      await cambio.mutateAsync({ data })
      guardarEnviado(data.correo_nuevo)
      form.reset()
      cambio.reset()
      await cliente.invalidateQueries({ queryKey: getMiIdentidadQueryKey() })
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  if (enviado) return (
    <>
      <p role="status" className="wrap-anywhere">Te mandamos un enlace a {enviado}. Tu correo no cambia hasta que lo abras.</p>
      <DialogClose asChild><Button>Entendido</Button></DialogClose>
    </>
  )
  return (
    <Form {...form}>
      <form noValidate onSubmit={form.handleSubmit(enviar)} className="flex flex-col gap-2">
        <Campo control={form.control} name="correo_nuevo" etiqueta="Correo nuevo" type="email" autoComplete="email" maxLength={254} />
        <Campo control={form.control} name="contrasena" etiqueta="Tu contraseña" autoComplete="current-password">
          {(props) => <CampoContrasena {...props} />}
        </Campo>
        <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
        <Acciones texto="Enviar enlace" enviando={form.formState.isSubmitting} />
      </form>
    </Form>
  )
}

function FormularioCelular({ cerrar }: { cerrar: () => void }) {
  const cliente = useQueryClient()
  const cambio = useCambiarCelular()
  const form = useForm({ resolver: zodResolver(esquemaCelular), mode: 'onTouched', defaultValues: { celular: '' } })

  async function enviar(data: z.infer<typeof esquemaCelular>) {
    try {
      await cambio.mutateAsync({ data })
      await cliente.invalidateQueries({ queryKey: getMiIdentidadQueryKey() })
      cerrar()
      toast.success('Guardamos tu número de celular.')
    } catch (e) {
      aplicarErrorApi(form, e)
    }
  }

  return (
    <Form {...form}>
      <form noValidate onSubmit={form.handleSubmit(enviar)} className="flex flex-col gap-2">
        <Campo control={form.control} name="celular" etiqueta="Celular nuevo" inputMode="numeric" autoComplete="tel-national" maxLength={10} />
        <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
        <Acciones texto="Guardar" enviando={form.formState.isSubmitting} />
      </form>
    </Form>
  )
}

export function CambiarCorreo() {
  return (
    <DialogoContacto titulo="Cambiar correo" ayuda="El enlace dura 24 horas. Al confirmar, se cerrarán todas tus sesiones.">
      {() => <FormularioCorreo />}
    </DialogoContacto>
  )
}

export function CambiarCelular() {
  return (
    <DialogoContacto titulo="Cambiar celular" ayuda="Escribe los 10 dígitos sin +52. El nuevo número quedará sin verificar.">
      {(cerrar) => <FormularioCelular cerrar={cerrar} />}
    </DialogoContacto>
  )
}
