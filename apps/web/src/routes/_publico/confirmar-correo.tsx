import { useQueryClient } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { CircleCheck, CircleX, LoaderCircle } from 'lucide-react'
import { useEffect, useRef } from 'react'

import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useConfirmarCorreo } from '@/lib/api/endpoints/cuentas/cuentas'
import { ConfirmarCorreoBody } from '@/lib/api/modelos/confirmarCorreoBody.zod'

export const Route = createFileRoute('/_publico/confirmar-correo')({
  validateSearch: ConfirmarCorreoBody.extend({ token: ConfirmarCorreoBody.shape.token.catch('') }),
  head: () => ({ meta: [{ title: 'Confirmar cambio de correo · Catastro Coatzacoalcos' }] }),
  component: ConfirmarCorreo,
})

function ConfirmarCorreo() {
  const { token } = Route.useSearch()
  const cliente = useQueryClient()
  const { mutate, status, error } = useConfirmarCorreo({
    mutation: { onSuccess: () => cliente.resetQueries() },
  })
  const enviado = useRef<string | null>(null)
  useEffect(() => {
    if (!token || enviado.current === token) return
    enviado.current = token
    mutate({ data: { token } })
  }, [mutate, token])

  const fallo = !token || status === 'error'
  const problema = error && interpretarError(error)
  return (
    <LayoutAcceso>
      <div role={fallo ? 'alert' : 'status'} className="flex min-h-80 flex-col items-center gap-4 py-6 text-center">
        {fallo ? (
          <>
            <CircleX className="size-14 text-destructive" aria-hidden />
            <h1 className="font-serif text-h2 font-normal">No pudimos cambiar tu correo</h1>
            <p>{problema?.campos.token ?? problema?.detalle ?? problema?.message ?? 'Falta el enlace. Pide otro en Mi identidad.'}</p>
          </>
        ) : status === 'success' ? (
          <>
            <CircleCheck className="size-14 text-primary" aria-hidden />
            <h1 className="font-serif text-h2 font-normal">Tu correo cambió.</h1>
            <p>Inicia sesión con el nuevo.</p>
          </>
        ) : (
          <>
            <LoaderCircle className="size-14 animate-spin text-primary motion-reduce:animate-none" aria-hidden />
            <h1 className="font-serif text-h2 font-normal">Confirmando tu correo…</h1>
          </>
        )}
        {(fallo || status === 'success') && <Button asChild><Link to="/ingreso">Iniciar sesión</Link></Button>}
      </div>
    </LayoutAcceso>
  )
}
