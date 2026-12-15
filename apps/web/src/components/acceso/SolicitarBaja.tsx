import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState, type ComponentProps } from 'react'
import { useForm } from 'react-hook-form'
import { toast } from 'sonner'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { CampoContrasena } from '@/components/acceso/CampoContrasena'
import { ErrorFormulario } from '@/components/acceso/ErrorFormulario'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Form } from '@/components/ui/form'
import { Textarea } from '@/components/ui/textarea'
import { getMiSolicitudBajaQueryOptions, useSolicitarBaja } from '@/lib/api/endpoints/cuentas/cuentas'
import { SolicitarBajaBody } from '@/lib/api/modelos/solicitarBajaBody.zod'
import { formatoFecha } from '@/lib/formato'
import { aplicarErrorApi } from '@/lib/formulario'
import { pideSegundoFactorReciente } from '@/lib/segundo-factor'

// El esquema generado del contrato, con los mensajes de la pantalla.
const esquema = SolicitarBajaBody.extend({
  motivo: z.string().trim().min(10, 'Escribe por qué, con al menos 10 letras').max(1000, 'Escribe como máximo 1000 caracteres'),
  contrasena: z.string().min(1, 'Escribe tu contraseña'),
})
type Datos = z.infer<typeof esquema>

/**
 * #914: el ciudadano o la persona moral no elimina su cuenta: solicita la baja con un motivo y su contraseña, y el
 * Administrador la acepta o la rechaza. Aquí ve en qué va su solicitud.
 */
export function SolicitarBaja() {
  const [abierto, setAbierto] = useState(false)
  const solicitar = useSolicitarBaja()
  const queryClient = useQueryClient()
  const consulta = getMiSolicitudBajaQueryOptions()
  const mia = useQuery({ ...consulta, retry: false })
  const solicitud = mia.data?.data.solicitud
  const form = useForm<Datos>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { motivo: '', contrasena: '' } })

  async function enviar(datos: Datos) {
    try {
      await solicitar.mutateAsync({ data: datos })
    } catch (e) {
      // El 403 de segundo factor lo atiende main.tsx: lleva a confirmarlo y regresa aquí.
      if (!pideSegundoFactorReciente(e)) aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    form.reset()
    await queryClient.invalidateQueries({ queryKey: consulta.queryKey })
    toast.success('Recibimos tu solicitud de baja. Te avisaremos por correo.')
  }

  if (solicitud?.estado === 'pendiente') {
    return (
      <Panel titulo="Baja de mi cuenta" className="gap-2">
        <p role="status" className="text-sd">
          Pediste la baja de tu cuenta el {formatoFecha(solicitud.pedida_en)}. La está revisando la administración y te avisaremos por correo.
          Mientras tanto, tu cuenta sigue activa.
        </p>
      </Panel>
    )
  }

  return (
    <Panel titulo="Baja de mi cuenta" className="gap-3">
      {solicitud?.estado === 'rechazada' && (
        <p role="status" className="text-sd">
          Tu solicitud del {formatoFecha(solicitud.pedida_en)} no se aceptó
          {solicitud.motivo_decision ? `: ${solicitud.motivo_decision}` : '.'} Si lo necesitas, puedes volver a pedirla.
        </p>
      )}
      <p className="text-sd text-muted-foreground">
        Si ya no quieres usar tu cuenta, pide la baja. La administración la revisa y te avisa por correo. Tus predios, recibos y trámites terminados
        siguen en el padrón del municipio. Si tienes trámites abiertos, espera a que terminen.
      </p>
      <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a || form.reset())}>
        <DialogTrigger asChild>
          <Button variant="outline" className="w-fit">
            Solicitar la baja
          </Button>
        </DialogTrigger>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Solicitar la baja de mi cuenta</DialogTitle>
            <DialogDescription>Cuéntanos por qué y escribe tu contraseña para confirmar que eres tú.</DialogDescription>
          </DialogHeader>
          <Form {...form}>
            <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
              <Campo control={form.control} name="motivo" etiqueta="¿Por qué quieres la baja?">
                {(p) => <Textarea rows={3} maxLength={1000} {...(p as ComponentProps<'textarea'>)} />}
              </Campo>
              <Campo control={form.control} name="contrasena" etiqueta="Contraseña">
                {(p) => <CampoContrasena autoComplete="current-password" {...p} />}
              </Campo>
              <ErrorFormulario enDialogo mensaje={form.formState.errors.root?.message} />
              <DialogFooter>
                <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                  Cancelar
                </Button>
                <Button type="submit" disabled={form.formState.isSubmitting}>
                  Enviar solicitud
                </Button>
              </DialogFooter>
            </form>
          </Form>
        </DialogContent>
      </Dialog>
    </Panel>
  )
}
