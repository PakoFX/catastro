/** Enlace oculto que aparece con el teclado para brincar el encabezado. */
export function SaltarAlContenido() {
  return (
    <a
      href="#contenido"
      className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:rounded-sm focus:bg-background focus:px-4 focus:py-2 focus:text-primary"
    >
      Saltar al contenido
    </a>
  )
}
