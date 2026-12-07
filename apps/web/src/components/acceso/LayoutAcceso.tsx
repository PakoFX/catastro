import { FileCheck2, Map, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'

export function LayoutAcceso({ children, imagenFondo }: { children: ReactNode; imagenFondo?: string }) {
  return (
    <div className="mx-auto grid w-full max-w-[1120px] items-stretch gap-0 px-5 py-10 sm:px-8 lg:grid-cols-[minmax(0,0.82fr)_minmax(0,1fr)] lg:py-20">
      <aside className="relative isolate hidden flex-col justify-between gap-10 overflow-hidden rounded-l-2xl border-b-4 border-progress bg-brand-wine px-9 py-12 text-primary-foreground lg:flex">
        {imagenFondo && <img src={imagenFondo} alt="" aria-hidden="true" className="absolute inset-0 h-full w-full object-cover" />}
        <div className="relative flex flex-col gap-5">
          <span className="w-fit border-b border-progress pb-2 text-sd font-bold uppercase tracking-widest text-white">Ventanilla digital</span>
          <p className="font-serif text-h2 font-normal leading-tight">Catastro Municipal de Coatzacoalcos</p>
          <p className="text-b1 leading-relaxed text-white/90">Consulta tus predios, recibos y documentos desde un solo lugar.</p>
        </div>
        <ul className="relative flex flex-col gap-4 text-sd [&_svg]:size-5 [&_svg]:shrink-0 [&_svg]:text-progress">
          <li className="flex items-center gap-3"><Map aria-hidden />Tus predios en el mapa</li>
          <li className="flex items-center gap-3"><ReceiptText aria-hidden />Recibos de tu vivienda</li>
          <li className="flex items-center gap-3"><FileCheck2 aria-hidden />Documentos verificables por QR</li>
        </ul>
      </aside>
      <div className="flex min-w-0 flex-col gap-6 rounded-2xl border bg-card p-6 text-card-foreground shadow-lg sm:p-9 lg:rounded-l-none lg:p-11">{children}</div>
    </div>
  )
}
