import { Link } from '@tanstack/react-router'
import { ArrowRight } from 'lucide-react'
import type { ReactNode } from 'react'

import { Button } from '@/components/ui/button'
import { servicioDelPredio, type TipoServicio } from '@/lib/fichas-servicios'
import { cn } from '@/lib/utils'

/**
 * El botón que abre un trámite, el mismo en la ficha del servicio y en su tarjeta del inicio (#1073). Alta y cambio de
 * propietario abren su formulario en Mis predios; el predial, Mis recibos; los demás, los trámites del predio, donde se
 * elige el predio (y se avisa si tiene un movimiento en curso, #1072). Sin sesión, esas pantallas piden entrar.
 */
export function IniciarServicio({ tipo, children, className }: { tipo: TipoServicio; children: ReactNode; className?: string }) {
  const accion = tipo === 'alta' ? 'alta' : tipo === 'cambio_propietario' ? 'compra' : undefined
  const delPredio = servicioDelPredio.safeParse(tipo)
  return (
    <Button asChild className={cn('h-auto min-h-12 whitespace-normal', className)}>
      {accion ? (
        <Link to="/mis-predios" search={{ accion }}>{children} <ArrowRight aria-hidden /></Link>
      ) : tipo === 'predial' ? (
        <Link to="/recibos" search={{}}>{children} <ArrowRight aria-hidden /></Link>
      ) : delPredio.success ? (
        <Link to="/mis-predios/tramites" search={{ tipo: delPredio.data }}>{children} <ArrowRight aria-hidden /></Link>
      ) : null}
    </Button>
  )
}
