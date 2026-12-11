import { useQuery, useQueryClient } from '@tanstack/react-query'

import { Chip } from '@/components/datos/Chip'
import { getConsultasIneQueryKey, getConsultasIneQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { formatoFecha } from '@/lib/formato'
import { RESULTADOS_INE, textoCotejo } from '@/lib/ine'
import { cn } from '@/lib/utils'

import { DialogoConsultaIne } from './DialogoConsultaIne'

/**
 * RF-DOC-03: vigencia de la INE del expediente y si es de la persona de la cuenta. Solo informa: el documento lo aprueba o rechaza el Gestor.
 * `consulta` = quien mira puede preguntar ahora; si no, solo ve el último resultado.
 */
export function ConsultaIne({ folio, documento, consulta }: { folio: string; documento: { id: number; mime: string }; consulta: boolean }) {
  const queryClient = useQueryClient()
  const consultas = useQuery(getConsultasIneQueryOptions(folio))
  const datos = consultas.data?.data
  const ultima = datos?.consultas.find((c) => c.documento_id === documento.id)
  const resultado = ultima && (RESULTADOS_INE[ultima.resultado] ?? { etiqueta: ultima.resultado, tono: 'neutro' as const })
  // #685: ya revisada (nadie puede consultar) y sin consulta previa, «Sin consultar…» no dice nada útil.
  if (!consulta && datos && !ultima) return null

  return (
    <div className="flex basis-full flex-wrap items-center gap-x-3 gap-y-2 rounded-md bg-muted p-3" role="group" aria-label="Comprobación de la INE">
      <div className="min-w-48 flex-1 text-sd">
        <p className="flex min-h-6 flex-wrap items-center gap-2 font-semibold">
          Vigencia
          <Chip tono={resultado?.tono ?? 'neutro'} tamano="chico">
            {resultado?.etiqueta ?? 'Sin consultar'}
          </Chip>
        </p>
        <p className={cn('min-h-10', ultima && !(ultima.coincide_curp && ultima.coincide_nombre) && 'font-semibold text-destructive')}>
          {ultima ? textoCotejo(ultima) : 'Falta comparar la CURP y el nombre con la cuenta.'}
        </p>
        <p className="min-h-10 text-muted-foreground" role="status">
          {consultas.isError
            ? 'No se pudo cargar la consulta.'
            : ultima
              ? `${ultima.simulada ? 'Vigencia de prueba (simulador)' : 'Consultada'} · ${ultima.consulto} · ${formatoFecha(ultima.consultado_en)}`
              : 'El resultado solo informa; tú decides si se aprueba.'}
        </p>
      </div>
      {consulta && (
        <DialogoConsultaIne
          folio={folio}
          documento={documento}
          simulado={datos?.simulado ?? false}
          disabled={!datos}
          onConsultada={() => queryClient.invalidateQueries({ queryKey: getConsultasIneQueryKey(folio) })}
        />
      )}
    </div>
  )
}
