import { useQuery } from '@tanstack/react-query'
import { Upload } from 'lucide-react'
import { type ChangeEvent, type ReactNode, useId, useMemo, useRef, useState } from 'react'

import { VistaPreviaImportacion } from '@/components/editor/VistaPreviaImportacion'
import { Button } from '@/components/ui/button'
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { interpretarError } from '@/lib/api/cliente'
import { validarTrazo } from '@/lib/api/endpoints/ordenes/ordenes'
import type { ValidacionTrazoOutput } from '@/lib/api/modelos'
import { importarArchivoTrazo, MAX_BYTES_ARCHIVO, parsearCsv, type ResultadoImportacion } from '@/lib/importar-trazo'
import type { Vertice } from '@/lib/ordenes'

function mensajesServidor(v: ValidacionTrazoOutput): string[] {
  const lista: string[] = []
  const varios = v.lotes.length > 1
  v.lotes.forEach((lote, i) => {
    if (lote.traslape) {
      lista.push(varios ? `Lote ${i + 1}: se encima con el predio ${lote.traslape}.` : `Se encima con el predio ${lote.traslape}.`)
    }
  })
  // #654: el servidor repite el traslape en `problema` («El trazo se encima con el predio X»); no se dice dos veces.
  const problema = v.problema
  const repiteTraslape = v.lotes.some((l) => l.traslape && problema?.includes(l.traslape))
  if (problema && !repiteTraslape && !lista.some((m) => m.includes(problema))) {
    lista.push(problema)
  }
  return lista
}

/**
 * RF-EDI-06: importa vértices desde KML o CSV con vista previa de errores y traslapes.
 * No guarda nada en el servidor; al confirmar entrega los anillos abiertos al editor.
 * Sin `ordenId` (la manzana nueva de Valores, #696) solo revisa el archivo: el servidor la valida al proponerla.
 */
export function DialogoImportarTrazo({
  ordenId,
  lotesEsperados,
  minLotes,
  maxLotes,
  onAplicar,
  disabled,
  titulo = 'Importar trazo',
  children,
}: {
  ordenId?: number
  lotesEsperados?: number
  minLotes?: number
  maxLotes?: number
  onAplicar: (lotes: Vertice[][]) => void
  disabled?: boolean
  titulo?: string
  children?: ReactNode
}) {
  const inputId = useId()
  const pegadoId = useId()
  const [pegado, setPegado] = useState('')
  // Cada lectura de archivo lleva su turno: si mientras tanto se pegó otra cosa, se eligió otro archivo
  // o se cerró el diálogo, el resultado tardío se descarta.
  const turno = useRef(0)
  const inputRef = useRef<HTMLInputElement>(null)
  const [abierto, setAbierto] = useState(false)
  const [resultado, setResultado] = useState<ResultadoImportacion | null>(null)
  const [errorLectura, setErrorLectura] = useState<string | null>(null)

  const poligonosValidos = useMemo(
    () => (resultado && resultado.errores.length === 0 && resultado.poligonos.length > 0 ? resultado.poligonos.map((p) => p.vertices) : null),
    [resultado],
  )

  // Validación sin guardar contra la API (POST /api/v1/ordenes-trabajo/{id}/validar).
  const validacionApi = useQuery({
    queryKey: ['validar-importacion', ordenId, poligonosValidos],
    queryFn: ({ signal }) => validarTrazo(ordenId!, { poligonos: poligonosValidos ?? [] }, { signal }),
    enabled: abierto && !!poligonosValidos && ordenId !== undefined,
    retry: false,
    staleTime: 0,
  })

  function cambiarAbierto(valor: boolean) {
    setAbierto(valor)
    if (!valor) {
      turno.current++
      setResultado(null)
      setErrorLectura(null)
      setPegado('')
      if (inputRef.current) inputRef.current.value = ''
    }
  }

  // El cuadro de construcción del plano se pega tal cual (de Excel o del PDF); se lee como CSV.
  function alPegar(texto: string) {
    turno.current++
    setPegado(texto)
    setErrorLectura(null)
    if (inputRef.current) inputRef.current.value = ''
    setResultado(texto.trim() ? parsearCsv(texto, { lotesEsperados, minLotes, maxLotes }) : null)
  }

  async function alElegirArchivo(e: ChangeEvent<HTMLInputElement>) {
    const archivo = e.target.files?.[0]
    setErrorLectura(null)
    setPegado('')
    if (!archivo) {
      setResultado(null)
      return
    }
    const mio = ++turno.current
    try {
      const contenido = archivo.size > MAX_BYTES_ARCHIVO ? '' : await archivo.text()
      if (mio !== turno.current) return
      setResultado(
        importarArchivoTrazo(
          { nombre: archivo.name, contenido, bytes: archivo.size },
          { lotesEsperados, minLotes, maxLotes },
        ),
      )
    } catch {
      if (mio !== turno.current) return
      setResultado(null)
      setErrorLectura('No se pudo leer el archivo seleccionado.')
    }
  }

  function confirmar() {
    // RF-EDI-06: se acepta después de ver lo que dijo el servidor (traslapes, manzana).
    if (!poligonosValidos || validacionApi.isFetching) return
    onAplicar(poligonosValidos)
    cambiarAbierto(false)
  }

  const erroresCliente = errorLectura ? [errorLectura] : (resultado?.errores ?? [])
  const datosServidor = validacionApi.data?.data
  const erroresServidor = validacionApi.error
    ? [interpretarError(validacionApi.error).detalle ?? interpretarError(validacionApi.error).message]
    : datosServidor && !datosServidor.valida
      ? mensajesServidor(datosServidor)
      : []

  return (
    <Dialog open={abierto} onOpenChange={cambiarAbierto}>
      <DialogTrigger asChild>
        {children ?? (
          <Button type="button" variant="outline" disabled={disabled}>
            <Upload aria-hidden /> Importar archivo
          </Button>
        )}
      </DialogTrigger>
      <DialogContent className="max-h-[90dvh] overflow-y-auto sm:max-w-2xl">
        <DialogHeader>
          <DialogTitle>{titulo}</DialogTitle>
          <DialogDescription>Sube un archivo KML o CSV, o pega el cuadro de construcción del plano. Nada se aplica hasta confirmar.</DialogDescription>
        </DialogHeader>

        <div className="flex flex-col gap-3">
          <div className="flex flex-col gap-1.5">
            <label htmlFor={inputId} className="text-sd font-semibold">
              Archivo KML o CSV (máximo 1 MB)
            </label>
            <input
              id={inputId}
              ref={inputRef}
              type="file"
              accept=".kml,.csv,application/vnd.google-earth.kml+xml,text/csv"
              onChange={alElegirArchivo}
              className="block w-full rounded-sm border border-input bg-card px-3 py-2 text-sd file:mr-3 file:rounded-sm file:border-0 file:bg-secondary file:px-3 file:py-1 file:text-sd file:font-semibold file:text-secondary-foreground"
            />
          </div>

          <div className="flex flex-col gap-1.5">
            <label htmlFor={pegadoId} className="text-sd font-semibold">
              O pega el cuadro de construcción
            </label>
            <textarea
              id={pegadoId}
              value={pegado}
              onChange={(e) => alPegar(e.target.value)}
              rows={4}
              spellCheck={false}
              placeholder={'1\t344618.31\t2006371.91\n2\t344616.10\t2006360.09\n…'}
              aria-describedby={`${pegadoId}-ayuda`}
              aria-invalid={!!pegado.trim() && erroresCliente.length > 0}
              className="w-full rounded-sm border border-input bg-card px-3 py-2 font-mono text-sd"
            />
            <p id={`${pegadoId}-ayuda`} className="text-sd text-muted-foreground">
              Un vértice por renglón, en orden. Copia las columnas desde Excel o el PDF del plano: X y Y en UTM 15N (metros) o latitud y longitud en grados. El número de vértice puede ir en la primera columna.
            </p>
          </div>

          <details className="rounded-md border border-border p-3 text-sd">
            <summary className="cursor-pointer font-semibold">¿De dónde salen las coordenadas?</summary>
            <div className="mt-2 flex flex-col gap-2">
              <p>
                Del <strong>levantamiento topográfico</strong>: el plano del terreno trae un <strong>cuadro de construcción</strong> con cada vértice y sus coordenadas X, Y en UTM. Con esa tabla se traza cualquier forma, aunque sea irregular.
              </p>
              <ul className="list-disc pl-5">
                <li>
                  <strong>CSV</strong>: texto con un vértice por renglón y encabezado <code>x,y</code> (UTM 15N, metros) o <code>lon,lat</code> (grados). Se arma en Excel con «Guardar como → CSV». Una columna <code>lote</code> separa los lotes de una subdivisión.
                </li>
                <li>
                  <strong>KML</strong>: el formato de Google Earth. Dibuja el polígono ahí y usa «Guardar lugar como… → KML».
                </li>
              </ul>
              <p className="flex flex-wrap gap-x-4 gap-y-1">
                Ejemplos:
                <a href="/ejemplos/trazo-utm.csv" download className="font-semibold text-primary underline">CSV en UTM</a>
                <a href="/ejemplos/trazo-wgs84.csv" download className="font-semibold text-primary underline">CSV en grados</a>
                <a href="/ejemplos/trazo.kml" download className="font-semibold text-primary underline">KML</a>
              </p>
            </div>
          </details>

          <VistaPreviaImportacion
            resultado={resultado}
            erroresCliente={erroresCliente}
            validandoServidor={validacionApi.isFetching}
            datosServidor={datosServidor}
            erroresServidor={erroresServidor}
            mostrarEstadoServidor={!!poligonosValidos && ordenId !== undefined}
          />
        </div>

        <DialogFooter>
          <Button type="button" variant="outline" onClick={() => cambiarAbierto(false)}>
            Cancelar
          </Button>
          <Button type="button" onClick={confirmar} disabled={!poligonosValidos || !!errorLectura || validacionApi.isFetching}>
            Usar este trazo
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  )
}
