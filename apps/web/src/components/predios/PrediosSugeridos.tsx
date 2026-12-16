import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import type { SugerenciasVinculacionOutput } from '@/lib/api/modelos'

/**
 * RF-VIN-05: predios que están a la CURP o RFC de la cuenta. Datos mínimos y sin acceso: elegir uno solo llena la
 * CURP o RFC; para verlo hay que dar el folio del último recibo predial. Va al lado (o debajo) del formulario: al llegar
 * la respuesta crece hacia abajo, sin mover los campos.
 */
export function PrediosSugeridos({
  sugerencias,
  cargando,
  onElegir,
}: {
  sugerencias: SugerenciasVinculacionOutput | undefined
  cargando: boolean
  onElegir: (identificador: string) => void
}) {
  const identificador = sugerencias?.identificador
  const predios = identificador ? (sugerencias?.predios ?? []) : []
  return (
    <section aria-labelledby="predios-sugeridos" aria-busy={cargando} className="flex min-h-28 flex-col gap-2">
      <h2 id="predios-sugeridos" className="text-b1 font-semibold">
        Predios a tu nombre
      </h2>
      {cargando ? (
        <div className="flex flex-col gap-1">
          <Skeleton className="h-4 w-3/4" />
          <Skeleton className="h-12 w-full" />
        </div>
      ) : predios.length && identificador ? (
        <>
          <p className="text-b1 text-muted-foreground">
            A tu {identificador.length === 18 ? 'CURP' : 'RFC'}. Elige uno y escribe el folio de su último recibo.
          </p>
          <ul className="flex max-h-72 flex-col gap-2 overflow-y-auto">
            {predios.map((p, i) => (
              <li key={`${p.termina_en ?? 'sin-clave'}-${i}`}>
                <Button type="button" variant="outline" className="h-auto w-full justify-start bg-card py-2 text-left whitespace-normal" onClick={() => onElegir(identificador)}>
                  <span className="flex flex-col">
                    <span>{p.colonia ?? 'Colonia sin registrar'}</span>
                    <span className="text-xs font-normal text-muted-foreground">
                      Predio {p.tipo_predio}
                      {p.termina_en ? ` · clave que termina en ${p.termina_en}` : ' · aún sin clave'}
                    </span>
                  </span>
                </Button>
              </li>
            ))}
          </ul>
        </>
      ) : (
        <p className="text-b1 text-muted-foreground">Aún no encontramos predios con tu CURP o RFC. Si el predio está con otra, marca la casilla del formulario.</p>
      )}
    </section>
  )
}
