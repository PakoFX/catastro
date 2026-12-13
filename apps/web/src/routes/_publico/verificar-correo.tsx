import { Link, createFileRoute } from '@tanstack/react-router'
import { CircleCheck, CircleX, LoaderCircle } from 'lucide-react'
import { useEffect, useRef } from 'react'
import { z } from 'zod'

import { ReenviarEnlace } from '@/components/acceso/ReenviarEnlace'
import { LayoutAcceso } from '@/components/acceso/LayoutAcceso'
import { Button } from '@/components/ui/button'
import { interpretarError } from '@/lib/api/cliente'
import { useVerificarCorreo } from '@/lib/api/endpoints/cuentas/cuentas'

export const Route = createFileRoute('/_publico/verificar-correo')({
  validateSearch: z.object({ token: z.string().catch('') }),
  head: () => ({ meta: [{ title: 'Verificar correo · Catastro Coatzacoalcos' }] }),
  component: VerificarCorreo,
})

function VerificarCorreo() {
  const { token } = Route.useSearch()
  const { mutate, status, data, error } = useVerificarCorreo()
  const yaVerificado = data?.data.ya_verificado === true
  // El token es de un solo uso: el ref evita el segundo envío del doble montaje de StrictMode.
  const enviado = useRef(false)
  useEffect(() => {
    if (enviado.current) return
    enviado.current = true
    mutate({ data: { token } })
  }, [mutate, token])

  return (
    <LayoutAcceso>
      <div role={status === 'error' ? 'alert' : 'status'} className="flex min-h-80 flex-col items-center gap-4 py-6 text-center">
        {status === 'success' ? (
          <>
            <CircleCheck className="size-14 text-primary" aria-hidden />
            <h1 className="font-serif text-h2 font-normal">{yaVerificado ? 'Tu correo ya está confirmado' : 'Correo verificado'}</h1>
            <p className="text-muted-foreground">
              Inicia sesión con el correo que registraste y tu contraseña. En «Mis predios» encontrarás las opciones para agregar un predio y, si necesitas validar tu identidad, el enlace a «Mi identidad».
            </p>
            <Button asChild>
              <Link to="/ingreso" search={{ volver: '/mis-predios' }}>Iniciar sesión</Link>
            </Button>
          </>
        ) : status === 'error' ? (
          <>
            <CircleX className="size-14 text-destructive" aria-hidden />
            <h1 className="font-serif text-h2 font-normal">No pudimos verificar tu correo</h1>
            <p className="text-muted-foreground">{interpretarError(error).detalle ?? 'Este enlace ya no funciona. Abre el último correo que te enviamos o pide otro enlace.'}</p>
            <ReenviarEnlace />
            <Link to="/ingreso" className="font-semibold text-primary underline">
              Ir a iniciar sesión
            </Link>
          </>
        ) : (
          <>
            <LoaderCircle className="size-14 animate-spin text-primary motion-reduce:animate-none" aria-hidden />
            <h1 className="font-serif text-h2 font-normal">Verificando tu correo…</h1>
          </>
        )}
      </div>
    </LayoutAcceso>
  )
}
