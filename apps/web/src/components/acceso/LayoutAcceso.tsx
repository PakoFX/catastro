import { FileCheck2, Map, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'

import fondoGuindaAcceso from '@/assets/fondo-guinda-acceso.webp'
import { cn } from '@/lib/utils'

/**
 * Pantallas de acceso: el panel guinda a la izquierda y el formulario a la derecha, del mismo alto. `compacto` quita el
 * alto mínimo del panel guinda para formularios cortos (el segundo factor): si no, el formulario se estiraba a su alto y
 * quedaba un hueco grande debajo.
 */
export function LayoutAcceso({ children, compacto = false }: { children: ReactNode; compacto?: boolean }) {
  return (
    <div className="mx-auto grid w-full max-w-[1600px] items-stretch px-5 py-10 sm:px-8 lg:grid-cols-[minmax(0,2fr)_minmax(0,3fr)] lg:gap-8 lg:py-11">
      <aside className={cn('relative isolate hidden flex-col justify-between gap-10 overflow-hidden rounded-xl bg-brand-wine p-10 text-white dark:bg-secondary dark:text-secondary-foreground lg:flex', !compacto && 'min-h-[36rem]')}>
        <img src={fondoGuindaAcceso} alt="" className="absolute inset-0 -z-10 size-full scale-135 object-cover dark:opacity-45 dark:mix-blend-luminosity" />
        <div className="flex flex-col gap-5">
          <span className="w-fit border-b border-progress pb-2 text-sd font-bold uppercase tracking-widest">Ventanilla digital</span>
          <p className="max-w-lg font-serif text-[2.5rem] leading-snug font-bold">Catastro Municipal de Coatzacoalcos</p>
          <p className="max-w-xl text-xl leading-snug font-semibold">Consulta tus predios, los recibos de tu vivienda y solicita documentos con validez verificable por QR.</p>
        </div>
        <ul className="flex flex-col gap-4 text-base [&_svg]:size-5 [&_svg]:shrink-0 [&_svg]:text-progress">
          <li className="flex items-center gap-3"><Map aria-hidden /> Tus predios en el mapa, vinculados por CURP o RFC</li>
          <li className="flex items-center gap-3"><ReceiptText aria-hidden /> Recibos del predial por vivienda</li>
          <li className="flex items-center gap-3"><FileCheck2 aria-hidden /> Documentos firmados con vigencia y QR</li>
        </ul>
      </aside>
      <div data-slot="formulario-acceso" className="flex min-w-0 flex-col gap-6 rounded-xl border bg-card p-6 text-card-foreground shadow-sm sm:p-8">{children}</div>
    </div>
  )
}
