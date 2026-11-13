import { Link } from '@tanstack/react-router'
import { FileQuestion, Lock, LogIn, ServerCrash, TriangleAlert, type LucideIcon } from 'lucide-react'

import { Button } from '@/components/ui/button'

export const CODIGOS = ['400', '401', '403', '404', '500'] as const
export type Codigo = (typeof CODIGOS)[number]

const TEXTOS: Record<Codigo, { icono: LucideIcon; titulo: string; texto: string }> = {
  '400': {
    icono: TriangleAlert,
    titulo: 'No pudimos entender la solicitud',
    texto: 'El enlace o los datos que enviaste no tienen el formato esperado. Revísalos e intenta de nuevo.',
  },
  '401': {
    icono: LogIn,
    titulo: 'Inicia sesión para continuar',
    texto: 'Tu sesión terminó o todavía no has entrado. Por seguridad cerramos la sesión tras 30 minutos sin actividad.',
  },
  '403': {
    icono: Lock,
    titulo: 'No tienes permiso para ver esta sección',
    texto: 'Tu cuenta no tiene acceso a esta información. Si crees que es un error, acude a la Dirección de Catastro.',
  },
  '404': {
    icono: FileQuestion,
    titulo: 'No encontramos esta página',
    texto: 'Puede que el enlace esté mal escrito o que la página ya no exista.',
  },
  '500': {
    icono: ServerCrash,
    titulo: 'Algo salió mal de nuestro lado',
    texto: 'No es tu culpa. Lo que capturaste no se perdió en el servidor; intenta de nuevo en unos minutos.',
  },
}

/** Página de error completa. `folio` es el request ID para que soporte lo encuentre en la bitácora. */
export function PaginaError({ codigo, folio }: { codigo: Codigo; folio?: string }) {
  const { icono: Icono, titulo, texto } = TEXTOS[codigo]
  return (
    <section className="mx-auto flex max-w-2xl flex-col items-center gap-6 px-4 py-20 text-center" aria-labelledby="error-titulo">
      <div className="flex size-20 items-center justify-center rounded-full bg-secondary text-primary">
        <Icono className="size-10" aria-hidden />
      </div>
      <p className="font-mono text-sh1 text-muted-foreground">Error {codigo}</p>
      <h1 id="error-titulo" className="font-serif text-h1 font-normal">
        {titulo}
      </h1>
      <p className="max-w-xl text-b1 text-muted-foreground">{texto}</p>
      {folio && (
        <p className="text-sd text-muted-foreground">
          Folio de la incidencia: <span className="font-mono">{folio}</span>
        </p>
      )}
      <div className="flex flex-wrap justify-center gap-3">
        {codigo === '401' ? (
          <Button asChild>
            <Link to="/ingreso">Iniciar sesión</Link>
          </Button>
        ) : (
          <Button asChild>
            <Link to="/">Ir al inicio</Link>
          </Button>
        )}
        {codigo === '500' && (
          <Button variant="outline" onClick={() => window.location.reload()}>
            Intentar de nuevo
          </Button>
        )}
      </div>
    </section>
  )
}
