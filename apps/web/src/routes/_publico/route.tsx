import { Outlet, createFileRoute } from '@tanstack/react-router'

import { Marco } from '@/components/marco/Marco'
import { exigirIdentidadEntregada } from '@/lib/identidad-guardia'

export const Route = createFileRoute('/_publico')({
  // #958: sin entregar la INE, lo demás del portal regresa a «Mi identidad».
  beforeLoad: ({ context, location }) => exigirIdentidadEntregada(context.queryClient, location.pathname),
  component: () => (
    <Marco>
      <Outlet />
    </Marco>
  ),
})
