import logotipo from '@/assets/banner-tramites-logotipo.webp'
import { cn } from '@/lib/utils'

export function BannerMunicipal({ foto, compacto }: { foto: string; compacto?: boolean }) {
  return (
    <div className={cn(
      'relative isolate grid place-items-center overflow-hidden rounded-2xl bg-brand-wine dark:bg-card',
      compacto ? 'min-h-28 p-4 sm:min-h-36' : 'min-h-40 p-5 sm:min-h-52 sm:p-8 lg:min-h-64',
    )}>
      <img src={foto} alt="" className="absolute inset-0 -z-20 size-full object-cover object-[center_57%]" />
      <div className="absolute inset-0 -z-10 bg-black/35" aria-hidden />
      <img
        src={logotipo}
        alt="Gobierno de la Ciudad de Coatzacoalcos 2026–2029"
        className={cn('h-auto w-full', compacto ? 'max-w-md' : 'max-w-4xl')}
        width={4082}
        height={896}
      />
    </div>
  )
}
