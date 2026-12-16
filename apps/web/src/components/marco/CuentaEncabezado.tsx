import { LogOut } from 'lucide-react'

export function CuentaEncabezado({ nombre, cerrando, cerrar }: {
  nombre: string
  cerrando: boolean
  cerrar: () => void
}) {
  return (
    <div data-slot="cuenta" className="flex min-w-0 items-center gap-2 text-brand-wine dark:text-card-foreground">
      {/* #1076: sin el círculo con la silueta, que parecía una foto vacía. #773: en teléfono el nombre va más corto. */}
      <span className="max-w-24 truncate text-sd font-semibold sm:max-w-52" title={nombre}>{nombre}</span>
      <button
        type="button"
        onClick={cerrar}
        disabled={cerrando}
        className="flex size-11 shrink-0 items-center justify-center rounded-sm hover:bg-current/10 focus-visible:outline-2 focus-visible:outline-current disabled:opacity-50"
        aria-label="Cerrar sesión"
        title="Cerrar sesión"
      >
        <LogOut className="size-5" aria-hidden />
      </button>
    </div>
  )
}
