import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { AlertTriangle } from 'lucide-react'

import { getAccesosSospechososQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { formatoFecha } from '@/lib/formato'

/**
 * #768: cuentas e IP con 10 o más intentos fallidos en la última hora. Desde aquí se ven sus intentos y, si es una cuenta,
 * se abre su ficha para bloquearla.
 */
export function AccesosSospechosos() {
  const consulta = useQuery({ ...getAccesosSospechososQueryOptions(), refetchInterval: 60_000 })
  const lista = consulta.data?.data.elementos ?? []
  if (consulta.isPending || consulta.isError) return null
  if (lista.length === 0) {
    return <p className="text-sd text-muted-foreground">Sin ráfagas en la última hora: ninguna cuenta ni IP llega a 10 intentos fallidos.</p>
  }
  return (
    <section aria-labelledby="sospechosos-titulo" className="grid gap-2 rounded-lg bg-warning-bg px-4 py-3 text-warning-fg">
      <h2 id="sospechosos-titulo" className="flex items-center gap-2 font-semibold">
        <AlertTriangle aria-hidden className="size-4 shrink-0" />
        Ráfagas de intentos fallidos en la última hora
      </h2>
      <ul className="grid gap-1.5 text-sd">
        {lista.map((s) => (
          <li key={s.usuario ? `u${s.usuario.id}` : `ip${s.ip}`} className="flex flex-wrap items-baseline gap-x-3 gap-y-1">
            <span className="font-semibold">{s.usuario ? (s.usuario.correo ?? `Cuenta #${s.usuario.id}`) : `IP ${s.ip}`}</span>
            <span>
              {s.fallos} fallos · el último {formatoFecha(s.ultimo)}
            </span>
            <Link
              to="/personal/bitacora"
              search={s.usuario ? { vista: 'accesos', usuario: s.usuario.id, pagina: 1 } : { vista: 'accesos', ip: s.ip ?? undefined, pagina: 1 }}
              className="underline underline-offset-4"
            >
              Ver intentos
            </Link>
            {s.usuario && (
              <Link to="/personal/usuarios/$id" params={{ id: s.usuario.id }} className="underline underline-offset-4">
                Abrir la cuenta para bloquearla
              </Link>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
