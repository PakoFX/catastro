import { createFileRoute } from '@tanstack/react-router'
import { z } from 'zod'

import { CODIGOS, PaginaError } from '@/components/errores/PaginaError'

export const Route = createFileRoute('/_publico/error/$codigo')({
  params: { parse: (p) => ({ codigo: z.enum(CODIGOS).catch('404').parse(p.codigo) }) },
  head: ({ params }) => ({ meta: [{ title: `Error ${params.codigo} · Catastro Coatzacoalcos` }] }),
  component: () => <PaginaError codigo={Route.useParams().codigo} />,
})
