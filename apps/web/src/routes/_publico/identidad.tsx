import { ErrorConsulta } from '@/components/datos/ErrorConsulta'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { createFileRoute } from '@tanstack/react-router'
import { toast } from 'sonner'

import { DatosCuenta } from '@/components/acceso/DatosCuenta'
import { Chip } from '@/components/datos/Chip'
import { EnlaceRegreso } from '@/components/datos/EnlaceRegreso'
import { Panel } from '@/components/datos/Panel'
import { SelectorArchivo } from '@/components/tramites/SelectorArchivo'
import { DialogoIne } from '@/components/tramites/SubirIne'
import { Skeleton } from '@/components/ui/skeleton'
import { interpretarError } from '@/lib/api/cliente'
import { getMiIdentidadQueryKey, getMiIdentidadQueryOptions, useSubirDocumentoIdentidad } from '@/lib/api/endpoints/cuentas/cuentas'
import { formatoFecha } from '@/lib/formato'
import { ESTADOS_IDENTIDAD } from '@/lib/identidad'
import { esPersonal } from '@/lib/sesion'
import { exigirCuenta } from '@/lib/sesion-guardia'

export const Route = createFileRoute('/_publico/identidad')({
  beforeLoad: ({ context, location }) => exigirCuenta(context.queryClient, location.href),
  head: () => ({ meta: [{ title: 'Mi identidad · Catastro Coatzacoalcos' }] }),
  component: MiIdentidad,
})

/** Qué sigue según el estado: ya enviada, la página no vuelve a pedir que valide (#687). */
function queSigue(i: { tipo_persona: string; estado: string; probada: boolean } | undefined) {
  if (i?.probada) return i.tipo_persona === 'moral' ? 'Tu empresa está validada: ya puedes ver sus predios e iniciar trámites.' : 'Tu identidad está validada: ya puedes ver tus predios y recibos e iniciar trámites.'
  if (i?.estado === 'por_revisar') return 'Recibimos tus documentos. Los revisa un Gestor y te avisamos por correo cuando termine.'
  if (i?.estado === 'rechazada') return 'No pudimos validar tu identidad con estos documentos. Acude al Catastro con tu identificación oficial: ahí revisan tu caso y pueden validarte o pedirte otros documentos.'
  if (i?.estado === 'observada') return 'Lee el motivo de la observación debajo y reemplaza el documento señalado. Cuando todos los documentos estén completos, un Gestor volverá a revisarlos.'
  return i?.tipo_persona === 'moral'
    ? 'Sube el acta constitutiva, la identificación y el poder del representante legal y la constancia del RFC. Cuando un Gestor valide a tu empresa, podrás ver sus predios e iniciar trámites.'
    : 'Sube tu INE para validar tu identidad. Toma una foto del frente y otra del reverso. Revisa que los códigos QR se vean claros. Te avisaremos por correo cuando termine la revisión.'
}

/** RF-CTA-13, RF-MOR-01/02: documentos de identidad de la cuenta y en qué van. */
function MiIdentidad() {
  const { sesion } = Route.useRouteContext()
  const queryClient = useQueryClient()
  const consulta = useQuery(getMiIdentidadQueryOptions())
  const subir = useSubirDocumentoIdentidad()
  const i = consulta.data?.data

  async function enviar(clave: string, nombre: string, archivo: File) {
    try {
      const r = await subir.mutateAsync({ data: { tipo: clave, archivo } })
      queryClient.setQueryData(getMiIdentidadQueryKey(), { ...consulta.data!, data: r.data })
      toast.success(`${nombre}: recibido`)
      return true
    } catch (e) {
      // #679: el título es genérico («Hay datos por corregir»); el motivo viene en `campos` (422) o en el detalle (409).
      const error = interpretarError(e)
      toast.error(error.campos.archivo ?? Object.values(error.campos)[0] ?? error.detalle ?? error.message)
      return false
    }
  }

  if (esPersonal(sesion.rol)) {
    return (
      <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
        <EnlaceRegreso to="/personal">Inicio del personal</EnlaceRegreso>
        <h1 className="font-serif text-h1">Mi identidad</h1>
        {consulta.isError ? <ErrorConsulta consulta={consulta} /> : i
          ? <DatosCuenta datos={i.datos} moral={false} />
          : <Skeleton className="h-64 w-full" />}
      </div>
    )
  }

  const estado = ESTADOS_IDENTIDAD[i?.estado ?? ''] ?? ESTADOS_IDENTIDAD.sin_enviar!
  // #1091: se sube mientras falta algo o cuando el Gestor pide corrección; ya enviados, esperan su revisión.
  const abierta = !!i && !i.probada && (i.estado === 'sin_enviar' || i.estado === 'observada')
  return (
    <div className="mx-auto flex max-w-5xl flex-col gap-6 px-4 py-8 sm:px-6">
      {/* RF-CTA-16: sin validar, Mis predios manda de vuelta aquí; el regreso va al inicio. */}
      {/* #958: sin entregar la INE, Inicio solo regresaría aquí: no hay enlace de regreso. */}
      {i?.probada ? <EnlaceRegreso to="/mis-predios" search={{}}>Mis predios</EnlaceRegreso> : i && i.estado !== 'sin_enviar' ? <EnlaceRegreso to="/">Inicio</EnlaceRegreso> : null}
      <header className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h1 className="font-serif text-h1">Mi identidad</h1>
          <p className="min-h-12 text-b1 text-muted-foreground">{i ? queSigue(i) : null}</p>
        </div>
        {i && <Chip tono={estado.tono}>{estado.etiqueta}</Chip>}
      </header>
      {consulta.isError ? (
        <ErrorConsulta consulta={consulta} />
      ) : !i ? (
        <Skeleton className="h-64 w-full" />
      ) : (
        <>
          {/* #919: primero quién es y cómo se le contacta; después sus documentos. */}
          <DatosCuenta datos={i.datos} moral={i.tipo_persona === 'moral'} />
          {i.estado === 'sin_enviar' && (
            <p role="status" className="rounded-md border border-info-fg/30 bg-info-bg p-4 text-info-fg">
              {i.tipo_persona === 'moral'
                ? 'Antes de usar el portal, sube los cuatro documentos de tu empresa. Mientras tanto solo puedes usar Mi identidad, Verificar documento y la Ayuda.'
                : 'Antes de usar el portal, sube tu INE. Mientras tanto solo puedes usar Mi identidad, Verificar documento y la Ayuda.'}
            </p>
          )}
          {i.motivo && !i.probada && (
            <p role="alert" className="rounded-md border border-warning-fg/30 bg-warning-bg p-4 text-warning-fg">
              {i.motivo}
            </p>
          )}
          <Panel titulo="Documentos">
            <ul className="flex flex-col divide-y">
              {i.documentos.map((d) => (
                <li key={d.clave} className="flex flex-wrap items-center justify-between gap-3 py-3">
                  <span className="flex flex-col">
                    <span className="font-semibold">{d.nombre}</span>
                    <span className="text-sd text-muted-foreground">{d.subido_en ? `Recibido el ${formatoFecha(d.subido_en)}` : 'Falta'}</span>
                  </span>
                  {abierta &&
                    (d.clave === 'INE' ? (
                      <DialogoIne nombre={d.nombre} reemplazo={!!d.subido_en} ocupado={subir.isPending} subir={(a) => enviar(d.clave, d.nombre, a)} />
                    ) : (
                      <SelectorArchivo nombre={d.nombre} reemplazo={!!d.subido_en} ocupado={subir.isPending} onElegir={(a) => void enviar(d.clave, d.nombre, a)} />
                    ))}
                </li>
              ))}
            </ul>
            <p className="text-sd text-muted-foreground">
              {i.estado === 'por_revisar'
                ? 'Tus documentos están en revisión. Si el Gestor te pide corregir alguno, aquí podrás subirlo de nuevo.'
                : i.estado === 'observada'
                  ? 'Sube de nuevo el documento que te pidieron corregir. Usa PDF, JPG o PNG de hasta 15 MB. Al subirlo, vuelve a revisión.'
                  : 'Sube un archivo por cada documento marcado como «Falta». Usa PDF, JPG o PNG de hasta 15 MB. Al completar la lista, los documentos pasan a revisión.'}
            </p>
          </Panel>
        </>
      )}
    </div>
  )
}
