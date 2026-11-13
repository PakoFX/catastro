import { Outlet, createFileRoute } from '@tanstack/react-router'

import { Marco } from '@/components/marco/Marco'

export const Route = createFileRoute('/_publico')({
  component: () => (
    <Marco>
      <Outlet />
    </Marco>
  ),
})
