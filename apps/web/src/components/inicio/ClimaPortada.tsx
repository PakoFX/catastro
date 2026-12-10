import { useQuery } from '@tanstack/react-query'
import { Cloud, CloudDrizzle, CloudFog, CloudLightning, CloudMoon, CloudRain, CloudSun, Moon, Snowflake, Sun, Thermometer } from 'lucide-react'
import { z } from 'zod'

import { cn } from '@/lib/utils'

const url = 'https://api.open-meteo.com/v1/forecast?latitude=18.1447&longitude=-94.4706&current=temperature_2m,weather_code,is_day'
const respuesta = z.object({
  current: z.object({ temperature_2m: z.number(), weather_code: z.number().int(), is_day: z.union([z.literal(0), z.literal(1)]) }),
})
const intervalo = 15 * 60 * 1000

function condicion(codigo: number, dia: boolean) {
  if (codigo === 0) return { Icono: dia ? Sun : Moon, texto: 'Despejado' }
  if (codigo === 1 || codigo === 2) return { Icono: dia ? CloudSun : CloudMoon, texto: 'Nubes dispersas' }
  if (codigo === 3) return { Icono: Cloud, texto: 'Nublado' }
  if ([45, 48].includes(codigo)) return { Icono: CloudFog, texto: 'Niebla' }
  if ([51, 53, 55, 56, 57].includes(codigo)) return { Icono: CloudDrizzle, texto: 'Llovizna' }
  if ([61, 63, 65, 66, 67, 80, 81, 82].includes(codigo)) return { Icono: CloudRain, texto: 'Lluvia' }
  if ([71, 73, 75, 77, 85, 86].includes(codigo)) return { Icono: Snowflake, texto: 'Nieve' }
  if ([95, 96, 99].includes(codigo)) return { Icono: CloudLightning, texto: 'Tormenta' }
  return { Icono: Thermometer, texto: 'Clima actual' }
}

export function ClimaPortada({ variante = 'barra' }: { variante?: 'barra' | 'ficha' }) {
  const { data, isError } = useQuery({
    queryKey: ['clima', 'coatzacoalcos'],
    queryFn: async ({ signal }) => {
      const resultado = await fetch(url, { signal })
      if (!resultado.ok) throw new Error('Clima no disponible')
      return respuesta.parse(await resultado.json()).current
    },
    staleTime: intervalo,
    refetchInterval: intervalo,
    retry: false,
  })
  const { Icono, texto } = data
    ? condicion(data.weather_code, data.is_day === 1)
    : { Icono: Thermometer, texto: isError ? 'Clima no disponible' : 'Consultando clima' }
  const ficha = variante === 'ficha'

  return (
    <div className={cn('flex min-h-8 items-center gap-2', ficha
      ? 'justify-center text-left'
      : 'shrink-0 justify-end border-l border-white/25 pl-3 text-right sm:gap-3 sm:pl-5')}>
      <Icono aria-hidden className="size-5 shrink-0 text-progress sm:size-6" />
      <div className="text-xs leading-snug sm:text-sm">
        <p>{data && <><strong className={cn('tabular-nums', ficha ? 'block text-sm' : 'text-sm sm:text-base')}>{Math.round(data.temperature_2m)} °C</strong>{!ficha && ' · '}</>}{texto}</p>
        <a href="https://open-meteo.com/" className="text-xs text-white/80 underline underline-offset-2">Open-Meteo</a>
      </div>
    </div>
  )
}
