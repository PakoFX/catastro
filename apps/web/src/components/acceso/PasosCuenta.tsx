import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { Check, Lock } from 'lucide-react'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { PERMISOS_MIS_PREDIOS, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'
import { cn } from '@/lib/utils'

/**
 * #913 (RF-CTA-13): si la cuenta del ciudadano o de la persona moral todavía no confirma su identidad. Sin ella no
 * hay trámites, vinculación ni predios; las pantallas muestran los pasos en lugar de su contenido.
 */
export function useIdentidadCuenta() {
  const sesion = useQuery(consultaSesion()).data?.data
  const aplica = !!sesion && !esPersonal(sesion.rol) && tieneAlgunPermiso(sesion, PERMISOS_MIS_PREDIOS)
  const consulta = useQuery({ ...getMiIdentidadQueryOptions(), enabled: aplica })
  const identidad = consulta.data?.data
  return { cargando: aplica && consulta.isPending, pendiente: aplica && !!identidad && !identidad.probada, identidad }
}

type Estado = 'hecho' | 'actual' | 'bloqueado'

/** Qué dice y qué botón lleva el paso de la identidad según cómo va su revisión. */
function pasoIdentidad(estado: string, moral: boolean): { texto: string; boton?: string } {
  if (estado === 'por_revisar') return { texto: 'Recibimos tus documentos. Un Gestor los revisa y te avisamos por correo cuando termine.' }
  if (estado === 'observada') return { texto: 'Un Gestor te pidió corregir un documento. Lee el motivo y sube el documento otra vez.', boton: 'Corregir mis documentos' }
  if (estado === 'rechazada') {
    return { texto: 'No pudimos confirmar tu identidad con esos documentos. Acude al Catastro con tu identificación oficial, de lunes a viernes de 8:00 a 15:00.' }
  }
  return moral
    ? { texto: 'Sube el acta constitutiva, la INE y el poder del representante, y la constancia del RFC.', boton: 'Subir mis documentos' }
    : { texto: 'Sube una foto de cada lado de tu INE.', boton: 'Subir mi INE' }
}

/**
 * #913: los pasos de una cuenta nueva, en orden. Dice cuál sigue y qué hacer; los siguientes se ven bloqueados.
 * Se muestra en el inicio y en lugar de «Mis predios», «Mis trámites» y «Recibos» mientras falte la identidad.
 */
export function PasosCuenta() {
  const { pendiente, identidad } = useIdentidadCuenta()
  if (!pendiente || !identidad) return null
  const { texto, boton } = pasoIdentidad(identidad.estado, identidad.tipo_persona === 'moral')
  return (
    <section aria-labelledby="pasos-cuenta" className="flex flex-col gap-4 rounded-md border border-border bg-card p-5 sm:p-6">
      <h2 id="pasos-cuenta" className="text-sh1">Para empezar, sigue estos pasos</h2>
      <ol className="flex flex-col gap-3">
        <Paso numero={1} estado="hecho" titulo="Crea tu cuenta" />
        <Paso numero={2} estado="hecho" titulo="Confirma tu correo" />
        <Paso numero={3} estado="actual" titulo="Confirma tu identidad">
          <p>{texto}</p>
          {boton ? (
            <Button asChild className="w-fit">
              <Link to="/identidad">{boton}</Link>
            </Button>
          ) : (
            <Link to="/identidad" className="w-fit font-semibold text-primary underline">Ver Mi identidad</Link>
          )}
        </Paso>
        <Paso numero={4} estado="bloqueado" titulo="Haz tus trámites">
          <p>Cuando confirmemos tu identidad podrás ver tus predios, pedir cédulas y constancias, y pagar tu predial.</p>
        </Paso>
      </ol>
    </section>
  )
}

function Paso({ numero, estado, titulo, children }: { numero: number; estado: Estado; titulo: string; children?: ReactNode }) {
  return (
    <li aria-current={estado === 'actual' ? 'step' : undefined}
      className={cn('flex gap-4 rounded-md p-4', estado === 'actual' && 'bg-primary/10 inset-ring-2 inset-ring-primary', estado === 'bloqueado' && 'text-muted-foreground')}>
      <span aria-hidden className={cn('grid size-9 shrink-0 place-items-center rounded-full text-b1 font-bold',
        estado === 'hecho' ? 'bg-success-bg text-success-fg' : estado === 'actual' ? 'bg-primary text-primary-foreground' : 'bg-muted')}>
        {estado === 'hecho' ? <Check className="size-5" /> : estado === 'bloqueado' ? <Lock className="size-4" /> : numero}
      </span>
      <div className="flex min-w-0 flex-col gap-2">
        <p className="text-b1 font-semibold">
          <span className="sr-only">Paso {numero}: </span>
          {titulo}
          <span className="sr-only">{estado === 'hecho' ? ' (hecho)' : estado === 'actual' ? ' (lo que sigue)' : ' (después)'}</span>
        </p>
        {children}
      </div>
    </li>
  )
}
