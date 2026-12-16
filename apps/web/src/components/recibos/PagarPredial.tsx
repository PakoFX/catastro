import { useQuery } from '@tanstack/react-query'
import { Link, useNavigate } from '@tanstack/react-router'
import { useState } from 'react'
import { toast } from 'sonner'

import { Chip } from '@/components/datos/Chip'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { Skeleton } from '@/components/ui/skeleton'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError, textoError } from '@/lib/api/cliente'
import { getFichaQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { getAdeudoPredialQueryOptions, usePagarPredial } from '@/lib/api/endpoints/recibos/recibos'
import { formatoPesos } from '@/lib/formato'

/** RF-PAG-09: paga los bimestres más viejos primero. */
export function PagarPredial({ predio }: { predio: string }) {
  const navegar = useNavigate()
  const consulta = useQuery(getAdeudoPredialQueryOptions(predio))
  const pagar = usePagarPredial()
  const [elegidos, setElegidos] = useState<number>()
  const [cambiando, setCambiando] = useState(false)
  const a = consulta.data?.data
  const ficha = useQuery(getFichaQueryOptions(predio, {
    query: { enabled: !!a && !a.folio_en_curso && a.bimestres.length === 0 },
  }))
  if (consulta.isError)
    return (
      <p role="alert" className="text-destructive">
        {interpretarError(consulta.error).message}
      </p>
    )
  if (!a) return <Skeleton className="h-14 w-full" />
  if (a.folio_en_curso && !cambiando) {
    if (a.orden_vencida)
      return (
        <Panel titulo="Pagar predial">
          <p>Tu orden de pago anterior venció.</p>
          <BotonOtro predio={predio} cuantos={a.bimestres.length} />
        </Panel>
      )
    return (
      <Panel titulo="Pagar predial">
        <p>Ya empezaste un pago.</p>
        <div className="flex flex-wrap gap-2">
          <Button asChild>
            <Link to="/mis-tramites/$folio/pago" params={{ folio: a.folio_en_curso }}>
              Continuar con el pago
            </Link>
          </Button>
          {a.puede_cambiar_bimestres && (
            <Button type="button" variant="outline" onClick={() => setCambiando(true)}>
              Cambiar lo que voy a pagar
            </Button>
          )}
        </div>
      </Panel>
    )
  }
  if (a.bimestres.length === 0) {
    if (ficha.isPending) return <Skeleton className="h-14 w-full" />

    return (
      <p role="status" className="rounded-md bg-success-bg p-4 text-success-fg">
        {ficha.data?.data.exento
          ? 'Este predio está exento del pago predial.'
          : ficha.isError
            ? 'No hay predial por pagar.'
            : 'Estás al corriente: no hay predial por pagar.'}
      </p>
    )
  }

  const cuantos = Math.min(elegidos ?? a.bimestres.length, a.bimestres.length)
  // Centavos enteros: nada de sumar decimales flotantes.
  const total = a.bimestres.slice(0, cuantos).reduce((s, b) => s + Math.round(Number(b.saldo) * 100), 0) / 100
  async function abrir() {
    try {
      const { data } = await pagar.mutateAsync({ uuid: predio, data: { cuantos } })
      await navegar({ to: '/mis-tramites/$folio/pago', params: { folio: data.folio } })
    } catch (e) {
      toast.error(textoError(e))
    }
  }
  const nombre = (n: number) => `Predial ${a.bimestres[n]!.ejercicio}, bimestre ${a.bimestres[n]!.periodo}`
  return (
    <div className="flex flex-col gap-4">
      <Panel titulo="Pagar predial">
        <div className="flex flex-wrap items-end gap-4">
          <div className="grid w-full gap-1.5 sm:w-80">
            <Label htmlFor="hasta">Pagar hasta</Label>
            <Select value={String(cuantos)} onValueChange={(v) => setElegidos(Number(v))}>
              <SelectTrigger id="hasta" className="w-full">
                <SelectValue />
              </SelectTrigger>
              <SelectContent>
                {a.bimestres.map((b, i) => (
                  <SelectItem key={b.id} value={String(i + 1)}>
                    {nombre(i)}
                  </SelectItem>
                ))}
              </SelectContent>
            </Select>
          </div>
          <p className="font-semibold">
            {cuantos} {cuantos === 1 ? 'bimestre' : 'bimestres'} · {formatoPesos(total.toFixed(2))}
          </p>
          <div className="flex flex-wrap gap-2">
            <Button disabled={pagar.isPending} onClick={() => void abrir()}>
              {pagar.isPending ? 'Abriendo…' : 'Continuar al pago'}
            </Button>
            {cambiando && (
              <Button type="button" variant="ghost" disabled={pagar.isPending} onClick={() => setCambiando(false)}>
                Cancelar
              </Button>
            )}
          </div>
        </div>
        <p className="text-sd text-muted-foreground">
          Se pagan del más viejo ({nombre(0)}) al más nuevo.
        </p>
      </Panel>
      <MarcoTabla>
        <Table movil="filas" aria-label="Bimestres por pagar">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Periodo</TableHead>
              <TableHead className="text-right">Importe</TableHead>
              <TableHead>En este pago</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {a.bimestres.map((b, i) => {
              const incluido = i < cuantos
              return (
                <TableRow key={b.id}>
                  <TableCell etiquetaMovil="Periodo" className="font-semibold">{nombre(i)}</TableCell>
                  <TableCell etiquetaMovil="Importe" className="font-semibold tabular-nums sm:text-right">{formatoPesos(b.saldo)}</TableCell>
                  <TableCell etiquetaMovil="En este pago">
                    <Chip tono={incluido ? 'exito' : 'neutro'} tamano="chico">
                      {incluido ? 'Incluido' : 'Después'}
                    </Chip>
                  </TableCell>
                </TableRow>
              )
            })}
          </TableBody>
        </Table>
      </MarcoTabla>
    </div>
  )
}

/** Si la orden del pago empezado venció, el servidor la cierra y abre otra con la deuda de hoy. */
function BotonOtro({ predio, cuantos }: { predio: string; cuantos: number }) {
  const navegar = useNavigate()
  const pagar = usePagarPredial()
  return (
    <Button
      variant="ghost"
      className="self-start"
      disabled={pagar.isPending || cuantos === 0}
      onClick={() =>
        void pagar.mutateAsync({ uuid: predio, data: { cuantos } }).then(
          ({ data }) => navegar({ to: '/mis-tramites/$folio/pago', params: { folio: data.folio } }),
          (e) => toast.error(textoError(e)),
        )
      }
    >
      Mi orden venció: abrir otra
    </Button>
  )
}
