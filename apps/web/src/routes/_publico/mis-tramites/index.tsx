import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import faro from '@/assets/banner-tramites-faro.jpg'
import logotipo from '@/assets/banner-tramites-logotipo.png'
import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { exigirSesion } from '@/lib/sesion-guardia'
import { TIPOS_TRAMITE, estadoTramite } from '@/lib/tramites'

const POR_PAGINA = 20

export const Route = createFileRoute('/_publico/mis-tramites/')({
  validateSearch: z.object({ pagina: z.coerce.number().int().min(1).catch(1) }),
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, ['tramite:solicitar:propios', 'tramite:solicitar:instrumento']),
  head: () => ({ meta: [{ title: 'Mis trámites · Catastro Coatzacoalcos' }] }),
  component: MisTramites,
})

function MisTramites() {
  const { pagina } = Route.useSearch()
  const navegar = Route.useNavigate()
  const lista = useQuery(getMisTramitesQueryOptions({ pagina, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data

  return (
    <div className="mx-auto flex max-w-[1800px] flex-col gap-6 px-4 py-8 sm:px-6">
+      <div className="relative isolate grid min-h-40 place-items-center overflow-hidden rounded-2xl bg-brand-wine p-5 sm:min-h-52 sm:p-8 lg:min-h-64 dark:bg-card">
        <img src={faro} alt="" className="absolute inset-0 -z-20 size-full object-cover object-[center_57%]" />
        <div className="absolute inset-0 -z-10 bg-black/35" aria-hidden />
        <img
          src={logotipo}
          alt="Gobierno de la Ciudad de Coatzacoalcos 2026–2029"
          className="h-auto w-full max-w-4xl"
          width={4082}
          height={896}
        />
      </div>
      <header>
        <h1 className="font-serif text-h1">Mis trámites</h1>
        <p className="text-b1 text-muted-foreground">
          Para iniciar uno nuevo, elige el predio en{' '}
          <Link to="/mis-predios" search={{}} className="font-semibold text-primary underline">
            Mis predios
          </Link>
          .
        </p>
      </header>
      <MarcoTabla>
        <Table>
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Folio</TableHead>
              <TableHead>Trámite</TableHead>
              <TableHead>Predio</TableHead>
              <TableHead>Estado</TableHead>
              <TableHead>Solicitado</TableHead>
              <TableHead>Fecha límite</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {lista.isPending ? (
              <FilasCargando columnas={6} />
            ) : lista.isError ? (
              <FilaMensaje columnas={6}>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={6}>Aún no has solicitado trámites.</FilaMensaje>
            ) : (
              datos?.elementos.map((t) => {
                const e = estadoTramite(t.estado)
                return (
                  <TableRow key={t.folio}>
                    <TableCell>
                      <Link to="/mis-tramites/$folio" params={{ folio: t.folio }} className="font-mono font-semibold text-primary underline">
                        {t.folio}
                      </Link>
                    </TableCell>
                    <TableCell>{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</TableCell>
                    <TableCell>
                      <span className="block">{t.direccion ?? '—'}</span>
                      <span className="font-mono text-sd text-muted-foreground">{formatoClave(t.clave)}</span>
                    </TableCell>
                    <TableCell>
                      <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
                    </TableCell>
                    <TableCell>{formatoFecha(t.fecha_solicitud)}</TableCell>
                    <TableCell>{formatoDia(t.fecha_limite)}</TableCell>
                  </TableRow>
                )
              })
            )}
          </TableBody>
        </Table>
        <Paginacion
          pagina={pagina}
          porPagina={POR_PAGINA}
          total={datos?.total ?? 0}
          nombre="trámites"
          onCambiar={(p) => navegar({ search: { pagina: p } })}
        />
      </MarcoTabla>
    </div>
  )
}
