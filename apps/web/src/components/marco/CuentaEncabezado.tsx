import { LogOut, UserRound } from 'lucide-react'

export function CuentaEncabezado({ nombre, cerrando, cerrar }: {
  nombre: string
  cerrando: boolean
  cerrar: () => void
}) {
  return (
    <div className="flex min-w-0 items-center gap-2 text-brand-wine dark:text-card-foreground">
      <span className="hidden size-9 shrink-0 items-center justify-center rounded-full bg-current/10 sm:flex" aria-hidden>
        <UserRound className="size-5" />
      </span>
      {/* #773: en teléfono, sin avatar y con el nombre más corto, la cuenta cabe junto al logotipo. */}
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
