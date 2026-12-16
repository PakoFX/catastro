import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'

import { FormularioManzana } from '@/components/editor/FormularioManzana'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { getRegionesManzanaOtQueryOptions, useProponerManzanaOt } from '@/lib/api/endpoints/ordenes/ordenes'
import { SolicitudManzanaOt, type DetalleOrdenOutput } from '@/lib/api/modelos'
import type { Vertice } from '@/lib/ordenes'
import { centroDe } from '@/lib/regiones'

/**
 * PAK-19 / #490: el Gestor propone la manzana que falta. La región llega elegida (la que contiene al lote, o la más
 * cercana) y el número, el siguiente libre de esa región; las dos cosas se pueden cambiar.
 */
export function PropuestaManzana({ id, lote, poligono, onCancelar, onEnviada, onRegion }: {
  id: number
  lote: Vertice[]
  poligono: Vertice[]
  onCancelar: () => void
  onEnviada: (orden: DetalleOrdenOutput) => Promise<void>
  /** La región elegida, para dibujar su contorno en el mapa mientras se traza. */
  onRegion?: (region: number | undefined) => void
}) {
  const [abierto, setAbierto] = useState(false)
  const centro = centroDe(lote)
  const consulta = useQuery({ ...getRegionesManzanaOtQueryOptions(id, centro ?? { lon: 0, lat: 0 }), enabled: !!centro })
  const regiones = consulta.data?.data ?? []
  const proponer = useProponerManzanaOt()

  const sugerida = regiones[0]?.id
  useEffect(() => {
    if (!abierto) onRegion?.(sugerida)
  }, [abierto, onRegion, sugerida])

  return (
    <div className="flex flex-col gap-2">
      <p className="text-sd text-muted-foreground">
        Traza el perímetro de la manzana alrededor del lote punteado. La línea roja punteada es el límite de la región; si la
        manzana sale de ella, al enviarla puedes ampliar la región o proponer una nueva. El Director decide la propuesta en Zonas
        y valores.
      </p>
      <div className="flex flex-wrap gap-2">
        <Dialog open={abierto} onOpenChange={setAbierto}>
          <DialogTrigger asChild>
            <Button disabled={poligono.length < 3 || regiones.length === 0}>Enviar propuesta</Button>
          </DialogTrigger>
          <DialogContent className="max-h-[90dvh] overflow-y-auto">
            <DialogHeader>
              <DialogTitle>Proponer manzana nueva</DialogTitle>
              <DialogDescription>El lote quedará guardado en la orden mientras se revisa la propuesta.</DialogDescription>
            </DialogHeader>
            <FormularioManzana
              regiones={regiones}
              poligono={poligono}
              ubicacion="aquí está el lote"
              onRegion={onRegion}
              onCerrar={() => setAbierto(false)}
              onProponer={async (datos) => {
                const data = SolicitudManzanaOt.parse({ ...datos, lote })
                const r = await proponer.mutateAsync({ id, data })
                await onEnviada(r.data)
              }}
            />
          </DialogContent>
        </Dialog>
        <Button variant="ghost" onClick={onCancelar}>Volver al lote</Button>
      </div>
      <p role="status" className="min-h-5 text-sd text-muted-foreground">
        {consulta.isPending && centro ? 'Cargando regiones…' : consulta.isError ? 'No se pudieron cargar las regiones.' : regiones.length === 0 ? 'No hay regiones disponibles.' : ''}
      </p>
    </div>
  )
}
