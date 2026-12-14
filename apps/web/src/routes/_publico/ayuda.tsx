import { createFileRoute } from '@tanstack/react-router'
import {
  Clock,
  CreditCard,
  FileCheck,
  FileText,
  HelpCircle,
  Landmark,
  Lock,
  Mail,
  MapPin,
  Phone,
  QrCode,
  Search,
  Sparkles,
} from 'lucide-react'
import { useEffect, useId, useMemo, useState } from 'react'
import { z } from 'zod'

import escollera from '@/assets/banner-ayuda-escollera.webp'
import { PreguntaFrecuente } from '@/components/ayuda/PreguntaFrecuente'
import { preguntas } from '@/components/ayuda/preguntas'
import { BannerMunicipal } from '@/components/marco/BannerMunicipal'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'

export const Route = createFileRoute('/_publico/ayuda')({
  head: () => ({ meta: [{ title: 'Preguntas Frecuentes · Catastro Coatzacoalcos' }] }),
  validateSearch: z.object({ pregunta: z.string().max(80).optional().catch(undefined) }),
  component: PaginaAyuda,
})


const CATEGORIAS = [
  { id: 'todas', etiqueta: 'Todas las preguntas', icono: Sparkles },
  { id: 'tramites', etiqueta: 'Trámites y Cédulas', icono: FileText },
  { id: 'pagos', etiqueta: 'Pagos y Openpay', icono: CreditCard },
  { id: 'validacion', etiqueta: 'Validación y QR', icono: QrCode },
  { id: 'cuentas', etiqueta: 'Cuentas y Seguridad', icono: Lock },
  { id: 'atencion', etiqueta: 'Oficinas y Horarios', icono: MapPin },
] as const

function PaginaAyuda() {
  const [categoriaSeleccionada, setCategoriaSeleccionada] = useState<string>('todas')
  const [busqueda, setBusqueda] = useState<string>('')
  const inputId = useId()
  const { pregunta } = Route.useSearch()

  useEffect(() => {
    if (!pregunta) return
    const el = document.getElementById('pregunta-' + pregunta)
    if (!el) return
    ;(el as HTMLDetailsElement).open = true
    el.scrollIntoView({ block: 'start' })
  }, [pregunta])

  const preguntasFiltradas = useMemo(() => {
    const q = busqueda.trim().toLowerCase()
    return preguntas.filter((pregunta) =>
      (categoriaSeleccionada === 'todas' || pregunta.categoria === categoriaSeleccionada) &&
      pregunta.textoBusqueda.includes(q),
    )
  }, [categoriaSeleccionada, busqueda])

  return (
    <article className="mx-auto flex max-w-5xl flex-col gap-10 px-4 py-12 sm:px-6">
      <BannerMunicipal foto={escollera} />
      {/* Encabezado */}
      <header className="flex flex-col gap-4 border-b border-border pb-8">
        <div className="flex flex-wrap items-center gap-2 text-sd font-medium text-muted-foreground">
          <span className="inline-flex items-center gap-1.5 rounded-full bg-secondary px-3 py-0.5 text-secondary-foreground">
            <Landmark aria-hidden className="size-3.5" />
            H. Ayuntamiento de Coatzacoalcos
          </span>
          <span aria-hidden className="hidden text-border sm:inline">•</span>
          <span>Centro de Ayuda al Contribuyente</span>
        </div>

        <h1 className="font-serif text-h1 font-normal tracking-tight text-foreground">
          Preguntas Frecuentes
        </h1>

        <p className="max-w-3xl text-b1 text-muted-foreground">
          Escribe una palabra, como «cédula», o elige un tema. Abre una pregunta para leer la respuesta.
        </p>

        {/* Buscador en Vivo */}
        <div className="relative mt-2 w-full">
          <label htmlFor={inputId} className="sr-only">
            Buscar preguntas frecuentes
          </label>
          <Search aria-hidden className="pointer-events-none absolute left-3.5 top-1/2 -translate-y-1/2 size-4 text-muted-foreground" />
          <Input
            id={inputId}
            type="search"
            value={busqueda}
            onChange={(e) => setBusqueda(e.target.value)}
            placeholder="Buscar por palabra clave (ej. predial, Openpay, cédula, vigencia, notario)..."
            className="pl-10"
          />
        </div>

        {/* Filtros por Categoría */}
        <div role="group" aria-label="Categorías de preguntas" className="grid grid-cols-2 gap-2 pt-2 sm:grid-cols-3 lg:grid-cols-6">
          {CATEGORIAS.map((cat) => {
            const Icono = cat.icono
            const activa = categoriaSeleccionada === cat.id
            return (
              <Button
                key={cat.id}
                type="button"
                variant={activa ? 'default' : 'outline'}
                aria-pressed={activa}
                onClick={() => setCategoriaSeleccionada(cat.id)}
                className={`inline-flex min-h-11 min-w-0 items-center justify-center gap-1.5 rounded-lg border px-2 py-1.5 text-center text-sd leading-tight font-medium transition-colors ${
                  activa
                    ? 'border-primary bg-primary text-primary-foreground shadow-sm'
                    : 'border-border bg-card text-muted-foreground hover:bg-muted hover:text-foreground'
                }`}
              >
                <Icono aria-hidden className="size-3.5 shrink-0" />
                {cat.etiqueta}
              </Button>
            )
          })}
        </div>
      </header>

      {/* Listado de Preguntas */}
      <section className="flex flex-col gap-4">
        {preguntasFiltradas.length === 0 ? (
          <div className="flex flex-col items-center justify-center gap-3 rounded-lg border border-dashed border-border p-12 text-center">
            <HelpCircle aria-hidden className="size-10 text-muted-foreground" />
            <h2 className="text-sh1 font-semibold text-foreground">No encontramos preguntas con ese término</h2>
            <p className="max-w-md text-sd text-muted-foreground">
              Intenta con otra palabra clave o revisa los filtros de categorías. También puedes comunicarte directamente con la Dirección de Catastro.
            </p>
            <Button
              type="button"
              variant="secondary"
              onClick={() => {
                setBusqueda('')
                setCategoriaSeleccionada('todas')
              }}
              className="mt-2 rounded-md bg-secondary px-4 py-2 text-sd font-medium text-secondary-foreground transition-colors hover:bg-secondary/80"
            >
              Restablecer filtros
            </Button>
          </div>
        ) : (
          <div className="flex flex-col gap-3">
            {preguntasFiltradas.map((item) => (
              <PreguntaFrecuente key={item.id} id={item.id} pregunta={item.pregunta} categoria={item.categoria}>
                {item.respuesta}
              </PreguntaFrecuente>
            ))}
          </div>
        )}
      </section>

      {/* Bloque de Contacto Directo */}
      <section aria-labelledby="ayuda-contacto" className="mt-6 rounded-lg border-2 border-progress bg-progress/5 p-6 sm:p-8">
        <div className="flex flex-col gap-4 md:flex-row md:items-start md:justify-between">
          <div className="space-y-1">
            <h2 id="ayuda-contacto" className="text-sh1 font-bold">¿Aún tienes dudas sobre tu trámite?</h2>
            <p className="text-sd text-muted-foreground">
              El personal de la Dirección de Catastro Municipal y de la Tesorería te atiende con gusto.
            </p>
          </div>
          <div className="grid gap-3 md:shrink-0">
            <Button asChild className="w-full px-3 text-sd has-[>svg]:px-3">
              <a href="mailto:catastro@pakofx.online"><Mail aria-hidden /> Enviar Correo</a>
            </Button>
            <Button asChild variant="ghost" className="w-full whitespace-normal border border-border bg-card px-3 text-center text-sd text-card-foreground shadow-sm has-[>svg]:px-3">
              <a href="tel:9210000000"><Phone aria-hidden className="text-primary" /> 921 000 0000 ext. 1200</a>
            </Button>
          </div>
        </div>

        <div className="mt-6 grid gap-4 border-t border-progress/35 pt-6 text-sd text-muted-foreground sm:grid-cols-3">
          <div className="flex items-start gap-2.5">
            <MapPin aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            <span>Palacio Municipal, Planta Baja. Av. Ignacio Zaragoza 404, Centro.</span>
          </div>
          <div className="flex items-start gap-2.5">
            <Clock aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            <span>Lunes a viernes de 8:00 a 15:00 horas (días hábiles).</span>
          </div>
          <div className="flex items-start gap-2.5">
            <FileCheck aria-hidden className="mt-0.5 size-4 shrink-0 text-primary" />
            <span>Atención a contribuyentes y notarías públicas.</span>
          </div>
        </div>
      </section>
    </article>
  )
}
