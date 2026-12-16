import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute } from '@tanstack/react-router'
import { useEffect } from 'react'
import { z } from 'zod'

import { RequiereIdentidad } from '@/components/acceso/IdentidadPrimero'
import faro from '@/assets/banner-tramites-faro.webp'
import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoClave, formatoDia, formatoFecha } from '@/lib/formato'
import { exigirSesion } from '@/lib/sesion-guardia'
import { PERMISOS_MIS_TRAMITES } from '@/lib/roles'
import { TIPOS_TRAMITE, estadoTramite } from '@/lib/tramites'
import { Contenedor } from '@/components/marco/Contenedor'
import { SeccionTramitesDelPredio } from '@/components/predios/SeccionTramitesDelPredio'
import { Button } from '@/components/ui/button'

const POR_PAGINA = 20

export const Route = createFileRoute('/_publico/mis-tramites/')({
  validateSearch: z.object({
    pagina: z.coerce.number().int().min(1).catch(1),
    // #1128: el predio elegido en «Iniciar un trámite», arriba de la lista.
    predio: z.uuid().optional().catch(undefined),
  }),
  beforeLoad: ({ context, location }) =>
    exigirSesion(context.queryClient, location.href, PERMISOS_MIS_TRAMITES),
  head: () => ({ meta: [{ title: 'Mis trámites · Catastro Coatzacoalcos' }] }),
  // RF-CTA-16: sin validar la identidad, la cuenta ciudadana ve «Antes valida tu identidad».
  component: () => (
    <RequiereIdentidad>
      <MisTramites />
    </RequiereIdentidad>
  ),
})

function MisTramites() {
  const { pagina, predio } = Route.useSearch()
  const { sesion } = Route.useRouteContext()
  const navegar = Route.useNavigate()
  const lista = useQuery(getMisTramitesQueryOptions({ pagina, por_pagina: POR_PAGINA }, { query: { placeholderData: (p) => p } }))
  const datos = lista.data?.data
  // #687: una página fuera de rango (?pagina=99999) lleva a la última que tiene trámites.
  const ultima = datos ? Math.max(1, Math.ceil(datos.total / POR_PAGINA)) : undefined
  useEffect(() => {
    if (ultima !== undefined && pagina > ultima) void navegar({ search: (s) => ({ ...s, pagina: ultima }), replace: true })
  }, [ultima, pagina, navegar])
  const fueraDeRango = ultima !== undefined && pagina > ultima

  return (
    <Contenedor className="flex flex-col gap-6 py-8">
      <BannerMunicipal foto={faro} />
      {/* #1128: el botón va a la derecha del título en escritorio y debajo en el teléfono. */}
      <header className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-serif text-h1">Mis trámites</h1>
          <p className="text-b1 text-muted-foreground">Elige un folio para ver tu expediente o inicia un trámite nuevo.</p>
        </div>
        <Button asChild><Link to="/mis-tramites" search={{ pagina, predio }} hash="iniciar-tramite">Iniciar un trámite</Link></Button>
      </header>
      {/* #1128: lo mismo que «Trámites del predio», aquí arriba: elegir el predio y pedir el trámite sin salir de la página. */}
      <section id="iniciar-tramite" aria-labelledby="titulo-iniciar" className="grid scroll-mt-24 gap-4">
        <h2 id="titulo-iniciar" className="text-sh1">Iniciar un trámite</h2>
        <SeccionTramitesDelPredio predio={predio} permisos={sesion.permisos} compacta
          onElegir={(uuid) => navegar({ search: (s) => ({ ...s, predio: uuid }), replace: true, resetScroll: false })}
          sinPredios={<SinPredios permisos={sesion.permisos} />} />
        <OtrosTramites permisos={sesion.permisos} />
      </section>
      <h2 className="text-sh1">Tus trámites</h2>
      <MarcoTabla>
        <Table movil="filas" aria-label="Mis trámites">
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
            {lista.isPending || fueraDeRango ? (
              <FilasCargando columnas={6} />
            ) : lista.isError ? (
              <FilaMensaje columnas={6} error>{interpretarError(lista.error).message}</FilaMensaje>
            ) : datos?.elementos.length === 0 ? (
              <FilaMensaje columnas={6}>
                <span className="flex flex-wrap items-center justify-center gap-3">
                  Aún no has solicitado trámites.
                  {/* #1128: lleva a «Iniciar un trámite», arriba en esta misma página. */}
                  <Button asChild><Link to="/mis-tramites" search={{ pagina, predio }} hash="iniciar-tramite">Iniciar un trámite</Link></Button>
                </span>
              </FilaMensaje>
            ) : (
              datos?.elementos.map((t) => {
                const e = estadoTramite(t.estado)
                return (
                  <TableRow key={t.folio}>
                    <TableCell etiquetaMovil="Folio">
                      <Link to="/mis-tramites/$folio" params={{ folio: t.folio }} className="font-mono font-semibold text-primary underline">
                        {t.folio}
                      </Link>
                    </TableCell>
                    <TableCell etiquetaMovil="Trámite">{TIPOS_TRAMITE[t.tipo] ?? t.tipo}</TableCell>
                    <TableCell etiquetaMovil="Predio">
                      <span className="block">{t.direccion ?? '—'}</span>
                      <span className="font-mono text-sd text-muted-foreground">{formatoClave(t.clave)}</span>
                    </TableCell>
                    <TableCell etiquetaMovil="Estado">
                      <Chip tono={e.tono} tamano="chico">{e.etiqueta}</Chip>
                    </TableCell>
                    <TableCell etiquetaMovil="Solicitado">{formatoFecha(t.fecha_solicitud)}</TableCell>
                    <TableCell etiquetaMovil="Fecha límite">{formatoDia(t.fecha_limite)}</TableCell>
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
          onCambiar={(p) => navegar({ search: (s) => ({ ...s, pagina: p }) })}
        />
      </MarcoTabla>
    </Contenedor>
  )
}

const enlace = 'font-semibold text-primary underline underline-offset-4 focus-visible:outline-2 focus-visible:outline-ring'

/** #1128: los trámites que no salen de un predio que ya está en la cuenta (alta, cambio de propietario, vincular). */
function OtrosTramites({ permisos }: { permisos: string[] }) {
  const alta = permisos.includes('tramite:solicitar:propios')
  const vincular = permisos.includes('predio:vincular:propios')
  if (!alta && !vincular) return null
  return (
    <div className="flex flex-wrap items-center gap-x-5 gap-y-1 text-b1">
      <span className="text-muted-foreground">¿Tu predio no aparece?</span>
      {alta && <Link to="/mis-predios/alta" className={`inline-flex min-h-12 items-center ${enlace}`}>Registrar un predio nuevo</Link>}
      {alta && <Link to="/mis-predios/cambio-propietario" className={`inline-flex min-h-12 items-center ${enlace}`}>Cambio de propietario</Link>}
      {vincular && <Link to="/mis-predios/vincular" className={`inline-flex min-h-12 items-center ${enlace}`}>Vincular con tu recibo predial</Link>}
    </div>
  )
}

function SinPredios({ permisos }: { permisos: string[] }) {
  return (
    <div className="grid gap-2 rounded-2xl border border-dashed border-border p-5 text-b1">
      <p className="font-semibold">Todavía no tienes predios en tu cuenta.</p>
      <p className="text-muted-foreground">Para pedir un trámite, primero agrega tu predio con alguna de las opciones de abajo.</p>
      {!permisos.includes('tramite:solicitar:propios') && !permisos.includes('predio:vincular:propios') && (
        <p className="text-muted-foreground">Tu cuenta no puede agregar predios.</p>
      )}
    </div>
  )
}
