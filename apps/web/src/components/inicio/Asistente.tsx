import { useQuery } from '@tanstack/react-query'
import { Link, useSearch } from '@tanstack/react-router'
import { ArrowRight, ChevronDown, ChevronRight, LogIn, UserRoundPlus } from 'lucide-react'
import { useLayoutEffect, useRef, useState } from 'react'

import { OpcionesDeRegistro } from '@/components/acceso/CrearCuenta'
import { Button } from '@/components/ui/button'
import { getMiIdentidadQueryOptions } from '@/lib/api/endpoints/cuentas/cuentas'
import { getMisTramitesQueryOptions } from '@/lib/api/endpoints/tramites/tramites'
import { MiIdentidad } from '@/lib/api/modelos/miIdentidad.zod'
import { opciones, type Respuesta } from '@/lib/asistente'
import { FICHAS_SERVICIOS } from '@/lib/fichas-servicios'
import { PERMISOS_MIS_TRAMITES, puedeAbrirServicio, tieneAlgunPermiso } from '@/lib/roles'
import { consultaSesion, esPersonal } from '@/lib/sesion'
import { puedeHablarConGestor, TIPOS_TRAMITE } from '@/lib/tramites'

const accionFlexible = 'h-auto min-h-12 max-w-full justify-start px-3 py-2 text-left whitespace-normal transition-colors motion-reduce:transition-none [&:has(>svg)]:px-3'
const opcionAsistente = accionFlexible + ' w-full justify-between gap-3 border border-border bg-card text-foreground hover:border-primary/40 hover:bg-accent hover:text-foreground active:bg-accent active:text-foreground'

export function Contacto() {
  return (
    <p className="text-base">
      ¿Necesitas ayuda? <a className="font-semibold underline" href="tel:9210000000">921 000 0000, ext. 1200</a>.
      De lunes a viernes de 8:00 a 15:00 horas, en días hábiles.
    </p>
  )
}

/** #955: a dónde lleva la respuesta después de entrar (para `?volver=`). Sin destino propio, al inicio de la cuenta. */
function rutaDe({ destino, tipo, accion }: Respuesta): string | undefined {
  if (destino === 'pago' || tipo === 'recibos') return '/recibos'
  if (destino === 'seguimiento') return '/mis-tramites?pagina=1'
  if (destino === 'predio' && accion) return `/mis-predios?accion=${accion}`
  if (tipo) return `/mis-predios/tramites?tipo=${tipo}`
  return undefined
}

function Resultado({ respuesta }: { respuesta: Respuesta }) {
  const { destino, tipo, texto, accion } = respuesta
  const predio = useSearch({ strict: false, select: (search) => search.predio || undefined })
  const [registroAbierto, mostrarRegistro] = useState(false)
  const cuenta = useQuery(consultaSesion())
  const sesion = cuenta.data?.data
  const personal = sesion && esPersonal(sesion.rol)
  const identidad = useQuery({ ...getMiIdentidadQueryOptions(), enabled: !!sesion && !personal, retry: false })
  const datos = MiIdentidad.safeParse(identidad.data?.data)

  const puedeTramitar = !!sesion && !personal && datos.success && datos.data.probada && tieneAlgunPermiso(sesion, PERMISOS_MIS_TRAMITES)
  const puedeGestor = destino === 'otro' && puedeTramitar
  // #956: «Hablar con un Gestor» solo con un trámite que ya está en revisión; la API pone la misma regla.
  // #955: «¿Cómo va mi trámite?» abre el expediente si solo tiene uno abierto.
  const abiertos = useQuery({
    ...getMisTramitesQueryOptions({ abiertos: true, por_pagina: 100 }),
    enabled: puedeGestor || (destino === 'seguimiento' && puedeTramitar),
  })
  const enRevision = (abiertos.data?.data.elementos ?? []).filter(puedeHablarConGestor)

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
    if (!sesion) return null
    if (!datos.success || !datos.data.probada) return <Link to="/identidad">Ir a Mi identidad</Link>
    if (tipo && !puedeAbrirServicio(sesion, tipo)) return <Link to="/ayuda">Consultar la Ayuda</Link>
    // #955: cada respuesta abre la acción que la persona busca, no la pestaña general.
    if (destino === 'seguimiento') {
      if (abiertos.isPending) return null
      const lista = abiertos.data?.data.elementos ?? []
      const [solo] = lista
      if (lista.length === 1 && solo) return <Link to="/mis-tramites/$folio" params={{ folio: solo.folio }}>Ver mi trámite {solo.folio}</Link>
      return <Link to="/mis-tramites" search={{ pagina: 1 }}>Ver mis trámites</Link>
    }
    if (destino === 'pago') return <Link to="/recibos" search={{}}>Pagar mi predial</Link>
    if (tipo === 'recibos') return <Link to="/recibos" search={{}}>Ver mis pagos</Link>
    if (accion === 'vincular') return <Link to="/mis-predios" search={{ accion }}>Vincular mi predio</Link>
    if (accion === 'alta') return <Link to="/mis-predios" search={{ accion }}>Registrar mi predio</Link>
    if (accion === 'compra') return <Link to="/mis-predios" search={{ accion }}>Cambiar el propietario</Link>
    return <Link to="/mis-predios/tramites" search={{ predio, tipo }}>Pedir {tipo ? (FICHAS_SERVICIOS[tipo]?.titulo ?? 'el trámite').toLowerCase() : 'el trámite'}</Link>
  }
  const volver = !sesion && !cuenta.isPending ? rutaDe(respuesta) : undefined

  const boton = siguiente()
  return (
    <>
      <p className="max-w-prose text-b1 leading-relaxed">{conGestor ? respuesta.conGestor ?? texto : texto}</p>
      {destino === 'otro' && !conGestor && <Contacto />}
      {conGestor && enRevision.length > 1 && (
        <div className="flex flex-col gap-2">
          <p className="font-semibold">¿Sobre cuál trámite es tu duda?</p>
          {enRevision.map((t) => (
            <Button key={t.folio} variant="outline" className={accionFlexible} asChild>
              <Link to="/mis-consultas" search={{ folio: t.folio }}>{TIPOS_TRAMITE[t.tipo] ?? t.tipo} · {t.folio}</Link>
            </Button>
          ))}
        </div>
      )}
      {volver && (
        <div className="overflow-hidden rounded-xl border border-border bg-card">
          <button type="button" aria-expanded={registroAbierto} onClick={() => mostrarRegistro((actual) => !actual)}
            className="group flex min-h-12 w-full cursor-pointer items-center gap-2 bg-primary px-3 py-2 font-semibold text-primary-foreground transition-colors hover:bg-primary-hover focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring motion-reduce:transition-none">
            <UserRoundPlus className="size-5 shrink-0" aria-hidden /> Crear mi cuenta
            <ChevronDown className="ml-auto size-4 shrink-0 group-aria-expanded:rotate-180" aria-hidden />
          </button>
          {registroAbierto && <div className="p-3"><OpcionesDeRegistro /></div>}
        </div>
      )}
      <div className="flex flex-wrap gap-2">
        {volver ? (
          <Button variant="outline" className={accionFlexible} asChild>
            <Link to="/ingreso" search={{ volver }}><LogIn aria-hidden /> Ya tengo cuenta</Link>
          </Button>
        ) : boton ? <Button className={accionFlexible} asChild>{boton}</Button> : !conGestor && <p role="status">Revisando tu cuenta…</p>}
        {tipo && <Button variant="ghost" className={accionFlexible} asChild><Link to="/servicios/$tipo" params={{ tipo }}>Ver requisitos <ArrowRight aria-hidden /></Link></Button>}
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
    <div className="flex min-w-0 flex-col gap-3" onClick={(e) => {
      if (e.target instanceof Element && e.target.closest('a')) cerrar?.()
    }}>
      <h2 ref={titulo} tabIndex={-1} className="text-sh1">{pregunta}</h2>
      {actual && 'destino' in actual ? <Resultado respuesta={actual} /> : (
        <div className={cerrar ? 'grid gap-2' : 'grid gap-3 md:grid-cols-2'}>
          {respuestas.map((r) => (
            <Button key={r.opcion} type="button" variant="outline" className={opcionAsistente}
              onClick={() => ir([...ruta, r])}>
              <span className="min-w-0">{r.opcion}</span>
              <ChevronRight className="size-4 shrink-0 text-muted-foreground" aria-hidden />
            </Button>
          ))}
        </div>
      )}
      {actual && (
        <div className="flex flex-wrap gap-2">
          <Button type="button" variant="outline" className={accionFlexible} onClick={() => ir(ruta.slice(0, -1))}>Regresar</Button>
          <Button type="button" variant="ghost" className={accionFlexible} onClick={() => ir([])}>Empezar de nuevo</Button>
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
