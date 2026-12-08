/**
 * Gestor del caso y Director que autorizó, como renglones de la ficha del trámite (puntos 2 y 4 del profe).
 * Solo el personal los recibe. Los dos renglones están siempre («—» sin nombre) para que nada brinque
 * cuando el Gestor toma el caso o el Director firma.
 */
export function Responsables({ gestor, director }: { gestor?: string | null; director?: string | null }) {
  return (
    <>
      <div>
        <dt className="text-muted-foreground">Gestor</dt>
        <dd className="font-semibold">{gestor || '—'}</dd>
      </div>
      <div>
        <dt className="text-muted-foreground">Autorizó</dt>
        <dd className="font-semibold">{director || '—'}</dd>
      </div>
    </>
  )
}
