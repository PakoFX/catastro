import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { Upload } from 'lucide-react'
import { useRef } from 'react'
import { toast } from 'sonner'

import { Chip } from '@/components/datos/Chip'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { getMiIdentidadQueryKey, getMiIdentidadQueryOptions, useSubirDocumentoIdentidad } from '@/lib/api/endpoints/cuentas/cuentas'
import { formatoFecha } from '@/lib/formato'
import { ESTADOS_IDENTIDAD } from '@/lib/identidad'
import { exigirSesion } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/identidad')({
  beforeLoad: ({ context, location }) => exigirSesion(context.queryClient, location.href, ['predio:ver:propios', 'predio:ver:instrumento']),
  head: () => ({ meta: [{ title: 'Mi identidad · Catastro Coatzacoalcos' }] }),
  component: MiIdentidad,
})

/** RF-CTA-13, RF-MOR-01/02: documentos de identidad de la cuenta y en qué van. */
function MiIdentidad() {
  const queryClient = useQueryClient()
  const consulta = useQuery(getMiIdentidadQueryOptions())
  const subir = useSubirDocumentoIdentidad()
  const i = consulta.data?.data

  async function enviar(clave: string, nombre: string, archivo: File) {
    try {
      const r = await subir.mutateAsync({ data: { tipo: clave, archivo } })
      queryClient.setQueryData(getMiIdentidadQueryKey(), { ...consulta.data!, data: r.data })
      toast.success(`${nombre}: recibido`)
    } catch (e) {
      toast.error(interpretarError(e).message)
    }
  }

  const estado = ESTADOS_IDENTIDAD[i?.estado ?? ''] ?? ESTADOS_IDENTIDAD.sin_enviar!
  const abierta = !!i && !i.probada && i.estado !== 'rechazada'
  return (
    <div className="mx-auto flex max-w-3xl flex-col gap-6 px-4 py-8 sm:px-6">
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="font-serif text-h1">Mi identidad</h1>
          <p className="text-b1 text-muted-foreground">
            {i?.tipo_persona === 'moral'
              ? 'Hasta que validemos a tu empresa no puedes ver predios ni iniciar trámites.'
              : 'Para ver los predios que ya están a tu nombre, vincula uno con el folio de su recibo o valida tu identidad aquí.'}
          </p>
        </div>
        {i && <Chip tono={estado.tono}>{estado.etiqueta}</Chip>}
      </header>
      {consulta.isError && (
        <p role="alert" className="text-destructive">
          {interpretarError(consulta.error).message}
        </p>
      )}
      {!i ? (
        <Skeleton className="h-64 w-full" />
      ) : (
        <>
          {i.motivo && !i.probada && (
            <p role="alert" className="rounded-md border border-warning-fg/30 bg-warning-bg p-4 text-warning-fg">
              {i.motivo}
            </p>
          )}
          <Panel titulo="Documentos">
            <ul className="flex flex-col divide-y">
              {i.documentos.map((d) => (
                <li key={d.clave} className="flex flex-wrap items-center justify-between gap-3 py-3">
                  <span className="flex flex-col">
                    <span className="font-semibold">{d.nombre}</span>
                    <span className="text-sd text-muted-foreground">{d.subido_en ? `Recibido el ${formatoFecha(d.subido_en)}` : 'Falta'}</span>
                  </span>
                  {abierta && <BotonArchivo nombre={d.nombre} reemplazo={!!d.subido_en} ocupado={subir.isPending} onElegir={(a) => void enviar(d.clave, d.nombre, a)} />}
                </li>
              ))}
            </ul>
            <p className="text-sd text-muted-foreground">PDF, JPG o PNG de hasta 15 MB. Al completarlos pasan a revisión.</p>
          </Panel>
        </>
      )}
    </div>
  )
}

function BotonArchivo({ nombre, reemplazo, ocupado, onElegir }: { nombre: string; reemplazo: boolean; ocupado: boolean; onElegir: (a: File) => void }) {
  const entrada = useRef<HTMLInputElement>(null)
  return (
    <>
      <input
        ref={entrada}
        type="file"
        accept="application/pdf,image/jpeg,image/png"
        className="sr-only"
        tabIndex={-1}
        aria-hidden
        onChange={(e) => {
          const archivo = e.target.files?.[0]
          e.target.value = ''
          if (archivo) onElegir(archivo)
        }}
      />
      <Button variant={reemplazo ? 'outline' : 'default'} disabled={ocupado} onClick={() => entrada.current?.click()}>
        <Upload aria-hidden /> {reemplazo ? 'Subir de nuevo' : 'Subir'}
        <span className="sr-only"> {nombre}</span>
      </Button>
    </>
  )
}
