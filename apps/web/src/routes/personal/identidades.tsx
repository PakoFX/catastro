import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { FileText } from 'lucide-react'
import { toast } from 'sonner'
import { z } from 'zod'

import { AnchoPagina } from '@/components/datos/AnchoPagina'
import { Chip } from '@/components/datos/Chip'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { EncabezadoPagina } from '@/components/datos/EncabezadoPagina'
import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { BarraFiltros, FiltroOpciones, FiltroTexto } from '@/components/datos/Filtro'
import { SelectorOpciones } from '@/components/datos/SelectorOpciones'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import {
  getIdentidadQueryKey,
  getIdentidadQueryOptions,
  getIdentidadesQueryKey,
  getIdentidadesQueryOptions,
  useDecidirIdentidad,
} from '@/lib/api/endpoints/cuentas/cuentas'
import { formatoFecha } from '@/lib/formato'
import { ESTADOS_IDENTIDAD, renapo, ultimaDecision } from '@/lib/identidad'
import { MOTIVOS_IDENTIDAD } from '@/lib/motivos-sugeridos'
import { exigirPermiso } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/personal/identidades')({
  validateSearch: z.object({
    buscar: z.string().optional().catch(undefined),
    // #1089: sin estado, lo que espera revisión; al buscar una cuenta, en cualquier estado.
    estado: z.enum(['por_revisar', 'observada', 'rechazada', 'todas']).optional().catch(undefined),
    tipo: z.enum(['fisica', 'moral']).optional().catch(undefined),
    cuenta: z.coerce.number().int().optional().catch(undefined),
  }),
  beforeLoad: ({ context }) => exigirPermiso(context.sesion, ['identidad:validar:todos']),
  head: () => ({ meta: [{ title: 'Identidades por validar · Backoffice Catastro' }] }),
  component: Identidades,
})

/** RF-CTA-13, RF-MOR-01/02: el Gestor valida a personas morales y ciudadanos. */
/** #1089: los mismos estados que filtra la API; «todas» son las que aún no se validan. */
const FILTRO_ESTADO = [
  { valor: 'por_revisar', etiqueta: 'Por revisar' },
  { valor: 'observada', etiqueta: 'Corrección pedida' },
  { valor: 'rechazada', etiqueta: 'Rechazadas' },
  { valor: 'todas', etiqueta: 'Todas' },
] as const

const FILTRO_TIPO = [
  { valor: 'fisica', etiqueta: 'Física' },
  { valor: 'moral', etiqueta: 'Moral' },
]

function Identidades() {
  const { buscar, estado: elegido, tipo, cuenta } = Route.useSearch()
  const navegar = Route.useNavigate()
  const estado = elegido ?? (buscar ? 'todas' : 'por_revisar')
  const lista = useQuery(getIdentidadesQueryOptions({ buscar, estado, tipo }, { query: { placeholderData: (p) => p } }))
  const filas = lista.data?.data
  const nombreEstado = FILTRO_ESTADO.find((e) => e.valor === estado)!.etiqueta.toLowerCase()
  return (
    <AnchoPagina tipo="datos">
      <EncabezadoPagina titulo="Identidades por validar" descripcion="Cuentas que mandaron sus documentos. Para validar en ventanilla, busca la cuenta." />
      <BarraFiltros>
        <SelectorOpciones
          id="estado"
          etiqueta="Estado"
          valor={estado}
          opciones={[...FILTRO_ESTADO]}
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, estado: v as typeof elegido, cuenta: undefined }) })}
          className="w-full sm:w-48"
        />
        <FiltroOpciones
          id="tipo"
          etiqueta="Tipo de persona"
          valor={tipo}
          opciones={FILTRO_TIPO}
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, tipo: v as typeof tipo, cuenta: undefined }) })}
        />
        <FiltroTexto
          etiqueta="Correo, CURP o RFC"
          valor={buscar}
          placeholder="Escribe y presiona Enter"
          onCambiar={(v) => navegar({ search: (s) => ({ ...s, buscar: v, cuenta: undefined }) })}
        />
      </BarraFiltros>
      <div className="grid items-start gap-6 lg:grid-cols-[minmax(0,1fr)_minmax(0,1.2fr)]">
        {lista.isError ? (
          <ErrorConsulta consulta={lista} />
        ) : !filas ? (
          <Skeleton className="h-40 w-full" />
        ) : filas.length === 0 ? (
          <p className="text-muted-foreground">
            {buscar
              ? `No hay una cuenta sin validar con ese dato en «${nombreEstado}».`
              : estado === 'por_revisar' && !tipo
                ? 'No hay nada por revisar.'
                : `No hay cuentas en «${nombreEstado}»${tipo ? ` de persona ${tipo === 'moral' ? 'moral' : 'física'}` : ''}.`}
          </p>
        ) : (
          <ul className="flex flex-col gap-2">
            {filas.map((f) => (
              <li key={f.usuario_id}>
                <button
                  type="button"
                  aria-current={f.usuario_id === cuenta}
                  onClick={() => navegar({ search: (s) => ({ ...s, cuenta: f.usuario_id }) })}
                  className="flex w-full flex-col gap-1 rounded-lg border bg-card p-4 text-left hover:bg-secondary aria-[current=true]:border-primary"
                >
                  {/* #685: el estado y cuándo la mandó, sin abrir la cuenta. */}
                  <span className="flex flex-wrap items-center justify-between gap-2">
                    <span className="font-semibold">{f.nombre}</span>
                    <Chip tono={(ESTADOS_IDENTIDAD[f.estado] ?? ESTADOS_IDENTIDAD.sin_enviar!).tono} tamano="chico">
                      {(ESTADOS_IDENTIDAD[f.estado] ?? ESTADOS_IDENTIDAD.sin_enviar!).etiqueta}
                    </Chip>
                  </span>
                  <span className="font-mono text-sd">{f.identificador}</span>
                  <span className="text-sd text-muted-foreground">
                    {f.tipo_persona === 'moral' ? 'Persona moral' : 'Persona física'} · {f.correo}
                  </span>
                  <span className="text-sd text-muted-foreground">{f.enviada_en ? `Enviada el ${formatoFecha(f.enviada_en)}` : 'Sin documentos enviados'}</span>
                  {/* #721 */}
                  {f.decidio && <span className="text-sd text-muted-foreground">{ultimaDecision(f.estado)} {f.decidio} · {formatoFecha(f.decidida_en)}</span>}
                </button>
              </li>
            ))}
          </ul>
        )}
        {cuenta && <Cuenta key={cuenta} id={cuenta} />}
      </div>
    </AnchoPagina>
  )
}

const DECISIONES = [
  { decision: 'valida', boton: 'Validar', descripcion: 'La cuenta queda unida a su persona del padrón. Escribe qué revisaste.', variante: 'default' },
  { decision: 'observa', boton: 'Pedir corrección', descripcion: 'La cuenta ve el motivo y vuelve a subir lo que falte.', variante: 'outline' },
  { decision: 'rechaza', boton: 'Rechazar', descripcion: 'La cuenta ya no puede enviar documentos.', variante: 'destructive' },
] as const

function Cuenta({ id }: { id: number }) {
  const queryClient = useQueryClient()
  const consulta = useQuery(getIdentidadQueryOptions(id))
  const decidir = useDecidirIdentidad()
  const d = consulta.data?.data
  if (consulta.isError) return <ErrorConsulta consulta={consulta} />
  if (!d) return <Skeleton className="h-64 w-full" />
  const estado = ESTADOS_IDENTIDAD[d.resumen.estado] ?? ESTADOS_IDENTIDAD.sin_enviar!
  const rechazada = d.resumen.estado === 'rechazada'
  // #1091: ya se pidió corrección; otra vez solo cuando la persona suba lo corregido.
  const esperaCorreccion = d.resumen.estado === 'observada'
  return (
    <Panel titulo={d.resumen.nombre}>
      <Chip tono={estado.tono} tamano="chico">
        {estado.etiqueta}
      </Chip>
      <dl className="grid gap-2 text-sd">
        {d.representante && (
          <div>
            <dt className="text-muted-foreground">Representante</dt>
            <dd className="font-semibold">{d.representante}</dd>
          </div>
        )}
        <div>
          <dt className="text-muted-foreground">En el padrón</dt>
          <dd className="font-semibold">{d.en_padron ?? 'No está; se registra al validar'}</dd>
        </div>
        <div>
          <dt className="text-muted-foreground">CURP en RENAPO</dt>
          <dd>
            <Chip tono={renapo(d.renapo).tono} tamano="chico">
              {renapo(d.renapo).etiqueta}
            </Chip>
          </dd>
        </div>
        {d.motivo && (
          <div>
            <dt className="text-muted-foreground">Último motivo</dt>
            <dd>{d.motivo}</dd>
          </div>
        )}
      </dl>
      {d.cuenta_previa && (
        <p role="alert" className="rounded-md bg-warning-bg p-3 text-sd text-warning-fg">
          Esa persona ya tiene una cuenta: esta no se puede validar.
        </p>
      )}
      {renapo(d.renapo).bloquea && (
        <p role="alert" className="rounded-md bg-warning-bg p-3 text-sd text-warning-fg">
          RENAPO no reconoce esa CURP: no se puede validar. Pide corrección para que la persona revise su CURP.
        </p>
      )}
      <ul className="flex flex-col gap-2">
        {d.documentos.map((x) => (
          <li key={x.clave} className="flex items-center justify-between gap-3">
            <span>{x.nombre}</span>
            {x.subido_en ? (
              <Button variant="outline" asChild>
                <a href={`/api/v1/identidades/${id}/documentos/${x.clave}`} target="_blank" rel="noreferrer">
                  <FileText aria-hidden /> Ver · {formatoFecha(x.subido_en)}
                  <span className="sr-only"> {x.nombre} (se abre en otra pestaña)</span>
                </a>
              </Button>
            ) : (
              <span className="text-sd text-muted-foreground">No lo subió</span>
            )}
          </li>
        ))}
      </ul>
      {/* #763: un rechazo por error se reabre: pedir corrección o validar en ventanilla, con motivo. */}
      {rechazada && (
        <p role="status" className="rounded-md bg-muted p-3 text-sd">
          Esta solicitud fue rechazada. Si fue un error, puedes reabrirla: pide corrección para que la persona vuelva a subir sus
          documentos, o valídala aquí si vino a ventanilla. El motivo queda en la bitácora.
        </p>
      )}
      {esperaCorreccion && (
        <p id="espera-correccion" role="status" className="rounded-md bg-muted p-3 text-sd">
          Ya pediste corrección. «Pedir corrección» se habilita cuando la persona suba sus documentos corregidos.
        </p>
      )}
      {d.resumen.estado !== 'validada' && (
        <div className="flex flex-wrap gap-3">
          {DECISIONES.filter((x) => (x.decision !== 'valida' || !renapo(d.renapo).bloquea) && (x.decision !== 'rechaza' || !rechazada)).map((x) => (
            <DialogoMotivo
              key={x.decision}
              disparador={
                x.decision === 'observa' && esperaCorreccion ? (
                  <Button variant={x.variante} disabled aria-describedby="espera-correccion">
                    {x.boton}
                  </Button>
                ) : (
                  <Button variant={x.variante}>{x.boton}</Button>
                )
              }
              titulo={`${x.boton}: ${d.resumen.nombre}`}
              descripcion={x.descripcion}
              cuando={x.decision === 'observa' ? 'Úsalo si la cuenta puede corregirlo con otro archivo.' : x.decision === 'rechaza' ? 'Solo si no tiene arreglo. Si basta con otro archivo, usa «Pedir corrección».' : undefined}
              sugerencias={x.decision === 'valida' ? undefined : MOTIVOS_IDENTIDAD[x.decision]}
              confirmar={x.boton}
              variante={x.decision === 'rechaza' ? 'destructive' : 'default'}
              minimo={5}
              accion={async (motivo) => {
                // #678: si otro Gestor ya decidió o cambiaron los documentos (409), se recarga para ver lo nuevo.
                const r = await decidir.mutateAsync({ id, data: { decision: x.decision, motivo, revision: d.revision } }).catch(async (e: unknown) => {
                  if (interpretarError(e).status === 409) await queryClient.invalidateQueries({ queryKey: getIdentidadQueryKey(id) })
                  throw e
                })
                queryClient.setQueryData(getIdentidadQueryKey(id), { ...consulta.data!, data: r.data })
                await queryClient.invalidateQueries({ queryKey: [getIdentidadesQueryKey()[0]] })
                toast.success('Decisión guardada')
              }}
            />
          ))}
        </div>
      )}
    </Panel>
  )
}
