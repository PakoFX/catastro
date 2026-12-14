import { useQuery } from '@tanstack/react-query'
import { Link, useMatch } from '@tanstack/react-router'
import { ShieldAlert } from 'lucide-react'
import type { ReactNode } from 'react'

import { Contenedor } from '@/components/marco/Contenedor'
import { ControlesAsistencia } from '@/components/marco/ControlesAsistencia'
import { Button } from '@/components/ui/button'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { MiIdentidad } from '@/lib/api/modelos/miIdentidad.zod'
import { consultaSesion, esPersonal } from '@/lib/sesion'

/** Qué hacer según el estado de la validación (RF-CTA-16). */
const TEXTOS: Record<string, string> = {
  por_revisar: 'Ya recibimos tus documentos. Un Gestor los está revisando y te avisaremos por correo cuando termine.',
  observada: 'El Gestor pidió corregir uno de tus documentos. Abre «Mi identidad», lee el motivo y reemplaza el archivo.',
  rechazada:
    'No pudimos validar tu identidad. Acude al Catastro con tu identificación oficial: ahí revisan tu caso y pueden validarte o pedirte otros documentos.',
}

const SIN_ENVIAR: Record<string, string> = {
  moral:
    'Sube el acta constitutiva, la identificación y el poder del representante legal y la constancia del RFC. Un Gestor los revisará y te avisaremos por correo.',
  fisica: 'Sube tu INE (frente y reverso). Un Gestor la revisará y te avisaremos por correo.',
}

/** RF-CTA-16: pantalla que ocupa el lugar de Mis predios, Mis trámites y Mis recibos mientras la cuenta no se valida. */
export function ValidaTuIdentidad({ estado, tipoPersona }: { estado: string; tipoPersona: string }) {
  return (
    <Contenedor className="flex justify-center py-12">
      <section aria-labelledby="titulo-identidad-primero" className="flex max-w-xl flex-col items-center gap-4 text-center">
        <ShieldAlert aria-hidden className="size-12 text-warning-fg" />
        <h1 id="titulo-identidad-primero" className="font-serif text-h1">Antes valida tu identidad</h1>
        <p className="text-b1">
          Para ver tus predios y recibos e iniciar trámites, primero debes validar tu identidad con tus documentos.
        </p>
        <p className="text-b1 text-muted-foreground">{TEXTOS[estado] ?? SIN_ENVIAR[tipoPersona] ?? SIN_ENVIAR.fisica}</p>
        <Button asChild size="lg">
          <Link to="/identidad">Ir a Mi identidad</Link>
        </Button>
      </section>
    </Contenedor>
  )
}

/**
 * RF-CTA-16: primero se valida la identidad y después se tramita. A una cuenta ciudadana sin validar le muestra
 * {@link ValidaTuIdentidad} en lugar de la pantalla; al personal y a quien ya validó, la pantalla.
 */
export function RequiereIdentidad({ children }: { children: ReactNode }) {
  const mapa = useMatch({ from: '/_mapa', shouldThrow: false })
  const sesion = useQuery(consultaSesion()).data?.data
  const aplica = !!sesion && !esPersonal(sesion.rol)
  const consulta = useQuery({ ...getMiIdentidadQueryOptions(), enabled: aplica, retry: false })
  // Solo se reemplaza la pantalla cuando la API confirma (validado con Zod) que la identidad no está validada. Mientras
  // tanto, o si la consulta falla, la pantalla sigue: quien bloquea de verdad es la API (403).
  const i = MiIdentidad.safeParse(consulta.data?.data)
  if (!aplica || !i.success || i.data.probada) return children
  return <>
    <ValidaTuIdentidad estado={i.data.estado} tipoPersona={i.data.tipo_persona} />
    {mapa && <ControlesAsistencia />}
  </>
}
