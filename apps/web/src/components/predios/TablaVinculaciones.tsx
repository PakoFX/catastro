import { useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'

import { Chip } from '@/components/datos/Chip'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import {
  getSolicitudesVinculacionQueryKey,
  getSolicitudesVinculacionQueryOptions,
  useDecidirVinculacion,
} from '@/lib/api/endpoints/predios/predios'
import { formatoClave, formatoFecha } from '@/lib/formato'

const ESTADOS: Record<string, { etiqueta: string; tono: 'aviso' | 'exito' | 'error' }> = {
  pendiente: { etiqueta: 'Por revisar', tono: 'aviso' },
  aprobada: { etiqueta: 'Aprobada', tono: 'exito' },
  rechazada: { etiqueta: 'Rechazada', tono: 'error' },
}

/**
 * RF-VIN-05 (EVE-8): el Gestor decide los predios que solo coinciden por nombre. Compara a la persona de la cuenta
 * con el dueño del padrón; al aprobar, el predio queda vinculado a la cuenta.
 */
export function TablaVinculaciones() {
  const queryClient = useQueryClient()
  const lista = useQuery(getSolicitudesVinculacionQueryOptions())
  const decidir = useDecidirVinculacion()
  async function decision(id: number, d: 'aprueba' | 'rechaza', motivo?: string) {
    await decidir.mutateAsync({ id, data: { decision: d, motivo: motivo ?? null } })
    await queryClient.invalidateQueries({ queryKey: getSolicitudesVinculacionQueryKey() })
    toast.success(d === 'aprueba' ? 'Predio vinculado a la cuenta' : 'Solicitud rechazada')
  }
  const solicitudes = lista.data?.data
  return (
    <section aria-labelledby="vinculaciones" className="flex flex-col gap-3">
      <h2 id="vinculaciones" className="text-lg font-semibold">
        Vinculaciones por nombre
      </h2>
      <MarcoTabla>
        <Table movil="filas" aria-label="Vinculaciones por nombre">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Predio</TableHead>
              <TableHead>Cuenta</TableHead>
              <TableHead>Dueño en el padrón</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Decisión</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={5} />
            ) : lista.isError ? (
              <FilaMensaje columnas={5} error>
                {interpretarError(lista.error).message}
              </FilaMensaje>
            ) : solicitudes?.length === 0 ? (
              <FilaMensaje columnas={5}>No hay solicitudes de vinculación por nombre.</FilaMensaje>
            ) : (
              solicitudes?.map((s) => {
                const e = ESTADOS[s.estado] ?? { etiqueta: s.estado, tono: 'aviso' as const }
                return (
                  <TableRow key={s.id}>
                    <TableCell etiquetaMovil="Predio">
                      <span className="font-mono">{formatoClave(s.clave)}</span>
                      <span className="block text-sd text-muted-foreground">{s.colonia ?? 'Colonia sin registrar'}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Cuenta" className="whitespace-normal break-words">
                      {s.cuenta_nombre}
                      <span className="block font-mono text-sd text-muted-foreground">{s.cuenta_curp}</span>
                      <span className="block text-sd text-muted-foreground">{s.cuenta_correo}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Dueño en el padrón" className="whitespace-normal break-words">
                      {s.dueno_nombre}
                      <span className="block font-mono text-sd text-muted-foreground">{s.dueno_curp}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Estado" className="whitespace-normal">
                      <Chip tono={e.tono} tamano="chico">
                        {e.etiqueta}
                      </Chip>
                      <span className="block text-sd text-muted-foreground">Pedida el {formatoFecha(s.creada_en)}</span>
                      {s.motivo && <span className="block text-sd text-muted-foreground">{s.motivo}</span>}
                    </TableCell>
                    <TableCell etiquetaMovil="Decisión">
                      {s.estado === 'pendiente' ? (
                        <div className="flex flex-col items-stretch gap-2">
                          <DialogoMotivo
                            disparador={<Button size="sm">Aprobar</Button>}
                            titulo="Aprobar la vinculación"
                            descripcion={`${s.cuenta_nombre ?? 'La cuenta'} verá el predio ${formatoClave(s.clave)}. Apruébala solo si comprobaste que es el dueño del padrón.`}
                            confirmar="Aprobar"
                            variante="default"
                            accion={() => decision(s.id, 'aprueba')}
                          />
                          <DialogoMotivo
                            disparador={
                              <Button size="sm" variant="outline">
                                Rechazar
                              </Button>
                            }
                            titulo="Rechazar la vinculación"
                            descripcion="La persona verá tu motivo y no verá el predio."
                            confirmar="Rechazar"
                            minimo={5}
                            accion={(motivo) => decision(s.id, 'rechaza', motivo)}
                          />
                        </div>
                      ) : (
                        '—'
                      )}
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </MarcoTabla>
    </section>
  )
}
