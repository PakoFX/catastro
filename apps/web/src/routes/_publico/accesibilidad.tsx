import { createFileRoute } from '@tanstack/react-router'
import type { ReactNode } from 'react'

export const Route = createFileRoute('/_publico/accesibilidad')({
  head: () => ({ meta: [{ title: 'Accesibilidad · Catastro Coatzacoalcos' }] }),
  component: Accesibilidad,
})

function Accesibilidad() {
  return (
    <article className="mx-auto flex max-w-3xl flex-col gap-8 px-4 py-12 sm:px-6">
      <header className="flex flex-col gap-2">
        <h1 className="font-serif text-h1 font-normal">Declaración de accesibilidad</h1>
        <p className="text-muted-foreground">
          Este sitio busca cumplir el nivel AA de las Pautas de Accesibilidad para el Contenido Web (WCAG 2.1), referencia
          de la Ley General para la Inclusión de las Personas con Discapacidad y del artículo 199 de la Ley Federal de
          Telecomunicaciones y Radiodifusión.
        </p>
      </header>
      <Seccion titulo="Qué puedes hacer en este sitio">
        <ul className="flex list-disc flex-col gap-2 pl-6">
          <li>Agrandar el texto hasta 125 % desde la barra superior, o hasta 200 % con el zoom del navegador, sin perder contenido.</li>
          <li>Cambiar a tema oscuro; ambos temas cumplen un contraste mínimo de 4.5:1.</li>
          <li>Navegar todo con teclado: el foco siempre es visible y el enlace «Saltar al contenido» es lo primero.</li>
          <li>Usar lector de pantalla: cada campo tiene etiqueta y los errores se anuncian junto al campo.</li>
          <li>Llenar formularios sin que la página se mueva al aparecer un error.</li>
          <li>Desactivar animaciones: respetamos la preferencia de movimiento reducido de tu sistema.</li>
        </ul>
      </Seccion>
      <Seccion titulo="Limitaciones conocidas">
        <ul className="flex list-disc flex-col gap-2 pl-6">
          <li>El mapa de predios es visual; toda la información de un predio también está en su ficha en texto.</li>
          <li>Los documentos PDF firmados incluyen texto seleccionable, pero aún no tienen etiquetas de estructura.</li>
        </ul>
      </Seccion>
      <Seccion titulo="¿Encontraste una barrera?">
        <p>
          Escríbenos a <a href="mailto:catastro@pakofx.online" className="font-semibold text-primary underline">catastro@pakofx.online</a>{' '}
          o llama al 921 000 0000, ext. 1200. También te atendemos en ventanilla, en el Palacio Municipal.
        </p>
      </Seccion>
      <p className="text-sd text-muted-foreground">Última revisión: noviembre de 2026.</p>
    </article>
  )
}

function Seccion({ titulo, children }: { titulo: string; children: ReactNode }) {
  return (
    <section className="flex flex-col gap-3">
      <h2 className="text-sh0">{titulo}</h2>
      {children}
    </section>
  )
}
