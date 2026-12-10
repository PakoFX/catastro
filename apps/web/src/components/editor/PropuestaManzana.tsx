import { useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'

import { DialogoFormulario } from '@/components/datos/DialogoFormulario'
import { Button } from '@/components/ui/button'
import { getCatalogoValoresQueryOptions, getPropuestasValorQueryKey } from '@/lib/api/endpoints/administracion/administracion'
import { useProponerManzanaOt } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudManzanaOt, type DetalleOrdenOutput } from '@/lib/api/modelos'
import type { Vertice } from '@/lib/ordenes'

export function PropuestaManzana({ id, lote, poligono, onCancelar, onEnviada }: {
  id: number
  lote: Vertice[]
  poligono: Vertice[]
  onCancelar: () => void
  onEnviada: (orden: DetalleOrdenOutput) => Promise<void>
}) {
  const queryClient = useQueryClient()
  const catalogo = useQuery(getCatalogoValoresQueryOptions())
  const proponer = useProponerManzanaOt()
  const regiones = catalogo.data?.data.regiones ?? []

  return (
    <div className="flex flex-col gap-2">
      <p className="text-sd text-muted-foreground">
        Traza el perímetro de la manzana alrededor del lote punteado. El Director decide la propuesta en Zonas y valores.
      </p>
      <div className="flex flex-wrap gap-2">
        <DialogoFormulario
          disparador={<Button disabled={poligono.length < 3 || regiones.length === 0}>Enviar propuesta</Button>}
          titulo="Proponer manzana nueva"
          descripcion="El lote quedará guardado en la orden mientras se revisa la propuesta."
          confirmar="Enviar propuesta"
          campos={[
            { nombre: 'objetivo', etiqueta: 'Región', tipo: 'opciones', opciones: regiones.map((r) => ({ valor: String(r.id), etiqueta: r.nombre })) },
            { nombre: 'numero', etiqueta: 'Número de manzana', tipo: 'number', ayuda: 'De 1 a 999' },
            { nombre: 'motivo', etiqueta: 'Motivo', tipo: 'area', minimo: 5 },
          ]}
          accion={async (v) => {
            const data = SolicitudManzanaOt.parse({ objetivo: Number(v.objetivo), numero: Number(v.numero), lote, poligono, motivo: v.motivo })
            const r = await proponer.mutateAsync({ id, data })
            await queryClient.invalidateQueries({ queryKey: [getPropuestasValorQueryKey()[0]] })
            await onEnviada(r.data)
            toast.success('Manzana propuesta al Director')
          }}
        />
        <Button variant="ghost" onClick={onCancelar}>Volver al lote</Button>
      </div>
      <p role="status" className="min-h-5 text-sd text-muted-foreground">
        {catalogo.isPending ? 'Cargando regiones…' : catalogo.isError ? 'No se pudieron cargar las regiones.' : regiones.length === 0 ? 'No hay regiones disponibles.' : ''}
      </p>
    </div>
  )
}
