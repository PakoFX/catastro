import { CircleCheck, CircleAlert, Mail, Phone, type LucideIcon } from 'lucide-react'
import type { ReactNode } from 'react'

import { CambiarCelular, CambiarCorreo } from '@/components/acceso/CambiarContacto'
import { Chip } from '@/components/datos/Chip'
import type { DatosCuenta as Datos } from '@/lib/api/modelos/datosCuenta.zod'

/** +529212342418 → +52 9212342418. */
function celular(c: string) {
  return c.replace(/^\+52/, '+52 ')
}

function Dato({ etiqueta, children }: { etiqueta: string; children: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-col gap-1 border-border py-2 sm:border-l sm:px-5 sm:first:border-l-0 sm:first:pl-0">
      <dt className="font-semibold">{etiqueta}</dt>
      <dd className="break-all text-muted-foreground">{children ?? 'Sin registrar'}</dd>
    </div>
  )
}

function Verificado({ si }: { si: boolean }) {
  const Icono = si ? CircleCheck : CircleAlert
  return (
    <Chip tono={si ? 'exito' : 'aviso'} tamano="chico" className="gap-1 border-transparent">
      <Icono className="size-4" aria-hidden />
      {si ? 'Verificado' : 'Sin verificar'}
    </Chip>
  )
}

function Contacto({ icono: Icono, etiqueta, valor, verificado, children }: { icono: LucideIcon; etiqueta: string; valor: string; verificado?: boolean; children: ReactNode }) {
  return (
    <div className="flex min-w-0 flex-col gap-4 border-border py-2 sm:border-l sm:px-5 sm:first:border-l-0 sm:first:pl-0">
      <div className="flex items-center justify-between gap-3">
        <Icono className="size-6" aria-hidden />
        {verificado !== undefined && <Verificado si={verificado} />}
      </div>
      <dl className="flex flex-col gap-1">
        <dt className="text-muted-foreground">{etiqueta}</dt>
        <dd className="break-all font-semibold">{valor}</dd>
      </dl>
      {children}
    </div>
  )
}

/** #919: los datos de la cuenta en «Mi identidad»: quién es y cómo se le contacta. */
export function DatosCuenta({ datos, moral }: { datos: Datos; moral: boolean }) {
  return (
    <>
      <section aria-labelledby="datos-cuenta" className="flex flex-col gap-4 rounded-2xl border bg-card p-5 shadow-sm">
        <h2 id="datos-cuenta" className="text-sh1">{datos.nombre}</h2>
        <dl className="grid grid-cols-1 sm:flex sm:flex-wrap">
          <Dato etiqueta={moral ? 'CURP del representante' : 'CURP'}>{datos.curp}</Dato>
          <Dato etiqueta="RFC">{datos.rfc}</Dato>
          {moral && <Dato etiqueta="Representante legal">{datos.representante}</Dato>}
        </dl>
      </section>
      <section aria-labelledby="contacto-cuenta" className="flex flex-col gap-4 rounded-2xl border bg-card p-5 shadow-sm">
        <h2 id="contacto-cuenta" className="text-sh1">Número de celular y correo electrónico</h2>
        <p>Con este correo entras y recibes tus avisos. Si lo cambias, te pediremos confirmar el nuevo.</p>
        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 sm:gap-0">
          <Contacto icono={Phone} etiqueta="Número de celular" valor={celular(datos.celular)}>
            <CambiarCelular />
          </Contacto>
          <Contacto icono={Mail} etiqueta="Correo electrónico" valor={datos.correo} verificado={datos.correo_verificado}>
            <CambiarCorreo />
          </Contacto>
        </div>
        <p role="status" className="min-h-6 wrap-anywhere text-muted-foreground">
          {datos.correo_pendiente && <>Pendiente de confirmar: {datos.correo_pendiente}</>}
        </p>
      </section>
    </>
  )
}
