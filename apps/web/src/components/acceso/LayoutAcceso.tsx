import { FileCheck2, Map, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'

/** Dos columnas del prototipo Login: panel institucional a la izquierda, formulario a la derecha. */
export function LayoutAcceso({ children }: { children: ReactNode }) {
  return (
    <div className="mx-auto grid max-w-7xl gap-8 px-4 py-10 sm:px-6 lg:grid-cols-[1fr_minmax(0,480px)] lg:py-16">
      <aside className="hidden flex-col justify-between gap-10 rounded-xl bg-table-header p-10 text-table-header-foreground lg:flex">
        <div className="flex flex-col gap-4">
          <span className="text-sd font-bold uppercase tracking-wider text-progress">Ventanilla digital</span>
          <p className="font-serif text-h1 font-normal">Catastro Municipal de Coatzacoalcos</p>
          <p className="text-sh1 font-normal opacity-95">
            Consulta tus predios, los recibos de tu vivienda y solicita documentos con validez verificable por QR.
          </p>
        </div>
        <ul className="flex flex-col gap-4 text-b1 [&_svg]:size-6 [&_svg]:shrink-0 [&_svg]:text-progress">
          <li className="flex items-center gap-3">
            <Map aria-hidden />
            Tus predios en el mapa, vinculados por CURP o RFC
          </li>
          <li className="flex items-center gap-3">
            <ReceiptText aria-hidden />
            Recibos de luz, agua y predial por vivienda
          </li>
          <li className="flex items-center gap-3">
            <FileCheck2 aria-hidden />
            Documentos firmados con vigencia y QR
          </li>
        </ul>
      </aside>
      <div className="flex flex-col gap-6 rounded-xl border bg-card p-6 text-card-foreground shadow-sm sm:p-8">{children}</div>
    </div>
  )
}
