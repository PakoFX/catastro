import { Plus, Trash2, X } from 'lucide-react'
import { useState } from 'react'

import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import type { Vertice } from '@/lib/ordenes'

/** Longitud y latitud que acepta la API (la misma caja que valida las colonias y el punto del alta). */
const RANGO: Record<0 | 1, [number, number]> = { 0: [-95.5, -93.5], 1: [17, 19] }

// 7 decimales ≈ 1 cm: la precisión con la que se valida el trazo contra la manzana (RF-EDI-03).
const mostrar = (n: number) => n.toFixed(7)
const celda = 'h-8 w-full min-w-28 rounded-sm border border-input bg-background px-1.5 font-mono text-sd'

/** RF-EDI-02: vértices en WGS84 de un lote; se editan a mano (trazo por coordenadas). Controlada. */
export function TablaVertices({
  titulo,
  vertices,
  onCambiar,
  onQuitar,
  textoQuitar = 'Quitar lote',
  editable,
  inicio,
}: {
  titulo: string
  vertices: Vertice[]
  onCambiar: (v: Vertice[]) => void
  /** Subdivisión: quitar el lote completo. */
  onQuitar?: () => void
  /** Lo que dice el botón de quitar: si el lote se une a su vecino en vez de borrarse, lo dice. */
  textoQuitar?: string
  editable: boolean
  /** #490: dónde va el primer vértice si la tabla está vacía (el punto del ciudadano o el centro de la vista). */
  inicio?: () => Vertice | undefined
}) {
  const [aviso, setAviso] = useState<string>()
  // Se confirma al salir de la celda; un valor fuera de rango vuelve al anterior y se avisa (#652: antes la celda se
  // quedaba con el texto inválido mientras el mapa y el área usaban el valor anterior). Si el texto no cambió, no se
  // toca: el valor guardado puede traer más decimales que los que se muestran.
  const fijar = (i: number, eje: 0 | 1, campo: HTMLInputElement) => {
    const anterior = mostrar(vertices[i]![eje])
    const texto = campo.value.trim().replace(',', '.')
    if (texto === anterior) return
    const n = Number(texto)
    // Solo decimales escritos tal cual («1e1» no) y dentro de la región que acepta la API alrededor de Coatzacoalcos.
    const [min, max] = RANGO[eje]
    if (!/^-?\d{1,3}(\.\d+)?$/.test(texto) || n < min || n > max) {
      campo.value = anterior
      setAviso(`La ${eje === 0 ? 'longitud' : 'latitud'} del vértice ${i + 1} debe estar entre ${min} y ${max} (Coatzacoalcos y alrededores); se dejó el valor anterior.`)
      return
    }
    setAviso(undefined)
    onCambiar(vertices.map((v, j) => (j === i ? (eje === 0 ? [n, v[1]] : [v[0], n]) : v)))
  }
  // Nuevo vértice: a medio camino entre el último y el primero (o junto al único que haya). El primero, donde se está
  // trabajando (#490); sin referencia, en el centro de la ciudad.
  const agregar = () => {
    const [a, b] = [vertices.at(-1), vertices[0]]
    onCambiar([...vertices, a && b ? [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2 + 0.00001] : (inicio?.() ?? [-94.4706, 18.1447])])
  }

  return (
    <div className="flex flex-col gap-2">
      <div className="flex items-center justify-between gap-2">
        <h2 className="font-bold">{titulo}</h2>
        {editable && onQuitar && (
          <Button variant="ghost" size="sm" onClick={onQuitar}>
            <X aria-hidden /> {textoQuitar}
          </Button>
        )}
      </div>
      {/* #649: un solo contenedor con scroll en los dos sentidos; antes la barra horizontal quedaba al fondo del
          scroll vertical y en teléfono la Longitud se veía cortada. El encabezado se queda arriba al bajar. */}
      <div className="overflow-hidden rounded-md border">
        <Table className="text-sd max-sm:[&_:is(td,th)]:px-2" contenedor={{ className: 'max-h-52 overflow-auto' }}>
          <TableHeader className="sticky top-0 z-10">
            <TableRow className="hover:bg-transparent">
              <TableHead className="w-10">#</TableHead>
              <TableHead>Latitud</TableHead>
              <TableHead>Longitud</TableHead>
              {editable && <TableHead className="w-10"><span className="sr-only">Quitar</span></TableHead>}
            </TableRow>
          </TableHeader>
          <TableBody>
            {vertices.length === 0 && (
              <TableRow className="hover:bg-transparent">
                <TableCell colSpan={editable ? 4 : 3} className="whitespace-normal text-muted-foreground">
                  {editable ? 'Traza el polígono en el mapa o agrega los vértices aquí.' : 'Sin trazo.'}
                </TableCell>
              </TableRow>
            )}
            {vertices.map(([lng, lat], i) => (
              <TableRow key={i}>
                <TableCell>{i + 1}</TableCell>
                {([[lat, 1], [lng, 0]] as const).map(([valor, eje]) => (
                  <TableCell key={eje} className="py-1 font-mono">
                    {editable ? (
                      <input
                        key={valor}
                        defaultValue={mostrar(valor)}
                        inputMode="decimal"
                        aria-label={`${eje === 1 ? 'Latitud' : 'Longitud'} del vértice ${i + 1} (${titulo})`}
                        onBlur={(e) => fijar(i, eje, e.currentTarget)}
                        className={celda}
                      />
                    ) : (
                      mostrar(valor)
                    )}
                  </TableCell>
                ))}
                {editable && (
                  <TableCell className="py-1">
                    <Button variant="ghost" size="icon" aria-label={`Quitar el vértice ${i + 1} (${titulo})`} onClick={() => onCambiar(vertices.filter((_, j) => j !== i))}>
                      <Trash2 aria-hidden />
                    </Button>
                  </TableCell>
                )}
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </div>
      <p role="status" className="text-sd text-destructive empty:hidden">{aviso}</p>
      {editable && (
        <Button variant="ghost" size="sm" className="self-start" onClick={agregar}>
          <Plus aria-hidden /> Agregar vértice
        </Button>
      )}
    </div>
  )
}
