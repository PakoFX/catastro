import { FileCheck2, Map, ReceiptText } from 'lucide-react'
import type { ReactNode } from 'react'

import fondoGuindaAcceso from '@/assets/fondo-guinda-acceso.webp'
import { cn } from '@/lib/utils'

export function LayoutAcceso({ children, panelAmplio }: {
  children: ReactNode
  panelAmplio?: boolean
}) {
  return (
    <div className={cn(
      'mx-auto grid w-full items-stretch px-5 py-10 sm:px-8',
      panelAmplio
        ? 'max-w-[1300px] lg:grid-cols-[minmax(0,3fr)_minmax(0,2fr)] lg:gap-8 lg:py-11'
        : 'max-w-[1120px] lg:grid-cols-[minmax(0,0.82fr)_minmax(0,1fr)] lg:py-20',
    )}>
      <aside className={cn(
        'relative isolate hidden flex-col justify-between gap-10 overflow-hidden bg-brand-wine px-9 py-12 text-white lg:flex',
        panelAmplio ? 'rounded-xl lg:min-h-[36rem] lg:p-10 dark:bg-muted' : 'rounded-l-2xl border-b-4 border-progress',
      )}>
        {panelAmplio && (
          <img src={fondoGuindaAcceso} alt="" aria-hidden="true"
            className="absolute inset-0 h-full w-full scale-135 object-cover dark:opacity-60 dark:mix-blend-luminosity" />
        )}
        <div className="relative flex flex-col gap-5">
          <span className={cn('w-fit text-sd font-bold uppercase', panelAmplio ? 'tracking-wide text-progress' : 'border-b border-progress pb-2 tracking-widest text-white')}>Ventanilla digital</span>
          <p className={cn('font-serif', panelAmplio ? 'max-w-lg text-[2.5rem] leading-snug font-bold' : 'text-h2 leading-tight font-normal')}>Catastro Municipal de Coatzacoalcos</p>
          <p className={cn('text-white/90', panelAmplio ? 'max-w-xl text-xl leading-snug font-semibold' : 'text-b1 leading-relaxed')}>
            {panelAmplio
              ? 'Consulta tus predios, los recibos de tu vivienda y solicita documentos con validez verificable por QR.'
              : 'Consulta tus predios, recibos y documentos desde un solo lugar.'}
          </p>
        </div>
        <ul className={cn('relative flex flex-col gap-4 [&_svg]:size-5 [&_svg]:shrink-0 [&_svg]:text-progress', panelAmplio ? 'text-base' : 'text-sd')}>
          <li className="flex items-center gap-3"><Map aria-hidden />{panelAmplio ? 'Tus predios en el mapa, vinculados por CURP o RFC' : 'Tus predios en el mapa'}</li>
          <li className="flex items-center gap-3"><ReceiptText aria-hidden />{panelAmplio ? 'Recibos del predial por vivienda' : 'Recibos de tu vivienda'}</li>
          <li className="flex items-center gap-3"><FileCheck2 aria-hidden />{panelAmplio ? 'Documentos firmados con vigencia y QR' : 'Documentos verificables por QR'}</li>
        </ul>
      </aside>
      <div className={cn(
        'flex min-w-0 flex-col gap-6 rounded-2xl border bg-card p-6 text-card-foreground sm:p-9',
        panelAmplio ? 'rounded-xl shadow-sm lg:p-8' : 'shadow-lg lg:rounded-l-none lg:p-11',
      )}>{children}</div>
    </div>
  )
}
