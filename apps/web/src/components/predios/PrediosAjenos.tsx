import { useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'

import { DialogoFormulario, type CampoDialogo } from '@/components/datos/DialogoFormulario'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Chip } from '@/components/datos/Chip'
import { useColonias } from '@/lib/api/endpoints/mapa/mapa'
import {
  getMisSeguimientosQueryKey,
  getMisSeguimientosQueryOptions,
  getSeguimientosDeMisPrediosQueryKey,
  getSeguimientosDeMisPrediosQueryOptions,
  useAbrirAltaExenta,
  useDecidirSeguimiento,
  usePedirSeguimiento,
  useSolicitarAltaDeOtro,
} from '@/lib/api/endpoints/predios/predios'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { formatoClave } from '@/lib/formato'

const ESTADOS = {
  pendiente: { etiqueta: 'Espera al dueño', tono: 'aviso' },
  aceptado: { etiqueta: 'Permitido', tono: 'exito' },
  rechazado: { etiqueta: 'Rechazado', tono: 'error' },
  retirado: { etiqueta: 'Permiso retirado', tono: 'neutro' },
} as const

/** RF-MOR-03: la persona moral pide seguir un predio ajeno y ve qué contestó el dueño. */
export function SeguirPredio() {
  const queryClient = useQueryClient()
  const pedir = usePedirSeguimiento()
  const lista = useQuery(getMisSeguimientosQueryOptions()).data?.data ?? []
  return (
    <Panel titulo="Predios que sigo">
      <ul className="flex flex-col gap-2 empty:hidden">
        {lista.map((s) => {
          const e = ESTADOS[s.estado as keyof typeof ESTADOS] ?? ESTADOS.pendiente
          return (
            <li key={s.id} className="flex flex-wrap items-center justify-between gap-2 text-sd">
              <span className="font-mono">{formatoClave(s.clave)}</span>
              <Chip tono={e.tono} tamano="chico">
                {e.etiqueta}
              </Chip>
            </li>
          )
        })}
      </ul>
      <DialogoFormulario
        disparador={
          <Button variant="outline" className="self-start">
            Seguir un predio
          </Button>
        }
        titulo="Seguir un predio ajeno"
        descripcion="El dueño recibe tu solicitud y decide. Antes de que acepte no se muestra ningún dato."
        confirmar="Enviar solicitud"
        campos={[
          { nombre: 'clave', etiqueta: 'Clave catastral' },
          { nombre: 'motivo', etiqueta: 'Para qué', tipo: 'area', minimo: 10 },
        ]}
        accion={async (v) => {
          await pedir.mutateAsync({ data: { clave: v.clave!, motivo: v.motivo! } })
          await queryClient.invalidateQueries({ queryKey: getMisSeguimientosQueryKey() })
          toast.success('Solicitud enviada')
        }}
      />
    </Panel>
  )
}

/** RF-MOR-03: el dueño decide quién puede ver sus predios. */
export function PermisosDeMisPredios() {
  const queryClient = useQueryClient()
  const decidir = useDecidirSeguimiento()
  const lista = useQuery(getSeguimientosDeMisPrediosQueryOptions()).data?.data
  if (!lista?.length) return null
  const accion = (id: number, decision: string, mensaje: string) => async () => {
    await decidir.mutateAsync({ id, data: { decision } })
    await queryClient.invalidateQueries({ queryKey: getSeguimientosDeMisPrediosQueryKey() })
    toast.success(mensaje)
  }
  return (
    <Panel titulo="Quién puede ver tus predios">
      <ul className="flex flex-col divide-y">
        {lista.map((s) => (
          <li key={s.id} className="flex flex-wrap items-center justify-between gap-3 py-3">
            <div>
              <p className="font-semibold">{s.quien}</p>
              <p className="font-mono text-sd">{formatoClave(s.clave)}</p>
              <p className="text-sd text-muted-foreground">{s.motivo}</p>
            </div>
            <div className="flex flex-wrap gap-2">
              {(s.estado === 'pendiente'
                ? [
                    { d: 'acepta', t: 'Permitir', desc: 'Podrá ver la ficha y pedir cédula o constancia con carta poder.', m: 'Permiso dado' },
                    { d: 'rechaza', t: 'Rechazar', desc: 'No verá ningún dato de tu predio.', m: 'Solicitud rechazada' },
                  ]
                : [{ d: 'retira', t: 'Retirar permiso', desc: 'Deja de ver tu predio desde este momento.', m: 'Permiso retirado' }]
              ).map((x) => (
                <DialogoMotivo
                  key={x.d}
                  disparador={<Button variant={x.d === 'acepta' ? 'default' : 'outline'}>{x.t}</Button>}
                  titulo={`${x.t}: ${s.quien}`}
                  descripcion={x.desc}
                  confirmar={x.t}
                  variante={x.d === 'acepta' ? 'default' : 'destructive'}
                  accion={accion(s.id, x.d, x.m)}
                />
              ))}
            </div>
          </li>
        ))}
      </ul>
    </Panel>
  )
}

const PREDIO: CampoDialogo[] = [
  {
    nombre: 'tipo_predio',
    etiqueta: 'Tipo de predio',
    tipo: 'opciones',
    opciones: [
      { valor: 'urbano', etiqueta: 'Urbano' },
      { valor: 'suburbano', etiqueta: 'Suburbano' },
      { valor: 'rural', etiqueta: 'Rural' },
    ],
    inicial: 'urbano',
  },
  { nombre: 'superficie_m2', etiqueta: 'Superficie en m²', sufijo: 'm²' },
  { nombre: 'domicilio', etiqueta: 'Calle y número' },
]
const persona = (quien: string): CampoDialogo[] => [
  { nombre: 'nombre', etiqueta: `Nombre ${quien}` },
  { nombre: 'primer_apellido', etiqueta: 'Primer apellido' },
  { nombre: 'segundo_apellido', etiqueta: 'Segundo apellido', opcional: true },
  { nombre: 'curp', etiqueta: 'CURP' },
]

const titular = (v: Record<string, string>) => ({
  razon_social: v.razon_social || null,
  nombre: v.nombre || null,
  primer_apellido: v.primer_apellido || null,
  segundo_apellido: v.segundo_apellido || null,
  curp: v.curp || null,
  rfc: v.rfc || null,
})

/** RF-MOR-04: alta a nombre de otra persona, con instrumento público o carta poder notariada. */
export function DialogoAltaDeOtro({ onSolicitado }: { onSolicitado: (t: DetalleTramiteOutput) => void }) {
  const solicitar = useSolicitarAltaDeOtro()
  return (
    <DialogoFormulario
      disparador={<Button variant="outline">Alta a nombre de otro</Button>}
      titulo="Alta a nombre de otra persona"
      descripcion="Vas a subir el instrumento público o la carta poder notariada."
      confirmar="Solicitar alta"
      campos={[...PREDIO, ...persona('del dueño'), { nombre: 'rfc', etiqueta: 'RFC', opcional: true }]}
      accion={async (v) =>
        onSolicitado(
          (await solicitar.mutateAsync({ data: { tipo_predio: v.tipo_predio!, superficie_m2: v.superficie_m2!, domicilio: v.domicilio!, titular: titular(v) } })).data,
        )
      }
    />
  )
}

/** RF-MOV-10: el Gestor abre el alta de un bien municipal, ejido o institución. */
export function DialogoAltaExenta({ onAbierta }: { onAbierta: (t: DetalleTramiteOutput) => void }) {
  const abrir = useAbrirAltaExenta()
  const colonias = useColonias().data?.data ?? []
  return (
    <DialogoFormulario
      disparador={<Button>Bien municipal, ejido o institución</Button>}
      titulo="Alta sin cobro"
      descripcion="Sube el documento que lo acredita, traza el predio y el Director autoriza."
      confirmar="Abrir alta"
      campos={[
        {
          nombre: 'tipo_registro',
          etiqueta: 'Tipo',
          tipo: 'opciones',
          opciones: [
            { valor: 'dominio_publico_municipal', etiqueta: 'Bien municipal' },
            { valor: 'ejido', etiqueta: 'Ejido' },
            { valor: 'institucion', etiqueta: 'Institución' },
          ],
        },
        ...PREDIO,
        {
          nombre: 'colonia_id',
          etiqueta: 'Colonia (si la conoces)',
          tipo: 'opciones',
          opcional: true,
          opciones: colonias.map((x) => ({ valor: String(x.id), etiqueta: x.nombre })),
        },
        { nombre: 'razon_social', etiqueta: 'Nombre de la entidad' },
        { nombre: 'rfc', etiqueta: 'RFC de la entidad' },
        ...persona('del representante'),
      ]}
      accion={async (v) =>
        onAbierta(
          (
            await abrir.mutateAsync({
              data: {
                tipo_registro: v.tipo_registro!,
                colonia_id: v.colonia_id ? Number(v.colonia_id) : null,
                tipo_predio: v.tipo_predio!,
                superficie_m2: v.superficie_m2!,
                domicilio: v.domicilio!,
                titular: titular(v),
              },
            })
          ).data,
        )
      }
    />
  )
}
