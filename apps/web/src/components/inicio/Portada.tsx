import { Link } from '@tanstack/react-router'
import { QrCode } from 'lucide-react'

export function Portada() {
  return (
    <section className="bg-table-header text-table-header-foreground">
      <div className="mx-auto flex max-w-7xl flex-col gap-6 px-4 pb-20 pt-16 sm:px-6 md:pt-20">
        <h1 className="max-w-3xl font-serif text-h1 font-normal md:text-h0 md:font-normal">Tu predio, sin ir a ventanilla</h1>
        <p className="max-w-2xl text-sh1 font-normal opacity-95">
          Consulta tu predio en el mapa, solicita tu cédula catastral o tu constancia de no adeudo y págalas en línea.
        </p>
        <div className="flex flex-wrap gap-3">
          <Link
            to="/registro"
            className="inline-flex h-12 items-center rounded-lg bg-table-header-foreground px-6 text-cta text-table-header hover:opacity-90"
          >
            Crear mi cuenta
          </Link>
          <a
            href="/verificar"
            className="inline-flex h-12 items-center gap-2 rounded-lg border border-table-header-foreground px-6 text-cta hover:bg-white/10"
          >
            <QrCode className="size-5" aria-hidden />
            Verificar un documento
          </a>
        </div>
      </div>
    </section>
  )
}
