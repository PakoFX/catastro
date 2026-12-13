import { useQueryClient } from '@tanstack/react-query'
import { useNavigate } from '@tanstack/react-router'
import { useState } from 'react'
import { toast } from 'sonner'

import { Button } from '@/components/ui/button'
import { Label } from '@/components/ui/label'
import { Textarea } from '@/components/ui/textarea'
import { textoError } from '@/lib/api/cliente'
import { getConsultasQueryKey, useAbrirConsulta } from '@/lib/api/endpoints/tramites/tramites'

import { AVISO_ESPERA, AvisoDatos, TEXTO_MAXIMO } from './Conversacion'

/** #923, #956: el ciudadano escribe su duda sobre un trámite en revisión; la atiende su Gestor. */
export function NuevaConsulta({ folio }: { folio: string }) {
  const queryClient = useQueryClient()
  const navegar = useNavigate()
  const abrir = useAbrirConsulta()
  const [texto, setTexto] = useState('')
  const id = `duda-${folio}`

  function enviar() {
    const t = texto.trim()
    if (t.length < 2) return void toast.error('Escribe tu duda')
    void abrir.mutateAsync({ data: { folio, texto: t } }).then(async (r) => {
      await queryClient.invalidateQueries({ queryKey: getConsultasQueryKey() })
      toast.success('Enviamos tu duda a un Gestor')
      await navegar({ to: '/mis-consultas/$id', params: { id: r.data.id } })
    }, (e: unknown) => toast.error(textoError(e)))
  }

  return (
    <form className="flex flex-col gap-3" onSubmit={(e) => { e.preventDefault(); enviar() }}>
      <AvisoDatos />
      <div className="grid gap-1.5">
        <Label htmlFor={id}>Tu duda</Label>
        <Textarea id={id} value={texto} maxLength={TEXTO_MAXIMO} rows={4} onChange={(e) => setTexto(e.target.value)} />
        <span className="text-xs text-muted-foreground">{texto.length} de {TEXTO_MAXIMO} caracteres</span>
      </div>
      <p className="text-sd text-muted-foreground">{AVISO_ESPERA}</p>
      <Button type="submit" className="self-start" disabled={abrir.isPending}>Enviar mi duda</Button>
    </form>
  )
}
