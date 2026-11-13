import { ChevronLeft, ChevronRight } from 'lucide-react'

const boton =
  'flex size-9 items-center justify-center rounded-sm text-primary hover:bg-accent focus-visible:outline-2 focus-visible:outline-ring disabled:pointer-events-none disabled:opacity-40'

/** Pie de tabla: "x–y de N" y anterior/siguiente. Controlado: el padre guarda `pagina` (en la URL). */
export function Paginacion({
  pagina,
  porPagina,
  total,
  onCambiar,
  nombre = 'registros',
}: {
  pagina: number
  porPagina: number
  total: number
  onCambiar: (pagina: number) => void
  nombre?: string
}) {
  const paginas = Math.max(1, Math.ceil(total / porPagina))
  const desde = total === 0 ? 0 : (pagina - 1) * porPagina + 1
  const hasta = Math.min(pagina * porPagina, total)
  return (
    <div className="flex flex-wrap items-center justify-between gap-4 border-t px-4 py-3 text-sd text-muted-foreground">
      <span aria-live="polite">
        {desde}–{hasta} de {total.toLocaleString('es-MX')} {nombre}
      </span>
      <nav aria-label="Paginación" className="flex items-center gap-2">
        <button type="button" className={boton} disabled={pagina <= 1} onClick={() => onCambiar(pagina - 1)} aria-label="Página anterior">
          <ChevronLeft className="size-5" aria-hidden />
        </button>
        <span>
          Página {pagina} de {paginas}
        </span>
        <button type="button" className={boton} disabled={pagina >= paginas} onClick={() => onCambiar(pagina + 1)} aria-label="Página siguiente">
          <ChevronRight className="size-5" aria-hidden />
        </button>
      </nav>
    </div>
  )
}
