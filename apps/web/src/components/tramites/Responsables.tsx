/**
 * Gestor del caso y Director que autorizó, como renglones de la ficha del trámite (puntos 2 y 4 del profe). Solo el
 * personal los recibe. «Autorizó» está siempre («—» sin nombre) para que nada brinque cuando el Director firma.
 * #685: con el trámite abierto, el Gestor lo dice la barra del caso, arriba; aquí solo va (`gestor`) cuando ya terminó.
 */
export function Responsables({ gestor, director }: { gestor?: string | null; director?: string | null }) {
  return (
    <>
      {gestor !== undefined && (
        <div>
          <dt className="text-muted-foreground">Gestor</dt>
          <dd className="font-semibold">{gestor || '—'}</dd>
        </div>
      )}
      <div>
        <dt className="text-muted-foreground">Autorizó</dt>
        <dd className="font-semibold">{director || '—'}</dd>
      </div>
    </>
  )
}
