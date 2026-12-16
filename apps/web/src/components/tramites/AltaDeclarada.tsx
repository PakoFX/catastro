import { Panel } from '@/components/datos/Panel'
import type { AltaDeclaradaOutput } from '@/lib/api/modelos'
import { formatoSuperficie } from '@/lib/formato'
import { etiquetaTerreno } from '@/lib/terreno'

/**
 * #774 (RF-MOV-01): lo que se declaró al pedir el alta. Solo orienta: el trazo, la superficie y el uso oficiales los
 * fijan el Gestor en la visita y el Director al autorizar.
 */
export function AltaDeclarada({ alta, audiencia }: { alta: AltaDeclaradaOutput; audiencia: 'solicitante' | 'personal' }) {
  const domicilio = alta.domicilio ?? alta.calle
  const renglones: [string, string][] = [
    ['Colonia', alta.colonia ?? (alta.con_punto ? 'Por definir: el punto no cae en ninguna colonia del mapa' : '—')],
    ['Calle y número', domicilio ?? '—'],
    ...(alta.calle && domicilio !== alta.calle ? ([['Calle elegida en el mapa', alta.calle]] as [string, string][]) : []),
    ...(alta.entre_calles.length ? ([['Entre', alta.entre_calles.join(' y ')]] as [string, string][]) : []),
    ['Tipo de predio', alta.tipo_predio === 'rural' ? 'Rural' : alta.tipo_predio === 'urbano' ? 'Urbano' : '—'],
    ['Superficie según escritura', alta.superficie_m2 ? formatoSuperficie(alta.superficie_m2) : 'Sin declarar: se mide en la visita'],
    ['En el terreno hay', etiquetaTerreno(alta.terreno) ?? '—'],
    ['Ubicación en el mapa', alta.con_punto ? 'Marcada' : 'Sin marcar'],
  ]
  return (
    <Panel titulo={audiencia === 'solicitante' ? 'Lo que declaraste' : 'Lo que declaró el solicitante'}>
      <dl className="grid gap-2 text-sd">
        {renglones.map(([etiqueta, valor]) => (
          <div key={etiqueta}>
            <dt className="text-muted-foreground">{etiqueta}</dt>
            <dd className="font-semibold break-words">{valor}</dd>
          </div>
        ))}
      </dl>
      <p className="text-xs text-muted-foreground">
        {audiencia === 'solicitante'
          ? 'La superficie y lo construido oficiales los mide el personal de Catastro en la visita.'
          : 'Es lo que escribió al pedirlo: se verifica en la visita.'}
      </p>
    </Panel>
  )
}
