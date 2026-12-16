import * as React from "react"
import { cn } from "@/lib/utils"

const TIPOS_CON_ENVIO_IMPLICITO = new Set([
  "text", "search", "email", "password", "tel", "url", "number",
  "date", "datetime-local", "month", "week", "time",
])

function Input({ className, type, onKeyDown, prefijo, sufijo, sinAnillo = false, enviarConEnter = false, ...props }: React.ComponentProps<"input"> & {
  /** Símbolos visuales cortos. Indica la unidad en la etiqueta del campo. */
  prefijo?: string
  sufijo?: string
  sinAnillo?: boolean
  /** #1193: Enter envía el formulario. Solo para un campo que se escribe para continuar, como el código del segundo factor. */
  enviarConEnter?: boolean
}) {
  const campo = (
    <input
      type={type}
      data-slot="input"
      className={cn(
        "h-12 w-full min-w-0 rounded-sm border border-input bg-card px-3 py-1 text-b1 transition-[color,box-shadow] outline-none selection:bg-primary selection:text-primary-foreground file:inline-flex file:h-7 file:border-0 file:bg-transparent file:text-sm file:font-medium file:text-foreground placeholder:text-muted-foreground disabled:pointer-events-none disabled:cursor-not-allowed disabled:opacity-50",
        sinAnillo ? "focus-visible:border-0 focus-visible:shadow-none" : "focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50",
        // Sin brincos: el error cambia el color y suma una sombra interior, nunca el grosor del borde.
        "aria-invalid:border-destructive aria-invalid:shadow-[inset_0_0_0_1px_var(--destructive)]",
        // El prefijo de una letra («$») cabe en ps-8; uno más largo («Mz») necesita más para no encimarse con lo escrito.
        prefijo && (prefijo.length > 1 ? "ps-12" : "ps-8"),
        sufijo && "pe-11",
        className
      )}
      {...props}
      onKeyDown={(evento) => {
        onKeyDown?.(evento)
        if (enviarConEnter || evento.key !== "Enter" || evento.defaultPrevented || evento.nativeEvent.isComposing) return

        const campo = evento.currentTarget
        // Los filtros con role="search" usan Enter para aplicar la búsqueda.
        if (campo.form && !campo.form.matches('[role="search"]') && TIPOS_CON_ENVIO_IMPLICITO.has(campo.type)) {
          evento.preventDefault()
        }
      }}
    />
  )
  if (!prefijo && !sufijo) return campo

  const simbolo = "pointer-events-none absolute inset-y-0 flex items-center text-b1 text-muted-foreground"
  return (
    <div className="relative min-w-0">
      {prefijo && <span aria-hidden="true" className={cn(simbolo, "start-3")}>{prefijo}</span>}
      {campo}
      {sufijo && <span aria-hidden="true" className={cn(simbolo, "end-3")}>{sufijo}</span>}
    </div>
  )
}

export { Input }
