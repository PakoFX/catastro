import { useQuery } from '@tanstack/react-query'
import { createFileRoute, notFound } from '@tanstack/react-router'
import { FileText, MapPin } from 'lucide-react'

import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { EncabezadoConFoto } from '@/components/marco/EncabezadoConFoto'
import { DocumentosDelCatalogo } from '@/components/servicios/DocumentosDelCatalogo'
import { getTarifasVigentesQueryOptions } from '@/lib/api/endpoints/administracion/administracion'
import { IniciarServicio } from '@/components/servicios/IniciarServicio'
import { accesoServicio, FICHAS_SERVICIOS, plazoTramite, textoImporte, tipoMovimiento, tipoServicio } from '@/lib/fichas-servicios'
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

  // Una sola tarjeta, del ancho del encabezado: requisitos y pasos a la izquierda, separados por una línea, y la
  // información con el botón en un recuadro gris a la derecha (igual que «Cómo sigue» en los formularios).
  return (
    <div className="mx-auto grid w-full max-w-[1800px] gap-4 px-4 pt-3 pb-9 sm:gap-5 sm:px-6 sm:pt-4 sm:pb-12 2xl:px-8">
      <div className="grid min-w-0 gap-1 sm:gap-2">
        <EnlaceRegreso to="/">Volver a Inicio</EnlaceRegreso>
        <EncabezadoConFoto titulo={ficha.titulo} descripcion={ficha.descripcion} />
      </div>
      <div className="grid gap-6 rounded-2xl border border-border bg-card p-4 shadow-sm sm:p-6 lg:grid-cols-[minmax(0,3fr)_minmax(18rem,2fr)] lg:items-start lg:gap-10 lg:p-8">
        <div className="flex min-w-0 flex-col gap-6">
          <section aria-labelledby="requisitos">
            <h2 id="requisitos" className="flex items-center gap-3 text-sh1 font-semibold text-primary">
              <FileText aria-hidden className="size-5 shrink-0" /> {consulta ? 'Qué necesitas' : 'Requisitos'}
            </h2>
            <p className="mt-3 text-b1">{accesoServicio(tipo)}</p>
            {consulta || pago ? (
              <ul className="mt-3 list-disc space-y-2 pl-5 text-b1">
                {ficha.requisitos.map((requisito) => <li key={requisito}>{requisito}</li>)}
              </ul>
            ) : (
              <div className="mt-3">
                <DocumentosDelCatalogo tipo={tipo} extra={ficha.requisitos} className="list-disc space-y-2 pl-5 text-b1" />
              </div>
            )}
          </section>
          <section aria-labelledby="como-hacerlo" className="border-t border-border pt-6">
            <h2 id="como-hacerlo" className="flex items-center gap-3 text-sh1 font-semibold text-primary">
              <MapPin aria-hidden className="size-5 shrink-0" /> Cómo hacerlo en línea
            </h2>
            <ol className="mt-3 list-decimal space-y-2 pl-5 text-b1">
              <li>{accion ? 'Inicia sesión para abrir el formulario en Mis predios.' : 'Inicia sesión y elige tu predio.'}</li>
              {pago ? <li>Revisa el saldo y elige cómo pagar.</li> : consulta ? (
                <li>Elige el año para consultar o descargar el historial.</li>
              ) : (
                <>
                  {!accion && !tipoMovimiento.safeParse(tipo).success && <li>Presiona «{ficha.boton}».</li>}
                  <li>Completa la solicitud, adjunta los documentos y sigue el trámite desde Mis trámites.</li>
                </>
              )}
            </ol>
          </section>
        </div>
        <aside className="flex flex-col gap-4 rounded-xl bg-muted p-4 sm:p-5" aria-labelledby="informacion">
          <h2 id="informacion" className="text-sh1 font-semibold">Información del servicio</h2>
          <dl className="grid gap-3 text-b1">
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
                <dd>{textoImporte(tipo, monto, tarifas.isPending)}</dd>
              </div>
            )}
          </dl>
          {puedeIniciar && (
            <IniciarServicio tipo={tipo} className="w-full">
              {accion || pago ? ficha.boton : consulta ? 'Consultar recibos' : 'Solicitar trámite'}
            </IniciarServicio>
          )}
        </aside>
      </div>
    </div>
  )
}

