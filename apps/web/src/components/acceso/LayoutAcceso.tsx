import { FileCheck2, Map, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'

import fondoGuindaAcceso from '@/assets/fondo-guinda-acceso.webp'

export function LayoutAcceso({ children }: { children: ReactNode }) {
  return (
    <div className="mx-auto grid w-full max-w-6xl items-start px-5 py-10 sm:px-8 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)] lg:gap-8">
      <aside className="relative isolate hidden min-h-96 flex-col justify-between gap-10 overflow-hidden rounded-2xl bg-brand-wine px-9 py-12 text-white dark:bg-secondary dark:text-secondary-foreground lg:flex">
        <img src={fondoGuindaAcceso} alt="" className="absolute inset-0 -z-10 size-full object-cover opacity-30 dark:hidden" />
        <div className="flex flex-col gap-5">
          <span className="w-fit border-b border-progress pb-2 text-sd font-bold uppercase tracking-widest">Ventanilla digital</span>
          <p className="font-serif text-h2 leading-tight">Catastro Municipal de Coatzacoalcos</p>
          <p>Consulta tus predios, recibos y documentos desde un solo lugar.</p>
        </div>
        <ul className="flex flex-col gap-4 text-sd [&_svg]:size-5 [&_svg]:shrink-0">
          <li className="flex items-center gap-3"><Map aria-hidden /> Tus predios en el mapa</li>
          <li className="flex items-center gap-3"><ReceiptText aria-hidden /> Recibos de tu vivienda</li>
          <li className="flex items-center gap-3"><FileCheck2 aria-hidden /> Documentos verificables por QR</li>
        </ul>
      </aside>
      <div className="flex min-w-0 flex-col gap-6 rounded-2xl border bg-card p-6 text-card-foreground shadow-sm sm:p-9">{children}</div>
    </div>
  )
}
