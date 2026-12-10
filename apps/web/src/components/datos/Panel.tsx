import type { ReactNode } from 'react'

import { cn } from '@/lib/utils'

/** Tarjeta de sección del dashboard con título y contenido libre. */
export function Panel({ titulo, children, className }: { titulo: string; children: ReactNode; className?: string }) {
  return (
    <section className={cn('flex flex-col gap-4 rounded-2xl border bg-card p-6 shadow-sm', className)}>
      <h2 className="text-sh1">{titulo}</h2>
      {children}
    </section>
  )
}
