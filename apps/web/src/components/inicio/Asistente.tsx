import { useQuery } from '@tanstack/react-query'
import { Link } from '@tanstack/react-router'
import { useLayoutEffect, useRef, useState } from 'react'

import { Button } from '@/components/ui/button'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { MiIdentidad } from '@/lib/api/modelos/miIdentidad.zod'
import { opciones, type Respuesta } from '@/lib/asistente'
import { PERMISOS_MIS_TRAMITES, puedeAbrirServicio, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'
import { ESTADOS_CON_GESTOR, TIPOS_TRAMITE } from '@/lib/tramites'

export function Contacto() {
  return (
    <p className="text-base">
      ¿Necesitas ayuda? <a className="font-semibold underline" href="tel:9210000000">921 000 0000, ext. 1200</a>.
      De lunes a viernes de 8:00 a 15:00 horas, en días hábiles.
    </p>
  )
}

function Resultado({ respuesta }: { respuesta: Respuesta }) {
  const { destino, tipo, texto } = respuesta
  const cuenta = useQuery(consultaSesion())
  const sesion = cuenta.data?.data
  const personal = sesion && esPersonal(sesion.rol)
  const identidad = useQuery({ ...getMiIdentidadQueryOptions(), enabled: !!sesion && !personal, retry: false })
  const datos = MiIdentidad.safeParse(identidad.data?.data)

  const puedeGestor = destino === 'otro' && !!sesion && !personal && datos.success && datos.data.probada
    && tieneAlgunPermiso(sesion, PERMISOS_MIS_TRAMITES)
  // #956: «Hablar con un Gestor» solo con un trámite que ya está en revisión; la API pone la misma regla.
  const abiertos = useQuery({ ...getMisTramitesQueryOptions({ abiertos: true, por_pagina: 100 }), enabled: puedeGestor })
  const enRevision = (abiertos.data?.data.elementos ?? []).filter((t) => ESTADOS_CON_GESTOR.includes(t.estado))

  if (destino === 'otro' && (cuenta.isPending || (sesion && !personal && identidad.isPending) || (puedeGestor && abiertos.isPending))) {
    return <p role="status">Revisando tu cuenta…</p>
  }
  const conGestor = puedeGestor && enRevision.length > 0

  function siguiente() {
    if (destino === 'verificar') return <Link to="/verificar">Verificar documento</Link>
    const [unico, ...otros] = enRevision
    if (conGestor && unico && otros.length === 0) return <Link to="/mis-consultas" search={{ folio: unico.folio }}>Hablar con un Gestor</Link>
    if (conGestor) return null
    if (destino === 'otro' || personal) return <Link to="/ayuda">Consultar la Ayuda</Link>
    if (cuenta.isPending || (sesion && identidad.isPending)) return null
    if (!sesion) return <Link to="/registro">Crear mi cuenta</Link>
    if (!datos.success || !datos.data.probada) return <Link to="/identidad">Ir a Mi identidad</Link>
    if (tipo && !puedeAbrirServicio(sesion, tipo)) return <Link to="/ayuda">Consultar la Ayuda</Link>
    if (destino === 'seguimiento') return <Link to="/mis-tramites" search={{ pagina: 1 }}>Ver mis trámites</Link>
    if (destino === 'pago' || tipo === 'recibos') return <Link to="/recibos" search={{}}>Abrir mis recibos</Link>
    return <Link to="/mis-predios" search={{ tipo }}>Abrir mis predios</Link>
  }

  const accion = siguiente()
  return (
    <>
      <p className="max-w-prose text-lg">{conGestor ? respuesta.conGestor ?? texto : texto}</p>
      {destino === 'otro' && !conGestor && <Contacto />}
      {conGestor && enRevision.length > 1 && (
        <div className="flex flex-col gap-2">
          <p className="font-semibold">¿Sobre cuál trámite es tu duda?</p>
          {enRevision.map((t) => (
            <Button key={t.folio} variant="outline" className="h-auto min-h-12 justify-start px-4 py-3 text-left text-base whitespace-normal" asChild>
              <Link to="/mis-consultas" search={{ folio: t.folio }}>{TIPOS_TRAMITE[t.tipo] ?? t.tipo} · {t.folio}</Link>
            </Button>
          ))}
        </div>
      )}
      <div className="flex flex-wrap gap-3">
        {accion ? <Button asChild>{accion}</Button> : !conGestor && <p role="status">Revisando tu cuenta…</p>}
        {tipo && <Button variant="outline" asChild><Link to="/servicios/$tipo" params={{ tipo }}>Ver requisitos</Link></Button>}
      </div>
    </>
  )
}

export function Asistente({ cerrar }: { cerrar?: () => void }) {
  const [ruta, setRuta] = useState<(typeof opciones)[number][]>([])
  const titulo = useRef<HTMLHeadingElement>(null)
  const actual = ruta.at(-1)
  const pregunta = actual ? ('pregunta' in actual ? actual.pregunta : actual.opcion) : '¿Qué necesitas hacer?'
  const respuestas = actual && 'opciones' in actual ? actual.opciones : opciones
  // Enfoca antes de la siguiente pulsación, sin robar el foco al cargar la portada.
  const enfocar = useRef(false)
  useLayoutEffect(() => {
    if (enfocar.current) titulo.current?.focus()
  }, [ruta])

  function ir(nueva: typeof ruta) {
    enfocar.current = true
    setRuta(nueva)
  }

  return (
    <div className="flex min-w-0 flex-col gap-4" onClick={(e) => {
      if (e.target instanceof Element && e.target.closest('a')) cerrar?.()
    }}>
      <h2 ref={titulo} tabIndex={-1} className="text-sh1">{pregunta}</h2>
      {actual && 'destino' in actual ? <Resultado respuesta={actual} /> : (
        <div className={cerrar ? 'grid gap-2' : 'grid gap-3 md:grid-cols-2'}>
          {respuestas.map((r) => (
            <Button key={r.opcion} variant="outline" className="h-auto min-h-12 justify-start px-4 py-3 text-left text-base whitespace-normal"
              onClick={() => ir([...ruta, r])}>{r.opcion}</Button>
          ))}
        </div>
      )}
      {actual && (
        <div className="flex flex-wrap gap-2">
          <Button variant="outline" onClick={() => ir(ruta.slice(0, -1))}>Regresar</Button>
          <Button variant="ghost" onClick={() => ir([])}>Empezar de nuevo</Button>
        </div>
      )}
      {cerrar && actual == null && (
        <>
          <Contacto />
          <Link className="font-semibold underline" to="/ayuda">Preguntas frecuentes</Link>
        </>
      )}
    </div>
  )
}
