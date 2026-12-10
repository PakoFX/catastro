import { Info } from 'lucide-react'

/** #490: por qué se le cobra la diferencia de un alta. El texto lo arma la API; aquí solo se muestra. */
export function ExplicacionCobro({ texto }: { texto?: string | null }) {
  if (!texto) return null
  return (
    <section aria-label="Por qué se te cobra" className="flex gap-2 rounded-md border border-info-fg/30 bg-info-bg p-3 text-sd text-info-fg">
      <Info className="mt-0.5 size-4 shrink-0" aria-hidden />
      <div className="flex flex-col gap-1">
        <h3 className="font-semibold">Por qué se te cobra</h3>
        <p>{texto}</p>
      </div>
    </section>
  )
}
