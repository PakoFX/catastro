import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useState } from 'react'

import { Chip } from '@/components/datos/Chip'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Paginacion } from '@/components/datos/Paginacion'
import { DescargasReporte } from '@/components/estadisticas/DescargasReporte'
import { MapaContribuyentesPredial } from '@/components/estadisticas/MapaContribuyentesPredial'
import { Button } from '@/components/ui/button'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import {
  getEstadisticasContribuyentesPredialCsvUrl,
  getEstadisticasContribuyentesPredialPdfUrl,
  getEstadisticasContribuyentesPredialQueryOptions,
} from '@/lib/api/endpoints/estadisticas/estadisticas'
import { formatoPesos } from '@/lib/formato'
import { cn } from '@/lib/utils'

export type GrupoPredialClave = 'al_corriente' | 'vencidos' | 'un_anio' | 'dos_anios' | 'cinco_anios'

const POR_PAGINA = 20

const TONO_GRUPO: Record<string, 'exito' | 'aviso' | 'error' | 'neutro'> = {
  al_corriente: 'exito',
  vencidos: 'aviso',
  un_anio: 'aviso',
  dos_anios: 'error',
  cinco_anios: 'error',
}

const ETIQUETA_GRUPO: Record<GrupoPredialClave, string> = {
  al_corriente: 'Al corriente',
  vencidos: 'Vencidos (< 1 año)',
  un_anio: '1 año',
  dos_anios: '2 a 4 años',
  cinco_anios: '5 años',
}

const GRUPOS_BASE: { grupo: GrupoPredialClave; etiqueta: string }[] = [
  { grupo: 'al_corriente', etiqueta: 'Al corriente' },
  { grupo: 'vencidos', etiqueta: 'Vencidos (< 1 año)' },
  { grupo: 'un_anio', etiqueta: '1 año' },
  { grupo: 'dos_anios', etiqueta: '2 a 4 años' },
  { grupo: 'cinco_anios', etiqueta: '5 años' },
]

export function ReporteContribuyentesPredial({ grupo, onCambiarGrupo }: {
  grupo?: GrupoPredialClave
  onCambiarGrupo: (grupo?: GrupoPredialClave) => void
}) {
  const [pagina, setPagina] = useState(1)
  const consulta = useQuery(getEstadisticasContribuyentesPredialQueryOptions(
    { grupo, pagina, por_pagina: POR_PAGINA },
    { query: { placeholderData: keepPreviousData } },
  ))
  const reporte = consulta.data?.data
  const etiquetaActiva = grupo ? ETIQUETA_GRUPO[grupo] : 'Todos los grupos'
  const filtroDescarga = grupo ? { grupo } : undefined

  function seleccionarGrupo(siguiente?: GrupoPredialClave) {
    setPagina(1)
    onCambiarGrupo(siguiente === grupo ? undefined : siguiente)
  }

  return (
    <div className="flex min-w-0 flex-col gap-6">
      <EncabezadoPagina
        titulo="Contribuyentes por estado del predial"
        descripcion="Clasificación por antigüedad del adeudo no prescrito (últimos 30 bimestres, RF-PAG-09)."
      >
        <DescargasReporte
          csv={getEstadisticasContribuyentesPredialCsvUrl(filtroDescarga)}
          pdf={getEstadisticasContribuyentesPredialPdfUrl(filtroDescarga)}
        />
      </EncabezadoPagina>

      <section aria-labelledby="grupos-predial" className="flex flex-col gap-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 id="grupos-predial" className="text-sh1">Grupos de cumplimiento</h2>
          <Button
            variant={grupo ? 'outline' : 'default'}
            size="sm"
            aria-pressed={!grupo}
            onClick={() => {
              setPagina(1)
              onCambiarGrupo(undefined)
            }}
          >
            Todos los grupos
          </Button>
        </div>
        <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-5">
          {GRUPOS_BASE.map((base) => {
            const datos = reporte?.grupos.find((g) => g.grupo === base.grupo)
            const activo = grupo === base.grupo
            return (
              <button
                key={base.grupo}
                type="button"
                aria-pressed={activo}
                onClick={() => seleccionarGrupo(base.grupo)}
                className={cn(
                  'flex flex-col gap-1.5 rounded-xl border bg-card p-4 text-left shadow-sm transition-colors hover:border-primary/60 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring',
                  activo && 'border-primary bg-primary/5 ring-1 ring-primary',
                )}
              >
                <span className="text-sd font-semibold text-muted-foreground">{datos?.etiqueta ?? base.etiqueta}</span>
                <span className="text-h2 font-semibold tabular-nums">
                  {datos ? datos.contribuyentes.toLocaleString('es-MX') : consulta.isError ? '—' : '…'}
                </span>
                <span className="text-sd text-muted-foreground tabular-nums">
                  {datos ? `${datos.predios.toLocaleString('es-MX')} predios` : '—'}
                </span>
                <span className="text-sd font-semibold tabular-nums">
                  {datos ? formatoPesos(datos.monto_adeudado) : '—'}
                </span>
              </button>
            )
          })}
        </div>
      </section>

      {consulta.isError && <ErrorConsulta consulta={consulta} />}

      <MapaContribuyentesPredial
        colonias={reporte?.colonias}
        etiquetaGrupo={etiquetaActiva}
        esAlCorriente={grupo === 'al_corriente'}
      />

      <section className="flex flex-col gap-3" aria-labelledby="lista-contribuyentes">
        <h2 id="lista-contribuyentes" className="text-sh1">
          Contribuyentes · {etiquetaActiva}
        </h2>
        <MarcoTabla>
          <Table contenedor={{ tabIndex: 0, role: 'region', 'aria-labelledby': 'lista-contribuyentes' }}>
            <TableHeader>
              <TableRow>
                <TableHead>Contribuyente</TableHead>
                <TableHead>Colonia</TableHead>
                <TableHead>Estado</TableHead>
                <TableHead className="text-right">Predios</TableHead>
                <TableHead className="text-right">Bimestres vencidos</TableHead>
                <TableHead className="text-right">Monto adeudado</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {consulta.isPending ? <FilasCargando columnas={6} /> : null}
              {consulta.isError ? <FilaMensaje columnas={6} error>No se pudo cargar la lista de contribuyentes.</FilaMensaje> : null}
              {reporte?.elementos.length === 0 ? (
                <FilaMensaje columnas={6}>No hay contribuyentes en este grupo.</FilaMensaje>
              ) : null}
              {reporte?.elementos.map((c, idx) => (
                <TableRow key={`${c.nombre}-${c.colonia}-${idx}`}>
                  <TableCell className="font-medium">{c.nombre}</TableCell>
                  <TableCell>{c.colonia}</TableCell>
                  <TableCell>
                    <Chip tono={TONO_GRUPO[c.grupo] ?? 'neutro'} tamano="chico">{c.etiqueta_grupo}</Chip>
                  </TableCell>
                  <TableCell className="text-right tabular-nums">{c.predios.toLocaleString('es-MX')}</TableCell>
                  <TableCell className="text-right tabular-nums">{c.bimestres_adeudo.toLocaleString('es-MX')}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatoPesos(c.monto_adeudado)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
          <Paginacion
            pagina={pagina}
            porPagina={POR_PAGINA}
            total={reporte?.total ?? 0}
            nombre="contribuyentes"
            onCambiar={setPagina}
          />
        </MarcoTabla>
      </section>
    </div>
  )
}
