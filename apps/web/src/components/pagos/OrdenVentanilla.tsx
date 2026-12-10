import { zodResolver } from '@hookform/resolvers/zod'
import { useQuery } from '@tanstack/react-query'
import { FileText } from 'lucide-react'
import { useForm } from 'react-hook-form'

import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { interpretarError } from '@/lib/api/cliente'
import { getPagoTramiteQueryOptions } from '@/lib/api/endpoints/pagos/pagos'
import { SolicitudReferenciaPago } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

import { useReferenciaPago } from './usePagar'

export function OrdenVentanilla({ folio, pagable, onCambio }: {
  folio: string
  pagable: boolean
  onCambio: () => Promise<unknown>
}) {
  const consulta = useQuery(getPagoTramiteQueryOptions(folio))
  const pago = consulta.data?.data
  const generar = useReferenciaPago(folio)
  const form = useForm<SolicitudReferenciaPago>({
    resolver: zodResolver(SolicitudReferenciaPago, { error: () => 'Escribe un correo válido' }),
    mode: 'onTouched',
    defaultValues: { metodo: 'bank_account', correo: '' },
  })
  const { errors, isSubmitting } = form.formState
  const orden = pago?.orden
  const vigente = orden?.estado === 'pendiente' && Date.parse(orden.fecha_limite) > Date.now()
  const tieneReferencia = vigente && pago?.cargos.some((cargo) =>
    Boolean(cargo.referencia) && ['in_progress', 'charge_pending'].includes(cargo.estado))
  const ruta = `/api/v1/tramites/${encodeURIComponent(folio)}`

  async function enviar(data: SolicitudReferenciaPago) {
    try {
      await generar.mutateAsync(data)
      await Promise.all([consulta.refetch(), onCambio()])
    } catch (e) {
      const error = interpretarError(e)
      if (error.campos.correo) form.setError('correo', { message: error.campos.correo })
      else form.setError('root', { message: error.detalle ?? error.message })
    }
  }

  if (!pagable && !pago?.recibo && !tieneReferencia) return null
  if (pago?.exento) return null

  return (
    <Panel titulo="Orden de pago en ventanilla">
      {pagable && orden?.estado !== 'pagada' && (
        <form className="grid gap-3" onSubmit={form.handleSubmit(enviar)} noValidate>
          <fieldset className="grid gap-2" disabled={isSubmitting}>
            <legend className="mb-2 text-sm font-semibold">Método de pago</legend>
            <label className="flex items-center gap-2">
              <input type="radio" value="bank_account" {...form.register('metodo')} />
              Transferencia SPEI
            </label>
            <label className="flex items-center gap-2">
              <input type="radio" value="store" {...form.register('metodo')} />
              Efectivo en tienda
            </label>
          </fieldset>
          <div>
            <label htmlFor="correo-orden" className="text-sm font-semibold">Correo de contacto</label>
            <Input id="correo-orden" type="email" autoComplete="off" aria-invalid={Boolean(errors.correo)}
              aria-describedby="error-correo-orden" {...form.register('correo')} />
            <p id="error-correo-orden" className="min-h-5 text-sm text-destructive">{errors.correo?.message}</p>
          </div>
          <Button className="w-full sm:w-52" type="submit" disabled={isSubmitting || consulta.isPending}>
            {isSubmitting ? 'Generando…' : 'Generar referencia'}
          </Button>
          <p role="alert" className="min-h-5 text-sm text-destructive">{errors.root?.message}</p>
        </form>
      )}
      <div className="grid gap-2">
        {pago?.recibo ? (
          <Button variant="outline" className="w-fit" asChild>
            <a href={`${ruta}/recibo`} download={`${pago.recibo.folio}.pdf`}><FileText aria-hidden /> Descargar recibo</a>
          </Button>
        ) : (
          <>
            <p className="min-h-5 text-sm" role="status">Pagar antes de {formatoFecha(vigente ? orden.fecha_limite : null)}</p>
            {tieneReferencia ? (
              <Button variant="outline" className="w-fit" asChild>
                <a href={`${ruta}/orden-pago`} download={`${folio.replace(/^CAT-/, 'OP-')}.pdf`}>
                  <FileText aria-hidden /> Descargar orden de pago
                </a>
              </Button>
            ) : (
              <Button variant="outline" className="w-fit" disabled><FileText aria-hidden /> Descargar orden de pago</Button>
            )}
          </>
        )}
      </div>
    </Panel>
  )
}
