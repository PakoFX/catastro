/** Barras horizontales de una sola serie (magnitud por categoría). Etiqueta y valor en tinta de texto. */
export function Barras({ datos, titulo }: { datos: { etiqueta: string; valor: number }[]; titulo: string }) {
  const max = Math.max(1, ...datos.map((d) => d.valor))
  return (
    <figure className="flex flex-col gap-3">
      <figcaption className="sr-only">{titulo}</figcaption>
      <ul className="flex flex-col gap-2.5" aria-hidden>
        {datos.map((d) => (
          <li key={d.etiqueta} className="grid grid-cols-[minmax(0,9rem)_1fr_3rem] items-center gap-3 text-sd">
            {/* #1043: la etiqueta completa, en dos renglones si hace falta; cortada no se entendía. */}
            <span className="min-w-0 break-words leading-tight text-muted-foreground">
              {d.etiqueta}
            </span>
            <span className="h-3 rounded-r-sm bg-muted">
              <span className="block h-full rounded-r-sm bg-primary" style={{ width: `${(d.valor / max) * 100}%` }} />
            </span>
            <span className="text-right font-semibold tabular-nums">{d.valor.toLocaleString('es-MX')}</span>
          </li>
        ))}
      </ul>
      <TablaOculta titulo={titulo} filas={datos.map((d) => [d.etiqueta, d.valor])} />
    </figure>
  )
}

/** Columnas por día con tooltip al pasar el mouse o enfocar (una sola serie). */
export function Columnas({ datos, titulo }: { datos: { fecha: string; valor: number }[]; titulo: string }) {
  const max = Math.max(1, ...datos.map((d) => d.valor))
  const dia = new Intl.DateTimeFormat('es-MX', { day: 'numeric', month: 'short', timeZone: 'UTC' })
  return (
    <figure className="flex flex-col gap-2">
      <figcaption className="sr-only">{titulo}</figcaption>
      <div className="flex h-40 items-end gap-0.5 border-b" aria-hidden>
        {datos.map((d) => {
          const etiqueta = `${dia.format(new Date(d.fecha))}: ${d.valor.toLocaleString('es-MX')}`
          return (
            <div key={d.fecha} className="group relative flex h-full flex-1 items-end justify-center hover:bg-accent/60">
              <span
                className="w-full max-w-4 rounded-t-sm bg-primary"
                style={{ height: d.valor === 0 ? 0 : `max(2px, ${(d.valor / max) * 100}%)` }}
              />
              <span className="pointer-events-none absolute -top-8 z-10 hidden whitespace-nowrap rounded-sm bg-foreground px-2 py-1 text-xs text-background group-hover:block">
                {etiqueta}
              </span>
            </div>
          )
        })}
      </div>
      <div className="flex justify-between text-xs text-muted-foreground" aria-hidden>
        <span>{datos[0] && dia.format(new Date(datos[0].fecha))}</span>
        <span>{datos.at(-1) && dia.format(new Date(datos.at(-1)!.fecha))}</span>
      </div>
      <TablaOculta titulo={titulo} filas={datos.map((d) => [d.fecha, d.valor])} />
    </figure>
  )
}

/** La misma información como tabla para lectores de pantalla (la gráfica es aria-hidden). */
function TablaOculta({ titulo, filas }: { titulo: string; filas: (string | number)[][] }) {
  return (
    <table className="sr-only">
      <caption>{titulo}</caption>
      <tbody>
        {filas.map(([a, b]) => (
          <tr key={String(a)}>
            <th scope="row">{a}</th>
            <td>{b}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}
