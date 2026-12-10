import type { ReactNode } from 'react'

export function SeccionInformativa({ titulo, subtitulo, children }: { titulo: string; subtitulo?: string; children: ReactNode }) {
  return (
    <section className="flex min-w-0 flex-col gap-4 rounded-2xl border border-border bg-card p-4 text-card-foreground [overflow-wrap:anywhere] sm:p-6">
      <header className="flex flex-col gap-1">
        <h2 className="text-sh1 font-semibold">{titulo}</h2>
        {subtitulo && <p className="text-sd text-muted-foreground">{subtitulo}</p>}
      </header>
      {children}
    </section>
  )
}
