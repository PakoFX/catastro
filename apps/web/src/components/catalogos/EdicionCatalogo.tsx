import { useQuery } from '@tanstack/react-query'
import { Pencil, Plus, Trash2 } from 'lucide-react'
import { toast } from 'sonner'

import { DialogoDiaInhabil } from '@/components/catalogos/DialogoDiaInhabil'
import { DialogoPeriodoInhabil } from '@/components/catalogos/DialogoPeriodoInhabil'
import { DialogoRequisito } from '@/components/catalogos/DialogoRequisito'
import { DialogoTipoDocumento, type FilaTipoDocumento } from '@/components/catalogos/DialogoTipoDocumento'
import { DialogoMotivo } from '@/components/datos/DialogoMotivo'
import { Button } from '@/components/ui/button'
import { getVerCatalogoQueryOptions, useQuitarDia, useQuitarRequisito } from '@/lib/api/endpoints/administracion/administracion'

/** Catálogos que el administrador edita desde aquí; las tarifas tienen su pantalla. */
export const EDITABLES = ['dia_inhabil', 'tipo_documento', 'requisito_tramite']

type Fila = Record<string, string | null | undefined>

const hoy = () => new Date().toLocaleDateString('en-CA', { timeZone: 'America/Mexico_City' })

/** Documentos para elegir y para mostrar la clave en vez del id. */
export function useDocumentos(activo: boolean) {
  const q = useQuery({ ...getVerCatalogoQueryOptions('tipo_documento', { pagina: 1, por_pagina: 100 }), enabled: activo })
  const t = q.data?.data
  const filas = t?.elementos.map((f) => Object.fromEntries(t.columnas.map((c, i) => [c, f[i]]))) ?? []
  return {
    // DIO-13: lo que consulta el sistema no puede ser requisito.
    opciones: filas.filter((f) => f.consulta_sistema !== 'true').map((f) => ({ valor: f.clave ?? '', etiqueta: `${f.clave} · ${f.nombre}` })),
    clavePorId: (id: string | null) => filas.find((f) => f.tipo_documento_id === id)?.clave ?? id,
  }
}

/** Botón de alta arriba de la tabla. */
export function NuevoRegistro({ catalogo, documentos, onHecho }: { catalogo: string; documentos: { valor: string; etiqueta: string }[]; onHecho: () => void }) {
  const nuevo = (texto: string) => (
    <Button>
      <Plus aria-hidden /> {texto}
    </Button>
  )
  if (catalogo === 'dia_inhabil') {
    return (
      <div className="flex flex-wrap justify-end gap-2">
        <DialogoPeriodoInhabil onHecho={onHecho} />
        <DialogoDiaInhabil onHecho={onHecho} />
      </div>
    )
  }
  if (catalogo === 'tipo_documento') return <DialogoTipoDocumento disparador={nuevo('Nuevo tipo de documento')} onHecho={onHecho} />
  if (catalogo === 'requisito_tramite') return <DialogoRequisito documentos={documentos} disparador={nuevo('Nuevo requisito')} onHecho={onHecho} />
  return null
}

/** Editar o quitar una fila. `clave` es la clave del documento (ya traducida del id) en requisitos. */
export function AccionesFila({
  catalogo,
  fila,
  clave,
  documentos,
  onHecho,
}: {
  catalogo: string
  fila: Fila
  clave?: string | null
  documentos: { valor: string; etiqueta: string }[]
  onHecho: () => void
}) {
  const quitarDia = useQuitarDia()
  const quitarRequisito = useQuitarRequisito()
  const icono = (Icono: typeof Pencil, etiqueta: string, destructivo?: boolean) => (
    <Button variant="ghost" size="icon" aria-label={etiqueta} title={etiqueta} className={destructivo ? 'text-destructive' : undefined}>
      <Icono aria-hidden />
    </Button>
  )
  const hecho = (msj: string) => () => (toast.success(msj), onHecho())

  if (catalogo === 'dia_inhabil') {
    const fecha = fila.fecha ?? ''
    // Los días de hoy o pasados ya contaron en plazos: la API los rechaza, aquí ni se ofrecen.
    if (fecha <= hoy()) return null
    return (
      <DialogoMotivo
        disparador={icono(Trash2, `Quitar ${fecha}`, true)}
        titulo={`Quitar el ${fecha}`}
        descripcion="Volverá a contar como día hábil para los trámites que se soliciten desde ahora."
        confirmar="Quitar"
        accion={() => quitarDia.mutateAsync({ fecha }).then(hecho('Día inhábil quitado'))}
      />
    )
  }
  if (catalogo === 'tipo_documento') {
    return <DialogoTipoDocumento inicial={fila as FilaTipoDocumento} disparador={icono(Pencil, `Editar ${fila.clave}`)} onHecho={hecho('Tipo de documento guardado')} />
  }
  if (catalogo === 'requisito_tramite' && clave) {
    const tipo = fila.tipo_tramite ?? ''
    return (
      <div className="flex">
        <DialogoRequisito
          documentos={documentos}
          inicial={{
            tipo_tramite: tipo,
            documento: clave,
            tipo_persona: fila.tipo_persona ?? 'ambas',
            obligatorio: fila.obligatorio === 'true',
            condicion: fila.condicion ?? '',
          }}
          disparador={icono(Pencil, `Editar ${clave} de ${tipo}`)}
          onHecho={hecho('Requisito guardado')}
        />
        <DialogoMotivo
          disparador={icono(Trash2, `Quitar ${clave} de ${tipo}`, true)}
          titulo="Quitar requisito"
          descripcion={`Los trámites de ${tipo} que se soliciten desde ahora ya no pedirán ${clave}.`}
          confirmar="Quitar"
          accion={() => quitarRequisito.mutateAsync({ tipoTramite: tipo, documento: clave }).then(hecho('Requisito quitado'))}
        />
      </div>
    )
  }
  return null
}
