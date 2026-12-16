import { AlertTriangle } from 'lucide-react'

import { Chip } from '@/components/datos/Chip'
import { FilaMensaje, FilasCargando } from '@/components/datos/EstadoTabla'
import { MarcoTabla } from '@/components/datos/MarcoTabla'
import { Panel } from '@/components/datos/Panel'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { interpretarError } from '@/lib/api/cliente'
import { useCorreosDeUsuario } from '@/lib/api/endpoints/administracion/administracion'
import type { CorreoCuentaFila, EnlaceCuentaFila } from '@/lib/api/modelos'
import { formatoFecha } from '@/lib/formato'

type Tono = 'exito' | 'aviso' | 'error' | 'info' | 'neutro'

const TIPOS: Record<CorreoCuentaFila['tipo'], { etiqueta: string; tono: Tono }> = {
  verificacion: { etiqueta: 'Verificación', tono: 'info' },
  intento_registro: { etiqueta: 'Intento de registro', tono: 'aviso' },
  acceso: { etiqueta: 'Acceso', tono: 'neutro' },
  reactivacion: { etiqueta: 'Reactivación', tono: 'info' },
  invitacion: { etiqueta: 'Invitación', tono: 'neutro' },
  tramite: { etiqueta: 'Trámite', tono: 'neutro' },
}

const ENVIOS: Record<CorreoCuentaFila['estado'], { etiqueta: string; tono: Tono }> = {
  terminado: { etiqueta: 'Enviado', tono: 'exito' },
  pendiente: { etiqueta: 'En cola', tono: 'neutro' },
  en_curso: { etiqueta: 'Enviándose', tono: 'neutro' },
  fallido: { etiqueta: 'No se envió', tono: 'error' },
  descartado: { etiqueta: 'Descartado', tono: 'neutro' },
}

const PROPOSITOS: Record<EnlaceCuentaFila['proposito'], string> = {
  cambiar_correo: 'Cambiar el correo',
  verificar_correo: 'Verificar el correo',
  recuperar_password: 'Restablecer la contraseña',
  reactivar_cuenta: 'Pedir la reactivación',
}

const ENLACES: Record<EnlaceCuentaFila['estado'], { etiqueta: string; tono: Tono }> = {
  usado: { etiqueta: 'Usado', tono: 'exito' },
  vigente: { etiqueta: 'Sin usar', tono: 'info' },
  vencido: { etiqueta: 'Venció', tono: 'neutro' },
}

const sinFirma = (asunto: string) => asunto.replace(/ · Catastro de Coatzacoalcos$/, '')

/**
 * #598: qué correos se le mandaron a la cuenta y en qué quedaron sus enlaces. Solo el asunto: el cuerpo lleva enlaces y
 * códigos que el Administrador no debe ver. «Intento de registro» = alguien quiso crear otra cuenta con este correo.
 */
export function CorreosDeLaCuenta({ id }: { id: number }) {
  const consulta = useCorreosDeUsuario(id)
  const datos = consulta.data?.data
  const intentos = datos?.correos.filter((c) => c.tipo === 'intento_registro').length ?? 0

  return (
    <Panel titulo="Correos de la cuenta">
      <p className="text-sd text-muted-foreground">
        Los últimos 50 correos que le mandó el sistema y sus enlaces de un solo uso. Solo se muestra el asunto: los enlaces y
        códigos no se ven aquí.
      </p>
      {intentos > 0 && (
        <p role="status" className="flex items-start gap-2 rounded-lg bg-warning-bg px-3 py-2 text-sd text-warning-fg">
          <AlertTriangle aria-hidden className="mt-0.5 size-4 shrink-0" />
          {intentos === 1
            ? 'Alguien intentó crear otra cuenta con este correo una vez.'
            : `Alguien intentó crear otra cuenta con este correo ${intentos} veces.`}
        </p>
      )}

      <MarcoTabla>
        <Table aria-label="Correos enviados">
          <TableHeader>
            <TableRow className="hover:bg-transparent">
              <TableHead>Fecha</TableHead>
              <TableHead>Correo</TableHead>
              <TableHead>Tipo</TableHead>
              <TableHead>Envío</TableHead>
            </TableRow>
          </TableHeader>
          <TableBody>
            {consulta.isPending ? (
              <FilasCargando columnas={4} />
            ) : consulta.isError ? (
              <FilaMensaje columnas={4} error>{interpretarError(consulta.error).message}</FilaMensaje>
            ) : datos?.correos.length === 0 ? (
              <FilaMensaje columnas={4}>Todavía no se le ha mandado ningún correo.</FilaMensaje>
            ) : (
              datos?.correos.map((c) => (
                <TableRow key={c.id}>
                  <TableCell className="whitespace-nowrap">{formatoFecha(c.enviado_en)}</TableCell>
                  <TableCell>{sinFirma(c.asunto)}</TableCell>
                  <TableCell>
                    <Chip tono={TIPOS[c.tipo].tono} tamano="chico" className="w-36">{TIPOS[c.tipo].etiqueta}</Chip>
                  </TableCell>
                  <TableCell>
                    <Chip tono={ENVIOS[c.estado].tono} tamano="chico" title={c.error ?? undefined}>{ENVIOS[c.estado].etiqueta}</Chip>
                  </TableCell>
                </TableRow>
              ))
            )}
          </TableBody>
        </Table>
      </MarcoTabla>

      {datos && datos.enlaces.length > 0 && (
        <MarcoTabla>
          <Table aria-label="Enlaces de un solo uso">
            <TableHeader>
              <TableRow className="hover:bg-transparent">
                <TableHead>Enlace para</TableHead>
                <TableHead>Estado</TableHead>
                <TableHead>Usado</TableHead>
                <TableHead>Vence</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {datos.enlaces.map((e, i) => (
                <TableRow key={`${e.proposito}-${e.expira}-${i}`}>
                  <TableCell>{PROPOSITOS[e.proposito]}</TableCell>
                  <TableCell>
                    <Chip tono={ENLACES[e.estado].tono} tamano="chico">{ENLACES[e.estado].etiqueta}</Chip>
                  </TableCell>
                  <TableCell className="whitespace-nowrap">{formatoFecha(e.usado_en)}</TableCell>
                  <TableCell className="whitespace-nowrap">{formatoFecha(e.expira)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </MarcoTabla>
      )}
    </Panel>
  )
}
