import logotipo from '@/assets/banner-tramites-logotipo.webp'

export function BannerMunicipal({ foto }: { foto: string }) {
  return (
    <div className="relative isolate grid min-h-40 place-items-center overflow-hidden rounded-2xl bg-brand-wine p-5 sm:min-h-52 sm:p-8 lg:min-h-64 dark:bg-card">
      <img src={foto} alt="" className="absolute inset-0 -z-20 size-full object-cover object-[center_57%]" />
      <div className="absolute inset-0 -z-10 bg-black/35" aria-hidden />
      <img
        src={logotipo}
        alt="Gobierno de la Ciudad de Coatzacoalcos 2026–2029"
        className="h-auto w-full max-w-4xl"
        width={4082}
        height={896}
      />
    </div>
  )
}
