import type { ReactNode } from 'react'

import logo from '@/assets/logo-coatzacoalcos.webp'

/** Marco institucional: banda guinda con filete dorado y leyenda académica al pie. */
export function Marco({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-dvh flex-col bg-background text-foreground">
      <header className="border-b-4 border-progress bg-primary px-4 py-3">
        <img src={logo} alt="H. Ayuntamiento de Coatzacoalcos" className="h-10 w-auto" />
      </header>
      <main className="mx-auto w-full max-w-5xl flex-1 px-4 py-10">{children}</main>
      <footer className="bg-primary px-4 py-2 text-center text-sd font-semibold text-primary-foreground">
        PROTOTIPO ACADÉMICO CON DATOS FICTICIOS · SIN VALIDEZ OFICIAL
      </footer>
    </div>
  )
}
