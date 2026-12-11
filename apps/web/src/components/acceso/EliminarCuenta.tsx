import { zodResolver } from '@hookform/resolvers/zod'
import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { useState } from 'react'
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
import { useEliminarCuenta } from '@/lib/api/endpoints/cuentas/cuentas'
import { EliminarCuentaBody } from '@/lib/api/modelos/eliminarCuentaBody.zod'
import { aplicarErrorApi } from '@/lib/formulario'
import { pideSegundoFactorReciente } from '@/lib/segundo-factor'

// El esquema generado del contrato, con el mensaje de la pantalla.
const esquema = EliminarCuentaBody.extend({ contrasena: z.string().min(1, 'Escribe tu contraseña') })
type Datos = z.infer<typeof esquema>

/**
 * #837: el ciudadano o la persona moral elimina su cuenta con su contraseña. Lo del padrón (predios, recibos, trámites
 * terminados) se queda; si vuelve a registrarse y valida su identidad, lo ve otra vez.
 */
export function EliminarCuenta() {
  const [abierto, setAbierto] = useState(false)
  const eliminar = useEliminarCuenta()
  const queryClient = useQueryClient()
  const navegar = useNavigate()
  const form = useForm<Datos>({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { contrasena: '' } })

  async function enviar(datos: Datos) {
    try {
      await eliminar.mutateAsync({ data: datos })
    } catch (e) {
      // El 403 de segundo factor lo atiende main.tsx: lleva a confirmarlo y regresa aquí.
      if (!pideSegundoFactorReciente(e)) aplicarErrorApi(form, e)
      return
    }
    setAbierto(false)
    queryClient.clear()
    toast.success('Eliminamos tu cuenta. Te mandamos un correo de confirmación.')
    await navegar({ to: '/' })
  }

  return (
    <Panel titulo="Eliminar mi cuenta" className="gap-3">
      <p className="text-sd text-muted-foreground">
        Tu cuenta se elimina y se cierran todas tus sesiones. Tus predios, recibos y trámites terminados siguen en el padrón del municipio: si un día
        creas otra cuenta con tus mismos datos y validas tu identidad, los vuelves a ver. Si tienes trámites abiertos, primero espera a que terminen o
        cancélalos.
      </p>
      <Dialog open={abierto} onOpenChange={(a) => (setAbierto(a), a || form.reset())}>
        <DialogTrigger asChild>
          <Button variant="outline" className="w-fit text-destructive">
            Eliminar mi cuenta
          </Button>
        </DialogTrigger>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Eliminar mi cuenta</DialogTitle>
            <DialogDescription>No se puede deshacer. Para confirmar que eres tú, escribe tu contraseña.</DialogDescription>
          </DialogHeader>
          <Form {...form}>
            <form onSubmit={form.handleSubmit(enviar)} noValidate className="flex flex-col gap-2">
              <ErrorFormulario mensaje={form.formState.errors.root?.message} />
              <Campo control={form.control} name="contrasena" etiqueta="Contraseña">
                {(p) => <CampoContrasena autoComplete="current-password" {...p} />}
              </Campo>
              <DialogFooter>
                <Button type="button" variant="outline" onClick={() => setAbierto(false)}>
                  Cancelar
                </Button>
                <Button type="submit" variant="destructive" disabled={form.formState.isSubmitting}>
                  Eliminar mi cuenta
                </Button>
              </DialogFooter>
            </form>
          </Form>
        </DialogContent>
      </Dialog>
    </Panel>
  )
}
