import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'

import { resultadoAcceso } from '@/components/accesos/motivos'
import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Panel } from '@/components/datos/Panel'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getListarAccesosQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { formatoFecha } from '@/lib/formato'

/** #768: los últimos 10 intentos de inicio de sesión de la cuenta, junto a sus acciones (bloquear, desbloquear). */
export function UltimosAccesos({ id }: { id: number }) {
  const consulta = useQuery(getListarAccesosQueryOptions({ usuario: id, por_pagina: 10 }))
  const datos = consulta.data?.data
  const fallidos = datos?.elementos.filter((i) => !i.exito).length ?? 0
  return (
    <Panel titulo="Últimos accesos">
      <p className="text-sd text-muted-foreground">
        Los últimos 10 intentos de iniciar sesión en esta cuenta, con su IP y navegador. Después de 5 fallos seguidos, la cuenta se
        bloquea 15 minutos y a la persona le llega un correo.
        {datos && datos.total > 10 && (
          <>
            {' '}
            <Link to="/personal/bitacora" search={{ vista: 'accesos', usuario: id, pagina: 1 }} className="text-primary underline underline-offset-4">
              Ver los {datos.total} intentos en la bitácora
            </Link>
          </>
        )}
      </p>
      {fallidos >= 5 && (
        <p role="status" className="rounded-lg bg-warning-bg px-3 py-2 text-sd text-warning-fg">
          {fallidos} de los últimos 10 intentos fallaron. Si no fue la persona, puedes bloquear la cuenta.
        </p>
      )}
      <MarcoTabla>
        <Table aria-label="Últimos intentos de inicio de sesión">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Fecha</TableHead>
              <TableHead>Resultado</TableHead>
              <TableHead>IP</TableHead>
              <TableHead>Navegador</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {consulta.isPending ? (
              <FilasCargando columnas={4} />
            ) : consulta.isError ? (
              <FilaMensaje columnas={4} error>{interpretarError(consulta.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={4}>Todavía no hay intentos de inicio de sesión.</FilaMensaje>
            ) : (
              datos?.elementos.map((i) => {
                const r = resultadoAcceso(i)
                return (
                  <TableRow key={i.id}>
                    <TableCell className="whitespace-nowrap">{formatoFecha(i.fecha)}</TableCell>
                    <TableCell>
                      <Chip tono={r.tono} tamano="chico" title={r.detalle}>{r.etiqueta}</Chip>
                    </TableCell>
                    <TableCell className="font-mono text-sd">{i.ip ?? '—'}</TableCell>
                    <TableCell className="max-w-64 truncate text-sd text-muted-foreground" title={i.agente ?? undefined}>
                      {i.agente ?? '—'}
                    </TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
      </MarcoTabla>
    </Panel>
  )
}
