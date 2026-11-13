import type { QueryClient } from '@tanstack/react-query'
import { Outlet, createRootRouteWithContext } from '@tanstack/react-router'

import { Marco } from '@/components/marco/Marco'
import { Toaster } from '@/components/ui/sonner'

export const Route = createRootRouteWithContext<{ queryClient: QueryClient }>()({
  component: () => (
    <Marco>
      <Outlet />
      <Toaster position="top-center" />
    </Marco>
  ),
  notFoundComponent: () => <p className="text-b1">No encontramos esta página.</p>,
})
