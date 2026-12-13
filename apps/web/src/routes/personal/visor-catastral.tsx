import { useQuery } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { MapPin, PanelLeftClose, PanelLeftOpen, Search } from 'lucide-react'
import { useEffect, useRef, useState } from 'react'
import { z } from 'zod'

import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { FiltroOpciones } from '@/components/datos/Filtro'
import { MapaMunicipalDirector } from '@/components/mapa/MapaMunicipalDirector'
import { FichaPredio } from '@/components/predios/FichaPredio'
import { ActividadDeUsuarioEnPredio, PrediosDeUsuario } from '@/components/predios/PrediosDeUsuario'
import { HistorialDelPredio } from '@/components/predios/HistorialDelPredio'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Skeleton } from '@/components/ui/skeleton'
import { getPrediosDeUsuarioQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { getBuscarQueryOptions, getFichaQueryOptions } from '@/lib/api/endpoints/predios/predios'
import { BuscarParams } from '@/lib/api/modelos/buscarParams.zod'
import { ZONAS } from '@/lib/ordenes'
import { formatoDireccion } from '@/lib/formato'
import { useConsultaMedios } from '@/lib/pantalla'
import { exigirPermiso } from '@/lib/sesion-guardia'
import { cn } from '@/lib/utils'

// #651: lo mismo que acepta la API; con menos de 3 letras no se busca y se avisa.
const MIN_BUSQUEDA = 3
/** Letras y números del texto: dos emojis o «--» no cuentan para el mínimo. */
const utiles = (t: string) => (t.match(/[\p{L}\p{N}]/gu) ?? []).length
const MAX_BUSQUEDA = 100
const POR_PAGINA = 5
// #716: lo que tapa el panel, para que el mapa centre el predio en lo libre. A la izquierda en pantalla ancha
// (25rem + márgenes); abajo en el teléfono (el panel llega a la mitad de la altura). Plegado, casi nada.
const MARGEN_ANCHO = { top: 0, right: 0, bottom: 0, left: 432 }
const MARGEN_ANGOSTO = { top: 0, right: 0, bottom: 320, left: 0 }
const MARGEN_PLEGADO = { top: 56, right: 0, bottom: 0, left: 0 }
const MARGEN_ACOSTADO = { top: 0, right: 0, bottom: 0, left: 336 }

const filtros = BuscarParams.pick({ zona: true, uso: true, tipo_registro: true })
const USOS = [
  { valor: 'habitacional', etiqueta: 'Habitacional' },
  { valor: 'comercial', etiqueta: 'Comercial' },
  { valor: 'industrial', etiqueta: 'Industrial' },
  { valor: 'indefinido', etiqueta: 'Indefinido' },
]
const REGISTROS = [
  { valor: 'privado', etiqueta: 'Privado' },
  { valor: 'dominio_publico_municipal', etiqueta: 'Bien municipal' },
  { valor: 'ejido', etiqueta: 'Ejido' },
  { valor: 'institucion', etiqueta: 'Institución' },
]

export const Route = createFileRoute('/personal/visor-catastral')({
  validateSearch: z.object({
    predio: z.string().optional().catch(undefined),
    // #915: el Administrador elige un usuario y ve sus predios.
    usuario: z.coerce.number().int().positive().optional().catch(undefined),
    q: z.string().max(MAX_BUSQUEDA).optional().catch(undefined),
    zona: filtros.shape.zona.catch(undefined),
    uso: filtros.shape.uso.catch(undefined),
    tipo_registro: filtros.shape.tipo_registro.catch(undefined),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['predio:ver:todos']),
  head: () => ({ meta: [{ title: 'Visor Catastral Municipal · Backoffice' }] }),
  component: VisorCatastral,
})

function VisorCatastral() {
  const { predio, usuario: usuarioElegido, q: consultaActiva = '', zona, uso, tipo_registro } = Route.useSearch()
  const navegar = Route.useNavigate()
  const { sesion } = Route.useRouteContext()
  // #915: solo quien administra usuarios elige uno y ve sus predios.
  const administra = !!sesion?.permisos.includes('usuario:administrar:todos')
  const usuario = administra ? usuarioElegido : undefined
  const prediosDelUsuario = useQuery({ ...getPrediosDeUsuarioQueryOptions(usuario ?? 0), enabled: !!usuario, retry: false })
  const [busqueda, setBusqueda] = useState(consultaActiva)
  const [muyCorta, setMuyCorta] = useState(false)
  const [cuantos, setCuantos] = useState(POR_PAGINA)
  // El panel se pliega para dejar libre el mapa; elegir un predio lo vuelve a abrir para mostrar su ficha.
  const [abierto, setAbierto] = useState(true)
  const [vacia, setVacia] = useState(false)
  const [acercado, setAcercado] = useState(false)
  const ancho = useConsultaMedios('(min-width: 64rem)')
  const acostado = useConsultaMedios('(orientation: landscape)')
  const fichaRef = useRef<HTMLDivElement>(null)

  const seleccionar = (uuid: string) => {
    navegar({ search: (s) => ({ ...s, predio: uuid }), replace: true })
    setAbierto(true)
  }

  const ficha = useQuery({
    ...getFichaQueryOptions(predio ?? ''),
    enabled: !!predio,
  })

  // #716: al elegir un predio, su ficha se ve sin desplazar el panel a mano. Se repite al cargar la ficha: mientras
  // carga, el panel cambia de alto y el primer desplazamiento se queda corto.
  useEffect(() => {
    if (predio) fichaRef.current?.scrollIntoView({ block: 'start' })
  }, [predio, ficha.status])

  const q = utiles(consultaActiva) >= MIN_BUSQUEDA ? consultaActiva : undefined
  const hayBusqueda = Boolean(q || zona || uso || tipo_registro)
  const resultadosBusqueda = useQuery({
    ...getBuscarQueryOptions({ q, zona, uso, tipo_registro, por_pagina: cuantos }),
    enabled: hayBusqueda,
    placeholderData: (previos) => previos,
  })
  const filtrar = (cambio: z.infer<typeof filtros>) => {
    setCuantos(POR_PAGINA)
    navegar({ search: (s) => ({ ...s, ...cambio }) })
  }

  const ejecutarBusqueda = (e: React.FormEvent) => {
    e.preventDefault()
    const texto = busqueda.trim()
    const corta = texto.length > 0 && utiles(texto) < MIN_BUSQUEDA
    setMuyCorta(corta)
    // #716: «Buscar» sin texto ni filtros no hacía nada; ahora dice qué escribir.
    const sinNada = texto.length === 0 && !zona && !uso && !tipo_registro
    setVacia(sinNada)
    if (corta || sinNada) return
    setCuantos(POR_PAGINA)
    navegar({ search: (s) => ({ ...s, q: texto || undefined }), replace: true })
  }
  const total = resultadosBusqueda.data?.data.total ?? 0
  const mostrados = resultadosBusqueda.data?.data.elementos.length ?? 0

  return (
    // Llena el <main> del personal (que es relative): el mapa ocupa todo y el panel flota encima,
    // a la izquierda en pantalla ancha y abajo en el teléfono, como Mis predios.
    <div className="absolute inset-0">
      <MapaMunicipalDirector
        predioSeleccionado={predio}
        onSeleccionarPredio={seleccionar}
        onAcercar={() => setAcercado(true)}
        encuadre={prediosDelUsuario.data?.data.caja}
        // Con el teléfono acostado el panel va a la izquierda (abajo tapaba casi todo el mapa y el predio quedaba fuera).
        margen={!abierto ? MARGEN_PLEGADO : ancho ? MARGEN_ANCHO : acostado ? MARGEN_ACOSTADO : MARGEN_ANGOSTO}
        className="absolute inset-0 rounded-none border-0"
      />
      {/* Capa transparente: deja pasar el ratón al mapa salvo sobre el panel. */}
      <div className="pointer-events-none absolute inset-0 z-10 flex flex-col justify-end p-2 pb-8 max-lg:landscape:justify-start max-lg:landscape:pb-2 lg:justify-start lg:p-4">
        <section
          aria-labelledby="titulo-visor"
          className={cn(
            'pointer-events-auto flex max-h-1/2 flex-col gap-4 overflow-y-auto rounded-md border border-border bg-background/95 shadow-lg backdrop-blur-sm max-lg:landscape:max-h-full lg:max-h-full',
            abierto ? 'w-full p-4 max-lg:landscape:w-80 lg:w-100 lg:p-5' : 'w-fit self-start',
          )}
        >
          <header className="flex items-start justify-between gap-2">
            <div className={abierto ? 'min-w-0' : 'sr-only'}>
              <h1 id="titulo-visor" className="font-serif text-h2">
                Visor cartográfico
              </h1>
              <p className="text-sd text-muted-foreground">Explora el municipio por zonas, colonias, manzanas y predios.</p>
            </div>
            <Button
              type="button"
              size="sm"
              variant="ghost"
              className={abierto ? undefined : 'bg-primary text-primary-foreground hover:bg-primary/90 hover:text-primary-foreground'}
              aria-label={abierto ? 'Ocultar panel del visor' : 'Mostrar panel del visor'}
              aria-expanded={abierto}
              aria-controls="cuerpo-visor"
              onClick={() => setAbierto((a) => !a)}
            >
              {abierto ? <PanelLeftClose aria-hidden /> : <PanelLeftOpen aria-hidden />}
              {abierto ? 'Ocultar' : 'Mostrar visor'}
            </Button>
          </header>

          <div id="cuerpo-visor" hidden={!abierto} className="flex flex-col gap-4">
            {administra && (
              <PrediosDeUsuario
                usuario={usuario}
                predio={predio}
                onUsuario={(id) => navegar({ search: (s) => ({ ...s, usuario: id, predio: undefined }), replace: true })}
                onPredio={seleccionar}
              />
            )}

            <form onSubmit={ejecutarBusqueda} role="search" className="flex gap-2">
              <div className="relative min-w-0 flex-1">
                <Search className="pointer-events-none absolute left-2.5 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" aria-hidden />
                <Input
                  type="search"
                  aria-label="Buscar predio por clave, titular, calle o colonia"
                  placeholder="Clave, titular, calle o colonia"
                  value={busqueda}
                  maxLength={MAX_BUSQUEDA}
                  onChange={(e) => {
                    setBusqueda(e.target.value)
                    setMuyCorta(false)
                    setVacia(false)
                  }}
                  aria-invalid={muyCorta || vacia || undefined}
                  aria-describedby={muyCorta ? 'visor-busqueda-corta' : vacia ? 'visor-busqueda-vacia' : undefined}
                  className="pl-8"
                />
              </div>
              <Button type="submit" variant="secondary" size="default">
                Buscar
              </Button>
            </form>
            {vacia && (
              <p id="visor-busqueda-vacia" role="alert" className="-mt-2 text-sd text-destructive">
                Escribe una clave, calle, colonia o titular.
              </p>
            )}
            {muyCorta && (
              <p id="visor-busqueda-corta" role="alert" className="-mt-2 text-sd text-destructive">
                Escribe al menos {MIN_BUSQUEDA} letras o números para buscar.
              </p>
            )}

            <div className="grid grid-cols-2 gap-2">
              <FiltroOpciones
                id="visor-zona" etiqueta="Zona" valor={zona} opciones={ZONAS}
                className="w-full min-w-0" onCambiar={(v) => filtrar({ zona: filtros.shape.zona.parse(v) })}
              />
              <FiltroOpciones
                id="visor-uso" etiqueta="Uso" valor={uso} opciones={USOS}
                className="w-full min-w-0" onCambiar={(v) => filtrar({ uso: filtros.shape.uso.parse(v) })}
              />
              <FiltroOpciones
                id="visor-tipo-registro" etiqueta="Tipo de registro" valor={tipo_registro} opciones={REGISTROS}
                className="col-span-2 w-full min-w-0" onCambiar={(v) => filtrar({ tipo_registro: filtros.shape.tipo_registro.parse(v) })}
              />
            </div>

            {hayBusqueda && (
              resultadosBusqueda.isError ? (
                <ErrorConsulta consulta={resultadosBusqueda} />
              ) : (
                <div aria-busy={resultadosBusqueda.isPending} className="min-h-28 rounded-md border border-border bg-card p-3 shadow-xs">
                  {resultadosBusqueda.isPending ? (
                    <div role="status" className="grid gap-2">
                      <span className="text-sd text-muted-foreground">Buscando predios…</span>
                      <Skeleton className="h-12 w-full" />
                    </div>
                  ) : resultadosBusqueda.data?.data.elementos.length === 0 ? (
                    <p role="status" className="text-sd text-muted-foreground">No se encontraron predios con esa búsqueda.</p>
                  ) : resultadosBusqueda.data?.data && (
                    <>
                      <p className="mb-2 text-sd font-semibold text-muted-foreground">
                        {mostrados < total ? `Resultados: ${mostrados} de ${total}` : `Resultados (${total}):`}
                      </p>
                      <ul className="flex flex-col gap-1.5">
                        {resultadosBusqueda.data.data.elementos.map((item) => (
                          <li key={item.uuid}>
                            <button
                              type="button"
                              onClick={() => seleccionar(item.uuid)}
                              className="flex w-full flex-col gap-0.5 rounded-sm border border-transparent p-2 text-left text-sd transition-colors hover:border-border hover:bg-secondary/70 focus-visible:outline-2 focus-visible:outline-ring"
                            >
                              <span className="font-semibold text-foreground">{item.clave}</span>
                              <span className="text-muted-foreground truncate">
                                {formatoDireccion(item, { separador: ' · ' })}
                              </span>
                              {item.titular && (
                                <span className="truncate text-sd font-medium text-primary">
                                  Propietario: {item.titular}
                                </span>
                              )}
                            </button>
                          </li>
                        ))}
                      </ul>
                      {mostrados < total && cuantos < 100 && (
                        <Button
                          type="button"
                          variant="ghost"
                          size="sm"
                          className="mt-2 w-full"
                          disabled={resultadosBusqueda.isFetching}
                          onClick={() => setCuantos((c) => Math.min(c + 10, 100))}
                        >
                          {resultadosBusqueda.isFetching ? 'Cargando…' : 'Ver más resultados'}
                        </Button>
                      )}
                    </>
                  )}
                </div>
              )
            )}

            {predio ? (
              <div ref={fichaRef} className="flex scroll-mt-4 flex-col gap-2">
                <div className="flex items-center justify-between">
                  <span className="text-xs font-semibold text-muted-foreground uppercase tracking-wider">
                    Predio seleccionado
                  </span>
                  <Button
                    variant="ghost"
                    size="sm"
                    onClick={() => navegar({ search: (s) => ({ ...s, predio: undefined }), replace: true })}
                  >
                    Deseleccionar
                  </Button>
                </div>
                {ficha.isError ? <ErrorConsulta consulta={ficha} /> : <FichaPredio ficha={ficha.data?.data} />}
                {usuario && <ActividadDeUsuarioEnPredio usuario={usuario} predio={predio} />}
                <HistorialDelPredio predio={predio} />
              </div>
            ) : (
              <div className="flex flex-col items-center justify-center gap-2 rounded-md border border-dashed border-border bg-card/60 p-4 text-center text-muted-foreground lg:gap-3 lg:p-8">
                <MapPin className="hidden size-10 stroke-1 lg:block" aria-hidden />
                <p className="text-sd font-medium">Ningún predio seleccionado</p>
                <p role="status" className="text-xs max-w-xs leading-relaxed">
                  {acercado
                    ? 'Ya se ven los lotes: haz clic en uno para ver aquí su información, propietario, avalúo y adeudo.'
                    : 'Haz clic en el mapa para acercarte hasta ver los lotes, y después en un lote o casa para ver aquí su información, propietario, avalúo y adeudo.'}
                </p>
              </div>
            )}
          </div>
        </section>
      </div>
    </div>
  )
}
