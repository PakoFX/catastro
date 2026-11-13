import { createFileRoute } from '@tanstack/react-router'

export const Route = createFileRoute('/')({
  component: Inicio,
})

function Inicio() {
  return (
    <>
      <h1 className="font-serif text-h1 text-primary">Catastro Municipal</h1>
      <p className="mt-2 text-b1 text-muted-foreground">Esqueleto de la aplicación web.</p>
    </>
  )
}
