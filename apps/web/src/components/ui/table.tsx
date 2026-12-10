import * as React from "react"
import { cn } from "@/lib/utils"

/** `contenedor`: atributos del recuadro que se desplaza de lado (p. ej. `tabIndex` y `aria-label` para el teclado). */
function Table({
  className,
  contenedor,
  movil,
  ...props
}: React.ComponentProps<"table"> & { contenedor?: React.ComponentProps<"div">; movil?: "filas" }) {
  return (
    <div
      data-slot="table-container"
      role="region"
      tabIndex={0}
      aria-label={contenedor?.["aria-labelledby"] ? undefined : props["aria-label"] ?? "Tabla de resultados"}
      data-movil={movil}
      {...contenedor}
      className={cn("group/tabla relative w-full min-w-0 overflow-x-auto focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring", contenedor?.className)}
    >
      <table
        data-slot="table"
        role="table"
        className={cn("w-full caption-bottom text-sd max-sm:group-data-[movil=filas]/tabla:block", className)}
        {...props}
      />
    </div>
  )
}

function TableHeader({ className, ...props }: React.ComponentProps<"thead">) {
  return (
    <thead
      data-slot="table-header"
      role="rowgroup"
      className={cn("[&_tr]:border-b max-sm:group-data-[movil=filas]/tabla:sr-only", className)}
      {...props}
    />
  )
}

function TableBody({ className, ...props }: React.ComponentProps<"tbody">) {
  return (
    <tbody
      data-slot="table-body"
      role="rowgroup"
      className={cn("[&_tr:last-child]:border-0 max-sm:group-data-[movil=filas]/tabla:block", className)}
      {...props}
    />
  )
}

function TableFooter({ className, ...props }: React.ComponentProps<"tfoot">) {
  return (
    <tfoot
      data-slot="table-footer"
      className={cn(
        "border-t bg-muted/50 font-medium [&>tr]:last:border-b-0",
        className
      )}
      {...props}
    />
  )
}

function TableRow({ className, ...props }: React.ComponentProps<"tr">) {
  return (
    <tr
      data-slot="table-row"
      role="row"
      className={cn(
        "border-b max-sm:group-data-[movil=filas]/tabla:block max-sm:group-data-[movil=filas]/tabla:py-2 transition-colors hover:bg-accent has-aria-expanded:bg-accent aria-selected:bg-secondary data-[state=selected]:bg-secondary",
        className
      )}
      {...props}
    />
  )
}

function TableHead({ className, ...props }: React.ComponentProps<"th">) {
  return (
    <th
      data-slot="table-head"
      role="columnheader"
      className={cn(
        // SND (prototipo cat-table): encabezado en la banda institucional.
        "h-11 bg-table-header px-4 text-left align-middle font-bold whitespace-nowrap text-table-header-foreground [&:has([role=checkbox])]:pr-0 [&>[role=checkbox]]:translate-y-[2px]",
        className
      )}
      {...props}
    />
  )
}

function TableCell({ className, etiquetaMovil, children, ...props }: React.ComponentProps<"td"> & { etiquetaMovil?: string }) {
  return (
    <td
      data-slot="table-cell"
      role="cell"
      className={cn(
        "px-4 py-3 align-middle whitespace-nowrap [&:has([role=checkbox])]:pr-0 [&>[role=checkbox]]:translate-y-[2px]",
        "max-sm:group-data-[movil=filas]/tabla:block max-sm:group-data-[movil=filas]/tabla:whitespace-normal",
        etiquetaMovil && "max-sm:group-data-[movil=filas]/tabla:grid max-sm:group-data-[movil=filas]/tabla:grid-cols-[minmax(0,2fr)_minmax(0,3fr)] max-sm:group-data-[movil=filas]/tabla:gap-3 max-sm:group-data-[movil=filas]/tabla:py-1.5",
        className
      )}
      {...props}
    >
      {etiquetaMovil ? (
        <>
          <span aria-hidden className="hidden font-semibold text-muted-foreground max-sm:group-data-[movil=filas]/tabla:block">
            {etiquetaMovil}
          </span>
          <div className="contents max-sm:group-data-[movil=filas]/tabla:block max-sm:group-data-[movil=filas]/tabla:wrap-anywhere">{children}</div>
        </>
      ) : children}
    </td>
  )
}

function TableCaption({
  className,
  ...props
}: React.ComponentProps<"caption">) {
  return (
    <caption
      data-slot="table-caption"
      className={cn("mt-4 text-sm text-muted-foreground", className)}
      {...props}
    />
  )
}

export {
  Table,
  TableHeader,
  TableBody,
  TableFooter,
  TableHead,
  TableRow,
  TableCell,
  TableCaption,
}
