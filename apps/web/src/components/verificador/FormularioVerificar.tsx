import { zodResolver } from '@hookform/resolvers/zod'
import { useNavigate } from '@tanstack/react-router'
import { Info, ScanQrCode } from 'lucide-react'
import { useRef, useState } from 'react'
import { useForm } from 'react-hook-form'
import { z } from 'zod'

import { Campo } from '@/components/acceso/Campo'
import { Button } from '@/components/ui/button'
import { Form } from '@/components/ui/form'

import { leerQr } from './leerQr'

const UUID = /[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}/i

/** Acepta el código suelto o el enlace completo del QR (`…/v/<código>`). */
export const extraerCodigo = (texto: string) => texto.match(UUID)?.[0].toLowerCase() ?? null

const esquema = z.object({
  codigo: z
    .string()
    .trim()
    .refine((t) => extraerCodigo(t) !== null, 'Pega el enlace o el código del QR'),
})

/**
 * Pegar el código o escanear el QR. `etiqueta` es la del campo: cambia si ya se está viendo un documento. No se busca por folio: los folios son
 * consecutivos y permitirían recorrer los documentos de todos.
 */
export function FormularioVerificar({ etiqueta = 'Código o enlace del QR' }: { etiqueta?: string }) {
  const navigate = useNavigate()
  const archivo = useRef<HTMLInputElement>(null)
  const [aviso, setAviso] = useState('')
  const form = useForm({ resolver: zodResolver(esquema), mode: 'onTouched', defaultValues: { codigo: '' } })

  const ir = (codigo: string) => navigate({ to: '/v/$uuid', params: { uuid: codigo } })

  async function escaneado(f?: File) {
    if (!f) return
    const texto = await leerQr(f)
    const codigo = texto && extraerCodigo(texto)
    if (codigo) {
      setAviso('')
      await ir(codigo)
    } else {
      setAviso(
        texto === undefined
          ? 'Tu navegador no lee códigos QR: abre la cámara del teléfono, apunta al código y toca el enlace.'
          : 'No encontramos un código del Catastro en la foto; intenta de nuevo con más luz.',
      )
    }
    if (archivo.current) archivo.current.value = ''
  }

  return (
    <div className="flex flex-col gap-3 rounded-2xl border border-border bg-card p-4 text-card-foreground sm:p-6">
      <p role="note" className="flex gap-2 rounded-md bg-info-bg p-3 text-sd text-info-fg">
        <Info className="mt-0.5 size-4 shrink-0" aria-hidden />
        Por privacidad no mostramos nombres ni montos. Compara el folio con el documento impreso.
      </p>
      <Form {...form}>
        <form onSubmit={form.handleSubmit((d) => ir(extraerCodigo(d.codigo) ?? ''))} noValidate className="flex flex-col gap-1">
          <Campo
            control={form.control}
            name="codigo"
            etiqueta={etiqueta}
            placeholder="Enlace del QR o código de verificación"
            autoComplete="off"
            spellCheck={false}
          />
          <Button type="submit" variant="outline">
            Verificar
          </Button>
        </form>
      </Form>
      <input
        ref={archivo}
        type="file"
        accept="image/*"
        capture="environment"
        className="sr-only"
        tabIndex={-1}
        aria-hidden
        onChange={(e) => escaneado(e.target.files?.[0])}
      />
      <Button onClick={() => archivo.current?.click()}>
        <ScanQrCode aria-hidden /> Escanear código QR
      </Button>
      {/* Renglón reservado para el aviso del escáner. */}
      <p role="alert" className="min-h-10 text-sd text-destructive">
        {aviso}
      </p>
    </div>
  )
}
