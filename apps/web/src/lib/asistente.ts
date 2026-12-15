import { z } from 'zod'

import { FICHAS_SERVICIOS, servicioDelPredio } from './fichas-servicios'

/** #955: lo que «Mis predios» abre solo cuando llega con `?accion=`. */
export const accionPredio = z.enum(['vincular', 'alta', 'compra'])
export type AccionPredio = z.infer<typeof accionPredio>

const final = z.object({
  opcion: z.string().min(1),
  texto: z.string().min(1),
  conGestor: z.string().min(1).optional(),
  destino: z.enum(['ficha', 'predio', 'pago', 'seguimiento', 'verificar', 'otro']),
  tipo: servicioDelPredio.optional(),
  // #955: en «Mis predios», qué se abre solo al llegar.
  accion: accionPredio.optional(),
}).refine((f) => (f.destino === 'ficha') === !!f.tipo).refine((f) => !f.accion || f.destino === 'predio')

const grupo = z.object({
  opcion: z.string(),
  pregunta: z.string(),
  opciones: z.array(final).min(2),
})

function ficha(tipo: z.infer<typeof servicioDelPredio>, opcion: string) {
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
  { opcion: 'Quiero pagar mi predial', destino: 'pago', texto: 'Te llevamos al pago de tu predial. Revisa cuánto debes antes de pagar.' },
  {
    opcion: 'Vendí o compré un predio',
    destino: 'predio',
    accion: 'compra',
    texto: 'Te abrimos el cambio de propietario. Ten a la mano la clave catastral y los datos de la compraventa.',
  },
  {
    opcion: 'Mi predio no aparece',
    pregunta: '¿Ya tiene clave catastral?',
    opciones: [
      {
        opcion: 'Sí, quiero vincularlo',
        destino: 'predio',
        accion: 'vincular',
        texto: 'Te abrimos «Vincular predio». Ten a la mano tu CURP o RFC y el folio del último recibo predial de ese predio.',
      },
      { opcion: 'No, quiero registrarlo', destino: 'predio', accion: 'alta', texto: 'Te abrimos el alta de predio. Tendrás que señalar el terreno en el mapa.' },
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
  { opcion: '¿Cómo va mi trámite?', destino: 'seguimiento', texto: 'Te llevamos a tu trámite. Ahí ves en qué va y si falta algo.' },
  { opcion: 'Quiero revisar un documento con código QR', destino: 'verificar', texto: 'Ten a la mano el documento o su enlace. Puedes comprobarlo sin crear una cuenta.' },
  {
    opcion: 'Mi caso es otro / No sé qué necesito',
    destino: 'otro',
    conGestor: 'Tienes un trámite en revisión: puedes escribirle al Gestor que lo lleva. No incluyas datos personales.',
    texto: 'Llama a Catastro para explicar tu caso. También puedes consultar las preguntas frecuentes.',
  },
])

export type Respuesta = z.infer<typeof final>
