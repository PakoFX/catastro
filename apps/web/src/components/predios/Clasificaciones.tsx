import { useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'

import { Chip } from '@/components/datos/Chip'
import { DialogoFormulario } from '@/components/datos/DialogoFormulario'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ErrorApi, interpretarError } from '@/lib/api/cliente'
import {
  buscar,
  ficha,
  getPropuestasClasificacionQueryKey,
  getPropuestasClasificacionQueryOptions,
  useDecidirClasificacion,
  useProponerClasificacion,
} from '@/lib/api/endpoints/predios/predios'
import { formatoClave, formatoFecha } from '@/lib/formato'

/** Clasificaciones de un predio (`catalogo.tipo_registro`). */
export const CLASIFICACIONES: Record<string, string> = {
  privado: 'Privado',
  dominio_publico_municipal: 'Bien municipal',
  ejido: 'Ejido',
  institucion: 'Institución',
}

const ESTADOS: Record<string, { etiqueta: string; tono: 'aviso' | 'exito' | 'error' }> = {
  por_autorizar: { etiqueta: 'Por autorizar', tono: 'aviso' },
  aprobada: { etiqueta: 'Aprobada', tono: 'exito' },
  rechazada: { etiqueta: 'Rechazada', tono: 'error' },
}

/** RF-MOV-06 (EVE-11): el Gestor propone cambiar la clasificación de un predio por su clave; el Director la autoriza. */
export function DialogoProponerClasificacion() {
  const queryClient = useQueryClient()
  const proponer = useProponerClasificacion()
  return (
    <DialogoFormulario
      disparador={<Button variant="outline">Cambiar clasificación</Button>}
      titulo="Cambiar la clasificación de un predio"
      descripcion="El predio no cambia hasta que el Director lo autoriza."
      confirmar="Proponer"
      campos={[
        { nombre: 'clave', etiqueta: 'Clave catastral', ayuda: '22 dígitos', vista: (clave) => <PredioDeLaClave clave={clave} /> },
        {
          nombre: 'tipo_registro',
          etiqueta: 'Nueva clasificación',
          tipo: 'opciones',
          opciones: Object.entries(CLASIFICACIONES).map(([valor, etiqueta]) => ({ valor, etiqueta })),
        },
        { nombre: 'motivo', etiqueta: 'Motivo', tipo: 'area', minimo: 5 },
      ]}
      accion={async (v) => {
        const clave = v.clave!.replace(/\D/g, '')
        const encontrado = clave.length === 22 ? (await buscar({ q: clave, por_pagina: 5 })).data.elementos.find((p) => p.clave === clave) : undefined
        if (!encontrado) throw new ErrorApi(422, { title: 'Revisa la clave', campos: { clave: 'No hay un predio activo con esa clave' } })
        await proponer.mutateAsync({ uuid: encontrado.uuid, data: { tipo_registro: v.tipo_registro!, motivo: v.motivo! } })
        await queryClient.invalidateQueries({ queryKey: getPropuestasClasificacionQueryKey() })
        toast.success('Propuesta enviada al Director')
      }}
    />
  )
}

/** #696: con la clave completa, el diálogo muestra la clasificación de hoy y el titular antes de proponer. */
function PredioDeLaClave({ clave }: { clave: string }) {
  const digitos = clave.replace(/\D/g, '')
  const predio = useQuery({
    queryKey: ['clasificacion-predio', digitos],
    queryFn: async ({ signal }) => {
      const encontrado = (await buscar({ q: digitos, por_pagina: 5 }, { signal })).data.elementos.find((p) => p.clave === digitos)
      return encontrado ? (await ficha(encontrado.uuid, { signal })).data : null
    },
    enabled: digitos.length === 22,
  })
  if (digitos.length !== 22 || predio.isError) return null
  return (
    <p role="status" className="-mt-1 rounded-sm bg-muted p-3 text-sd">
      {predio.isPending
        ? 'Buscando el predio…'
        : predio.data
          ? `Hoy: ${CLASIFICACIONES[predio.data.tipo_registro] ?? predio.data.tipo_registro} · Titular: ${predio.data.titular ?? 'sin titular'}`
          : 'Esa clave no corresponde a un predio activo.'}
    </p>
  )
}

/** Propuestas de cambio de clasificación. Con `decide`, el Director aprueba o rechaza las que no son suyas. */
export function TablaClasificaciones({ decide }: { decide: boolean }) {
  const queryClient = useQueryClient()
  const lista = useQuery(getPropuestasClasificacionQueryOptions())
  const decidir = useDecidirClasificacion()
  async function decision(id: number, d: 'aprueba' | 'rechaza', motivo?: string) {
    await decidir.mutateAsync({ id, data: { decision: d, motivo: motivo ?? null } })
    await queryClient.invalidateQueries({ queryKey: getPropuestasClasificacionQueryKey() })
    toast.success(d === 'aprueba' ? 'Clasificación aprobada' : 'Propuesta rechazada')
  }
  const propuestas = lista.data?.data
  return (
    <section aria-labelledby="clasificaciones" className="flex flex-col gap-3">
      <h2 id="clasificaciones" className="text-lg font-semibold">
        Cambios de clasificación
      </h2>
      <MarcoTabla>
        <Table movil="filas" aria-label="Cambios de clasificación">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Predio</TableHead>
              <TableHead>Cambio</TableHead>
              <TableHead>Motivo</TableHead>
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
            ) : propuestas?.length === 0 ? (
              <FilaMensaje columnas={5}>No hay cambios de clasificación.</FilaMensaje>
            ) : (
              propuestas?.map((p) => {
                const e = ESTADOS[p.estado] ?? { etiqueta: p.estado, tono: 'aviso' as const }
                return (
                  <TableRow key={p.id}>
                    <TableCell etiquetaMovil="Predio" className="font-mono">
                      {formatoClave(p.clave)}
                    </TableCell>
                    <TableCell etiquetaMovil="Cambio" className="whitespace-normal">
                      {CLASIFICACIONES[p.anterior] ?? p.anterior} → {CLASIFICACIONES[p.nueva] ?? p.nueva}
                    </TableCell>
                    <TableCell etiquetaMovil="Motivo" className="min-w-48 whitespace-normal">
                      {p.motivo}
                      {p.motivo_decision && <span className="block text-sd text-muted-foreground">Director: {p.motivo_decision}</span>}
                    </TableCell>
                    <TableCell etiquetaMovil="Estado">
                      <Chip tono={e.tono} tamano="chico">
                        {e.etiqueta}
                      </Chip>
                      <span className="block text-sd text-muted-foreground">Propuesta el {formatoFecha(p.propuesta_en)}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Decisión">
                      {decide && p.estado === 'por_autorizar' && !p.mia ? (
                        <div className="flex flex-col items-stretch gap-2">
                          <DialogoMotivo
                            disparador={<Button size="sm">Aprobar</Button>}
                            titulo="Aprobar el cambio de clasificación"
                            descripcion={`El predio ${formatoClave(p.clave)} pasa a ${CLASIFICACIONES[p.nueva] ?? p.nueva}.`}
                            confirmar="Aprobar"
                            variante="default"
                            accion={() => decision(p.id, 'aprueba')}
                          />
                          <DialogoMotivo
                            disparador={
                              <Button size="sm" variant="outline">
                                Rechazar
                              </Button>
                            }
                            titulo="Rechazar el cambio de clasificación"
                            descripcion="El Gestor verá tu motivo; el predio se queda como está."
                            confirmar="Rechazar"
                            minimo={5}
                            accion={(motivo) => decision(p.id, 'rechaza', motivo)}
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
