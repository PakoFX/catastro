import type { QueryClient } from '@tanstack/react-query'
import { HeadContent, Outlet, createRootRouteWithContext } from '@tanstack/react-router'

import { type Codigo, CODIGOS, PaginaError } from '@/components/errores/PaginaError'
import { Marco } from '@/components/marco/Marco'
import { Toaster } from '@/components/ui/sonner'
import { interpretarError } from '@/lib/api/cliente'

export const Route = createRootRouteWithContext<{ queryClient: QueryClient }>()({
  head: () => ({ meta: [{ title: 'Catastro Municipal de Coatzacoalcos' }] }),
  component: () => (
    <>
      <HeadContent />
      <Outlet />
      <Toaster position="top-center" />
    </>
  ),
  notFoundComponent: () => (
    <Marco>
      <PaginaError codigo="404" />
    </Marco>
  ),
  // Error no atrapado de un loader o componente: 4xx conocido o 500.
  errorComponent: ({ error }) => {
    const status = String(interpretarError(error).status)
    const codigo: Codigo = (CODIGOS as readonly string[]).includes(status) ? (status as Codigo) : '500'
    return (
      <Marco>
        <PaginaError codigo={codigo} />
      </Marco>
    )
  },
})
