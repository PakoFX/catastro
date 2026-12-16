import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { createFileRoute, useNavigate } from '@tanstack/react-router'
import { Trash2, Undo2, Upload } from 'lucide-react'
import { useRef, useState } from 'react'

import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { DialogoImportarTrazo } from '@/components/editor/DialogoImportarTrazo'
import { FormularioManzana } from '@/components/editor/FormularioManzana'
import { MapaEditor } from '@/components/editor/MapaEditor'
import { TablaVertices } from '@/components/editor/TablaVertices'
import { Button } from '@/components/ui/button'
import { getRegionesManzanaQueryOptions, useProponerManzana } from '@/lib/api/endpoints/administracion/administracion'
import { RegionesManzanaParams } from '@/lib/api/modelos'
import type { Vertice } from '@/lib/ordenes'
import { centroDe } from '@/lib/regiones'
import { exigirPermiso } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/personal/valores_/manzana-nueva')({
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['valor:proponer:todos']),
  head: () => ({ meta: [{ title: 'Crear manzana nueva · Zonas y valores' }] }),
  component: ManzanaNueva,
})

function ManzanaNueva() {
  const navegar = useNavigate()
  const [historial, setHistorial] = useState<Vertice[][][]>([[]])
  const lotes = historial.at(-1)!
  const poligono = lotes[0] ?? []
  const cambiar = (nuevo: Vertice[][]) => setHistorial((h) =>
    JSON.stringify(h.at(-1)) === JSON.stringify(nuevo) ? h : [...h.slice(-50), nuevo],
  )
  const deshacer = () => setHistorial((h) => h.length > 1 ? h.slice(0, -1) : h)
  const centroVista = useRef<Vertice | undefined>(undefined)
  const [region, setRegion] = useState<number>()
  const centro = poligono.length >= 3 ? centroDe(poligono) : undefined
  const consulta = useQuery({
    ...getRegionesManzanaQueryOptions(RegionesManzanaParams.parse(centro ?? { lon: 0, lat: 0 })),
    enabled: !!centro,
    placeholderData: keepPreviousData,
  })
  const regiones = consulta.data?.data ?? []
  const proponer = useProponerManzana()

  return (
    <div className="flex flex-col gap-3 lg:h-full">
      <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
        <EnlaceRegreso to="/personal/valores" usarHistorial={false}>Regresar a Zonas y valores</EnlaceRegreso>
        <h1 className="text-lg font-bold">Crear manzana nueva</h1>
      </div>
      <div className="grid grid-cols-1 gap-4 lg:min-h-0 lg:flex-1 lg:grid-cols-[minmax(0,1fr)_minmax(360px,440px)] lg:grid-rows-[minmax(0,1fr)]">
        <MapaEditor
          lotes={lotes}
          onCambiar={cambiar}
          maximo={1}
          referencia={[]}
          editable={!proponer.isPending}
          region={centro && region ? region : 'todas'}
          onCentro={(c) => (centroVista.current = c)}
          onDeshacer={proponer.isPending ? undefined : deshacer}
        />
        <aside aria-label="Propuesta de manzana" className="flex min-w-0 flex-col gap-3 rounded-md border bg-card p-4 lg:overflow-y-auto lg:pb-20">
          <h2 className="font-bold">Perímetro de la manzana</h2>
          <p className="text-sd text-muted-foreground">
            Elige «Trazar polígono», marca cada esquina y vuelve a la primera para cerrar. También puedes importar un KML, CSV o cuadro de construcción.
          </p>
          <div className="flex flex-wrap gap-2">
            <DialogoImportarTrazo lotesEsperados={1} titulo="Importar manzana" onAplicar={cambiar}>
              <Button variant="secondary" disabled={proponer.isPending}><Upload aria-hidden /> Importar manzana</Button>
            </DialogoImportarTrazo>
            <Button variant="outline" disabled={proponer.isPending || historial.length < 2} onClick={deshacer} title="Ctrl+Z"><Undo2 aria-hidden /> Deshacer</Button>
            <Button variant="outline" disabled={proponer.isPending || !poligono.length} onClick={() => cambiar([])}><Trash2 aria-hidden /> Borrar</Button>
          </div>
          <details>
            <summary className="cursor-pointer font-semibold focus-visible:ring-2 focus-visible:ring-ring">
              Coordenadas ({poligono.length} vértices)
            </summary>
            <TablaVertices titulo="Vértices de la manzana" vertices={poligono} editable={!proponer.isPending} onCambiar={(v) => cambiar([v])} inicio={() => centroVista.current} />
          </details>
          <p role="status" className="min-h-10 text-sd text-muted-foreground">
            {!centro ? 'Completa el trazo para elegir la región.' : consulta.isPending || consulta.isPlaceholderData ? 'Cargando regiones…'
              : consulta.isError ? 'No se pudieron cargar las regiones.' : !regiones.length ? 'No hay regiones disponibles.'
              : 'La línea roja indica el límite de la región. Puedes ampliarla si la manzana queda a 1 km o menos.'}
          </p>
          {consulta.isError && <Button variant="outline" onClick={() => consulta.refetch()}>Reintentar</Button>}
          <fieldset hidden={!centro || !regiones.length} disabled={!centro || consulta.isPlaceholderData || !regiones.length || proponer.isPending} className="min-w-0">
            <FormularioManzana
              regiones={regiones}
              poligono={poligono}
              ubicacion="contiene el centro del trazo"
              onRegion={setRegion}
              onProponer={async (data) => {
                await proponer.mutateAsync({ data })
                await navegar({ to: '/personal/valores' })
              }}
            />
          </fieldset>
        </aside>
      </div>
    </div>
  )
}
