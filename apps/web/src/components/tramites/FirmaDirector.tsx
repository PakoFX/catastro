import { PenLine, Undo2 } from 'lucide-react'
import { useState } from 'react'
import { toast } from 'sonner'

import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Panel } from '@/components/datos/Panel'
import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from '@/components/ui/select'
import { useFirmar, useRegresar } from '@/lib/api/endpoints/tramites/tramites'
import type { DetalleTramiteOutput } from '@/lib/api/modelos'
import { TIPOS_TRAMITE } from '@/lib/tramites'

/** Paso «Firma del Director» (prototipo Revisión): firmar y emitir, o regresar con motivo (BPMN D2: la cédula, al Gestor). */
export function FirmaDirector({ tramite: t, onCambio }: { tramite: DetalleTramiteOutput; onCambio: (d: DetalleTramiteOutput) => Promise<void> }) {
  const firmar = useFirmar()
  const regresar = useRegresar()
  const documento = (TIPOS_TRAMITE[t.tipo] ?? 'el documento').toLowerCase()
  const cedula = t.tipo === 'cedula'
  const devolver = cedula ? 'Devolver al Gestor' : 'Regresar'
  // RF-CAS-04 (#234): la constancia regresa diciendo qué documento aprobado vuelve a subir el solicitante.
  // Selector temporal con los componentes que ya existen; Kat decide el diseño final.
  const [requisito, setRequisito] = useState<string>()
  const aprobados = t.requisitos.filter((r) => r.documento?.estado === 'aprobado_manual' || r.documento?.estado === 'aprobado_automatico')

  return (
    <Panel titulo="Firma del Director">
      <p className="text-sd text-muted-foreground">Pagado y con expediente aprobado. Al firmar se emite la {documento} con tu llave.</p>
      <DialogoMotivo
        disparador={
          <Button>
            <PenLine aria-hidden /> Firmar y emitir
          </Button>
        }
        titulo={`Firmar ${t.folio}`}
        descripcion={`Se emite la ${documento} con tu firma electrónica; no se puede deshacer, solo sustituir con una nueva.`}
        confirmar="Firmar y emitir"
        variante="default"
        accion={async () => {
          const r = await firmar.mutateAsync({ folio: t.folio })
          await onCambio(r.data)
          toast.success(`${t.folio} firmado; el documento se está generando`)
        }}
      />
      {!cedula && (
        <div className="grid gap-1.5">
          <Label htmlFor="requisito-regresar">Documento que debe corregir el solicitante</Label>
          <Select value={requisito ?? ''} onValueChange={setRequisito}>
            <SelectTrigger id="requisito-regresar" className="w-full">
              <SelectValue placeholder="Elige uno para poder regresar" />
            </SelectTrigger>
            <SelectContent>
              {aprobados.map((r) => (
                <SelectItem key={r.clave} value={r.clave}>
                  {r.nombre}
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
        </div>
      )}
      <DialogoMotivo
        disparador={
          <Button variant="outline" disabled={!cedula && !requisito}>
            <Undo2 aria-hidden /> {cedula ? devolver : 'Regresar con observaciones'}
          </Button>
        }
        titulo={cedula ? `${devolver} · ${t.folio}` : `Regresar ${t.folio}`}
        descripcion={
          cedula
            ? 'La cédula vuelve al Gestor para corregir la captura; verá el motivo.'
            : `El trámite vuelve a observaciones; el ciudadano verá el motivo y volverá a subir: ${aprobados.find((r) => r.clave === requisito)?.nombre ?? 'el documento elegido'}.`
        }
        confirmar={devolver}
        minimo={10}
        accion={async (motivo) => {
          const r = await regresar.mutateAsync({ folio: t.folio, data: { motivo, requisito: cedula ? undefined : requisito } })
          await onCambio(r.data)
          setRequisito(undefined)
          toast.success(cedula ? `${t.folio} devuelto al Gestor` : `${t.folio} regresado a observaciones`)
        }}
      />
    </Panel>
  )
}
