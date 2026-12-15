import { useQuery } from '@tanstack/react-query'
import { Link, createFileRoute, notFound } from '@tanstack/react-router'
import { ArrowRight, FileText, MapPin } from 'lucide-react'

import { Button } from '@/components/ui/button'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { DocumentosDelCatalogo } from '@/components/servicios/DocumentosDelCatalogo'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { accesoServicio, FICHAS_SERVICIOS, plazoTramite, tipoServicio } from '@/lib/fichas-servicios'
import { formatoPesos } from '@/lib/formato'
import { puedeAbrirServicio } from '@/lib/roles'
import { consultaSesion } from '@/lib/sesion'

export const Route = createFileRoute('/_publico/servicios/$tipo')({
  params: {
    parse: ({ tipo }) => {
      const resultado = tipoServicio.safeParse(tipo)
      if (!resultado.success) throw notFound()
      return { tipo: resultado.data }
    },
    stringify: ({ tipo }) => ({ tipo }),
  },
  head: ({ params }) => ({ meta: [{ title: `${FICHAS_SERVICIOS[params.tipo]?.titulo ?? 'Servicios'} · Catastro Coatzacoalcos` }] }),
  component: DetalleServicio,
})

function DetalleServicio() {
  const { tipo } = Route.useParams()
  const ficha = FICHAS_SERVICIOS[tipo]
  const consulta = tipo === 'recibos'
  const pago = tipo === 'predial'
  const accion = tipo === 'alta' ? 'alta' : tipo === 'cambio_propietario' ? 'compra' : undefined
  const cuenta = useQuery(consultaSesion())
  const sesion = cuenta.data?.data
  const puedeIniciar = !cuenta.isPending && (!sesion || puedeAbrirServicio(sesion, tipo))
  const tarifas = useQuery({ ...getTarifasVigentesQueryOptions(), enabled: !consulta && !pago })
  const monto = tarifas.data?.data.elementos.find((tarifa) => tarifa.tipo_tramite === tipo)?.monto

  return (
    <div className="mx-auto grid w-full max-w-6xl gap-6 px-5 py-10 sm:px-8 lg:py-14">
      <EnlaceRegreso to="/">Volver a Inicio</EnlaceRegreso>
      <header className="rounded-2xl border border-border border-l-4 border-l-progress bg-card p-6 sm:p-8">
        <h1 className="font-serif text-h1 text-primary">{ficha.titulo}</h1>
        <p className="mt-3 max-w-prose text-b1 text-muted-foreground">{ficha.descripcion}</p>
      </header>
      <div className="grid items-start gap-6 lg:grid-cols-[2fr_1fr]">
        <div className="grid gap-6">
          <section className="rounded-2xl border bg-card p-6 sm:p-8" aria-labelledby="requisitos">
            <h2 id="requisitos" className="flex items-center gap-3 text-sh1 font-semibold text-primary">
              <FileText aria-hidden className="size-5 shrink-0" /> {consulta ? 'Qué necesitas' : 'Requisitos'}
            </h2>
            <p className="mt-4">{accesoServicio(tipo)}</p>
            {consulta || pago ? (
              <ul className="mt-4 list-disc space-y-2 pl-5 text-b1">
                {ficha.requisitos.map((requisito) => <li key={requisito}>{requisito}</li>)}
              </ul>
            ) : (
              <div className="mt-4">
                <DocumentosDelCatalogo tipo={tipo} extra={ficha.requisitos} className="list-disc space-y-2 pl-5 text-b1" />
              </div>
            )}
          </section>
          <section className="rounded-2xl border bg-card p-6 sm:p-8" aria-labelledby="como-hacerlo">
            <h2 id="como-hacerlo" className="flex items-center gap-3 text-sh1 font-semibold text-primary">
              <MapPin aria-hidden className="size-5 shrink-0" /> Cómo hacerlo en línea
            </h2>
            <ol className="mt-4 list-decimal space-y-2 pl-5 text-b1">
              <li>{accion ? 'Inicia sesión para abrir el formulario en Mis predios.' : 'Inicia sesión y elige tu predio.'}</li>
              {pago ? <li>Revisa el saldo y elige cómo pagar.</li> : consulta ? (
                <li>Elige el año para consultar o descargar el historial.</li>
              ) : (
                <>
                  {!accion && <li>Presiona «{ficha.boton}».</li>}
                  <li>Completa la solicitud, adjunta los documentos y sigue el trámite desde Mis trámites.</li>
                </>
              )}
            </ol>
          </section>
        </div>
        <aside className="grid gap-5 rounded-2xl border bg-card p-6 sm:p-8" aria-labelledby="informacion">
          <h2 id="informacion" className="text-sh1 font-semibold text-primary">Información del servicio</h2>
          <dl className="grid gap-4 text-b1">
            <div>
              <dt className="font-semibold">Resultado</dt>
              <dd>{ficha.resultado}</dd>
            </div>
            {pago && <div><dt className="font-semibold">Importe</dt><dd>Según tu saldo. El tiempo de confirmación depende del medio de pago.</dd></div>}
            {!consulta && !pago && <div><dt className="font-semibold">Plazo</dt><dd>{plazoTramite(tipo)}</dd></div>}
            {'vigencia' in ficha && <div><dt className="font-semibold">Vigencia</dt><dd>{ficha.vigencia}</dd></div>}
            {!consulta && !pago && (
              <div>
                <dt className="font-semibold">Tarifa vigente</dt>
                <dd>{monto != null ? formatoPesos(monto) : tarifas.isPending ? 'Consultando tarifa…' : 'Importe no disponible'}</dd>
              </div>
            )}
          </dl>
          {puedeIniciar && (
            <Button asChild className="w-full">
              {tipo === 'alta' || tipo === 'cambio_propietario' ? (
                <Link to="/mis-predios" search={{ accion }}>{ficha.boton} <ArrowRight aria-hidden /></Link>
              ) : pago ? (
                <Link to="/recibos" search={{}}>{ficha.boton} <ArrowRight aria-hidden /></Link>
              ) : (
                <Link to="/mis-predios/tramites" search={{ tipo }}>
                  {consulta ? 'Consultar recibos' : 'Solicitar trámite'} <ArrowRight aria-hidden />
                </Link>
              )}
            </Button>
          )}
        </aside>
      </div>
    </div>
  )
}

