import { useId, useState, type ReactNode } from 'react'

import { Chip } from '@/components/datos/Chip'
import { Skeleton } from '@/components/ui/skeleton'
import { useHistorialPredio } from '@/lib/api/endpoints/predios/predios'
import type { DuenoPredioOutput, MovimientoPredioOutput } from '@/lib/api/modelos'
import { formatoDia, formatoFecha } from '@/lib/formato'
import { TIPOS_TRAMITE, estadoTramite } from '@/lib/tramites'

const ROLES: Record<string, string | undefined> = {
  origen: 'Este predio se fusionó o se subdividió',
  resultado: 'Este predio salió de ese movimiento',
}

/** «100.00» → «100 %»; el porcentaje llega como texto decimal y no se convierte a número. */
const porcentaje = (p: string) => `${p.replace(/\.0+$|(\.\d*[1-9])0+$/, '$1')} %`

/**
 * Historial del predio (RF-MOV-12): dueños, vigentes y anteriores, y movimientos catastrales. Se consulta al abrirlo.
 * Lo que ve cada quien (nombres abreviados, folios) ya lo decide la API.
 */
export function HistorialDelPredio({ predio, visible }: { predio: string; visible?: boolean }) {
  const [abierto, setAbierto] = useState(false)
  const consulta = useHistorialPredio(predio, { query: { enabled: visible ?? abierto } })
  const datos = consulta.data?.data
  const id = useId()

  const contenido = (
    <section aria-label="Historial del predio" className="flex flex-col gap-4 text-sd">
        <h2 className="sr-only">Historial del predio</h2>
        {consulta.isError ? (
          <p role="alert" className="text-destructive">
            No se pudo cargar el historial.
          </p>
        ) : (
          <>
            <Bloque id={`${id}-duenos`} titulo="Dueños" vacio="Sin dueños registrados." filas={datos?.duenos.map((d, i) => <FilaDueno key={i} d={d} />)} />
            <Bloque
              id={`${id}-movimientos`}
              titulo="Movimientos"
              vacio="Sin movimientos catastrales."
              filas={datos?.movimientos.map((m, i) => <FilaMovimiento key={i} m={m} />)}
            />
          </>
        )}
    </section>
  )

  if (visible !== undefined) return contenido

  return (
    <details className="rounded-md border border-border bg-background text-sd" onToggle={(e) => setAbierto(e.currentTarget.open)}>
      <summary className="cursor-pointer rounded-md px-4 py-3 text-b1 font-semibold focus-visible:ring-2 focus-visible:ring-ring">
        Historial del predio
      </summary>
      <div className="px-4 pb-4">{contenido}</div>
    </details>
  )
}

/** Lista con su título; mientras carga, dos renglones del mismo alto que una fila. */
function Bloque({ id, titulo, vacio, filas }: { id: string; titulo: string; vacio: string; filas?: ReactNode[] }) {
  return (
    <section aria-labelledby={id} className="flex flex-col gap-2">
      <h3 id={id} className="font-semibold text-muted-foreground">
        {titulo}
      </h3>
      {!filas ? (
        <div className="flex flex-col gap-2" aria-busy="true" aria-label={`Cargando ${titulo.toLowerCase()}`}>
          <Skeleton className="h-14 w-full" />
          <Skeleton className="h-14 w-full" />
        </div>
      ) : filas.length === 0 ? (
        <p className="text-muted-foreground">{vacio}</p>
      ) : (
        <ol className="flex flex-col divide-y divide-border">{filas}</ol>
      )}
    </section>
  )
}

function FilaDueno({ d }: { d: DuenoPredioOutput }) {
  return (
    <li className="flex min-h-14 flex-col justify-center gap-0.5 py-2">
      <p className="flex justify-between gap-3">
        <span className="font-semibold">{d.nombre}</span>
        <span className="shrink-0 tabular-nums">{porcentaje(d.porcentaje)}</span>
      </p>
      <p className="text-muted-foreground">
        {formatoDia(d.desde)} – {d.hasta ? formatoDia(d.hasta) : 'a la fecha'}
        {d.folio && <span className="font-mono"> · {d.folio}</span>}
      </p>
    </li>
  )
}

function FilaMovimiento({ m }: { m: MovimientoPredioOutput }) {
  const estado = estadoTramite(m.estado)
  return (
    <li className="flex min-h-14 flex-col justify-center gap-0.5 py-2">
      <p className="flex items-center justify-between gap-3">
        <span className="font-semibold">{TIPOS_TRAMITE[m.tipo] ?? m.tipo}</span>
        <Chip tono={estado.tono} tamano="chico">
          {estado.etiqueta}
        </Chip>
      </p>
      <p className="text-muted-foreground">
        {m.resuelto_en ? `Terminó ${formatoFecha(m.resuelto_en)}` : `Pedido ${formatoFecha(m.solicitado_en)}`}
        {m.folio && <span className="font-mono"> · {m.folio}</span>}
      </p>
      {ROLES[m.rol] && <p className="text-muted-foreground">{ROLES[m.rol]}</p>}
    </li>
  )
}
