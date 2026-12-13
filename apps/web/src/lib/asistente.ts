import { z } from 'zod'

import { FICHAS_SERVICIOS, tipoServicio, type TipoServicio } from './fichas-servicios'

const final = z.object({
  opcion: z.string().min(1),
  texto: z.string().min(1),
  conGestor: z.string().min(1).optional(),
  destino: z.enum(['ficha', 'predio', 'pago', 'seguimiento', 'verificar', 'otro']),
  tipo: tipoServicio.optional(),
}).refine((f) => (f.destino === 'ficha') === !!f.tipo)

const grupo = z.object({
  opcion: z.string(),
  pregunta: z.string(),
  opciones: z.array(final).min(2),
})

function ficha(tipo: TipoServicio, opcion: string) {
  const servicio = FICHAS_SERVICIOS[tipo]
  return { opcion, destino: 'ficha', tipo, texto: servicio.titulo + '. ' + servicio.descripcion }
}

export const opciones = z.array(z.union([grupo, final])).parse([
  {
    opcion: 'Necesito un documento de mi predio',
    pregunta: '¿Qué necesitas comprobar?',
    opciones: [
      ficha('cedula', 'Los datos de mi predio'),
      ficha('no_adeudo', 'Que no debo predial'),
      ficha('recibos', 'Los pagos que hice'),
    ],
  },
  { opcion: 'Quiero pagar mi predial', destino: 'pago', texto: 'Elige tu predio en Mis recibos. Revisa cuánto debes antes de pagar.' },
  { opcion: 'Vendí o compré un predio', destino: 'predio', texto: 'En Mis predios, elige «Cambio de propietario». Ten a la mano los datos de la compraventa.' },
  {
    opcion: 'Mi predio no aparece',
    pregunta: '¿Ya tiene clave catastral?',
    opciones: [
      { opcion: 'Sí, quiero vincularlo', destino: 'predio', texto: 'Busca la CURP o el RFC del propietario y el folio del último recibo predial. En Mis predios, elige «Vincular predio».' },
      { opcion: 'No, quiero registrarlo', destino: 'predio', texto: 'Solicita el alta en Mis predios. Tendrás que señalar el terreno en el mapa.' },
    ],
  },
  {
    opcion: 'Quiero unir, dividir o dar de baja un predio',
    pregunta: '¿Qué cambio quieres hacer?',
    opciones: [
      ficha('fusion', 'Unir predios'),
      ficha('subdivision', 'Dividir un predio'),
      ficha('baja', 'Dar de baja un predio'),
    ],
  },
  { opcion: '¿Cómo va mi trámite?', destino: 'seguimiento', texto: 'Busca el número de tu trámite en Mis trámites. Abre el expediente para ver si falta algo.' },
  { opcion: 'Quiero revisar un documento con código QR', destino: 'verificar', texto: 'Ten a la mano el documento o su enlace. Puedes comprobarlo sin crear una cuenta.' },
  {
    opcion: 'Mi caso es otro / No sé qué necesito',
    destino: 'otro',
    conGestor: 'Escribe tu duda sin incluir datos personales. Si ya tienes una consulta general abierta, puedes revisarla ahí.',
    texto: 'Llama a Catastro para explicar tu caso. También puedes consultar las preguntas frecuentes.',
  },
])

export type Respuesta = z.infer<typeof final>
