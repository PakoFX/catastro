import { useNavigate } from '@tanstack/react-router'
import { useState } from 'react'
import { z } from 'zod'

import { extraerCodigo } from '@/components/verificador/FormularioVerificar'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'

const codigoQr = z.string().transform(extraerCodigo).pipe(z.string().uuid())

export function VerificarFolio() {
  const navegar = useNavigate()
  const [error, setError] = useState(false)

  return (
    <section className="flex flex-wrap items-center justify-between gap-8 rounded-xl bg-secondary p-6 text-secondary-foreground md:p-8">
      <div className="flex max-w-xl flex-col gap-2">
        <h2 className="text-sh0">¿Te entregaron una cédula o constancia?</h2>
        <p>Escanea su código QR o pega el enlace o código de verificación para confirmar que es auténtica y sigue vigente.</p>
      </div>
      <form
        className="flex max-w-full flex-wrap items-end gap-3"
        noValidate
        onSubmit={(evento) => {
          evento.preventDefault()
          const codigo = codigoQr.safeParse(new FormData(evento.currentTarget).get('codigo'))
          setError(!codigo.success)
          if (codigo.success) void navegar({ to: '/v/$uuid', params: { uuid: codigo.data } })
        }}
      >
        <div className="grid min-w-0 flex-1 gap-2">
          <Label htmlFor="codigo-portada">Enlace o código del QR</Label>
          <Input id="codigo-portada" name="codigo" aria-required autoComplete="off" spellCheck={false} aria-invalid={error} aria-describedby="error-codigo-portada" />
          <p id="error-codigo-portada" role="alert" className="min-h-5 text-sd">
            {error && 'Pega el enlace o el código del QR.'}
          </p>
        </div>
        <Button type="submit" className="mb-7">Verificar</Button>
      </form>
    </section>
  )
}
