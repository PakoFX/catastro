import { Link, linkOptions, type LinkOptions } from '@tanstack/react-router'
import { Search } from 'lucide-react'
import { useId, useMemo, useState } from 'react'

import { preguntas } from '@/components/ayuda/preguntas'
import { Contacto } from '@/components/inicio/Asistente'
import { Button } from '@/components/ui/button'
import { Dialog, DialogClose, DialogContent, DialogDescription, DialogHeader, DialogTitle, DialogTrigger } from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { buscar } from '@/lib/buscador'
import { FICHAS_SERVICIOS, tipoServicio } from '@/lib/fichas-servicios'

/** Algo que se puede encontrar: su título, de qué se trata y a dónde lleva. */
interface Resultado {
  titulo: string
  detalle: string
  texto: string
  enlace: LinkOptions
}

const accion = (titulo: string, detalle: string, extra: string, enlace: Resultado['enlace']): Resultado =>
  ({ titulo, detalle, texto: `${titulo} ${detalle} ${extra}`, enlace })

// En este orden salen los empates: primero los trámites, luego lo que se hace en el portal y al final la Ayuda.
const RESULTADOS: Resultado[] = [
  ...tipoServicio.options.map((tipo) => {
    const f = FICHAS_SERVICIOS[tipo]
    return {
      titulo: f.titulo,
      detalle: f.descripcion,
      texto: [f.titulo, f.descripcion, f.boton, ...f.requisitos, f.resultado].join(' '),
      enlace: linkOptions({ to: '/servicios/$tipo', params: { tipo } }),
    }
  }),
  accion('Pagar el impuesto predial', 'Revisa cuánto debes y paga en línea, por SPEI o en tienda.', 'pago recibo',
    linkOptions({ to: '/recibos', search: {} })),
  accion('Cambio de propietario', 'Si vendiste o compraste un predio, avisa del cambio de dueño.', 'compraventa predio',
    linkOptions({ to: '/mis-predios', search: { accion: 'compra' } })),
  accion('Vincular un predio a tu cuenta', 'Si tu predio ya tiene clave catastral y no aparece en tu cuenta.', 'clave catastral predio',
    linkOptions({ to: '/mis-predios', search: { accion: 'vincular' } })),
  accion('Registrar un predio nuevo', 'Si tu predio todavía no tiene clave catastral.', 'alta predio mapa',
    linkOptions({ to: '/mis-predios', search: { accion: 'alta' } })),
  accion('¿Cómo va mi trámite?', 'Revisa en qué va tu trámite y si falta algo.', 'folio seguimiento tramite',
    linkOptions({ to: '/mis-tramites', search: { pagina: 1 } })),
  accion('Verificar un documento', 'Comprueba con su código QR o su enlace que un documento es auténtico. No necesitas cuenta.', 'qr verificar cedula constancia',
    linkOptions({ to: '/verificar' })),
  accion('Crear mi cuenta', 'Regístrate con tu correo y tu CURP o RFC para hacer trámites en línea.', 'registro cuenta',
    linkOptions({ to: '/registro' })),
  accion('Olvidé mi contraseña', 'Recibe un correo para elegir una contraseña nueva.', 'contrasena acceso sesion',
    linkOptions({ to: '/recuperar' })),
  ...preguntas.map((p) => ({
    titulo: p.pregunta,
    detalle: 'Preguntas frecuentes',
    texto: p.textoBusqueda,
    enlace: linkOptions({ to: '/ayuda', search: { pregunta: p.id } }),
  })),
]

/** #960: la lupa del encabezado. Busca trámites, acciones y la Ayuda, con o sin sesión. */
export function Buscador() {
  const [consulta, setConsulta] = useState('')
  const campo = useId()
  const hallados = useMemo(() => buscar(RESULTADOS, consulta), [consulta])
  const escrito = consulta.trim().length > 1

  return (
    <Dialog onOpenChange={(abierto) => { if (!abierto) setConsulta('') }}>
      <DialogTrigger asChild>
        <Button variant="ghost" size="icon" aria-label="Buscar" className="shrink-0">
          <Search aria-hidden className="size-5" />
        </Button>
      </DialogTrigger>
      <DialogContent className="flex max-h-[85dvh] flex-col sm:max-w-lg">
        <DialogHeader>
          <DialogTitle>Buscar en el portal</DialogTitle>
          <DialogDescription>Escribe lo que necesitas, por ejemplo «cédula», «pagar predial» o «vendí mi casa».</DialogDescription>
        </DialogHeader>
        <label htmlFor={campo} className="sr-only">¿Qué necesitas?</label>
        <Input id={campo} type="search" value={consulta} autoComplete="off" placeholder="¿Qué necesitas?"
          onChange={(e) => setConsulta(e.target.value)} />
        <div className="min-h-0 overflow-y-auto" aria-live="polite">
          {!escrito ? null : hallados.length === 0 ? (
            <div className="flex flex-col gap-2 py-2">
              <p className="font-semibold">No encontramos eso.</p>
              <Contacto />
              <DialogClose asChild>
                <Link to="/ayuda" className="font-semibold text-primary underline">Consultar la Ayuda</Link>
              </DialogClose>
            </div>
          ) : (
            <ul aria-label="Resultados" className="flex flex-col divide-y divide-border">
              {hallados.map((r) => (
                <li key={r.titulo}>
                  <DialogClose asChild>
                    <Link {...r.enlace} className="flex flex-col gap-0.5 rounded-sm p-3 hover:bg-muted focus-visible:outline-2 focus-visible:outline-ring">
                      <span className="font-semibold">{r.titulo}</span>
                      <span className="text-sd text-muted-foreground">{r.detalle}</span>
                    </Link>
                  </DialogClose>
                </li>
              ))}
            </ul>
          )}
        </div>
      </DialogContent>
    </Dialog>
  )
}
