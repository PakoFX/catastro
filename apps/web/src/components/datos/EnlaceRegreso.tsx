import { ArrowLeft } from 'lucide-react'
import type { ComponentProps, ReactNode } from 'react'
import { createLink } from '@tanstack/react-router'

import { cn } from '@/lib/utils'

export const EnlaceRegreso = createLink(function Enlace({
  children,
  className,
  ...props
}: ComponentProps<'a'> & { children?: ReactNode }) {
  return (
    <a {...props} className={cn('inline-flex w-fit items-center gap-1 text-sd font-semibold text-primary hover:underline', className)}>
      <ArrowLeft className="size-4" aria-hidden />
      {children}
    </a>
  )
})
