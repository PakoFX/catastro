import { z } from 'zod'

export const tipoServicio = z.enum(['cedula', 'no_adeudo', 'recibos', 'fusion', 'subdivision', 'baja'])
export type TipoServicio = z.infer<typeof tipoServicio>

export const requisitoRepresentacionPredioAjeno = 'Instrumento público o carta poder notariada, si el predio es de otra persona.'

export const FICHAS_SERVICIOS = {
  cedula: {
    titulo: 'Cédula catastral',
    descripcion: 'Solicita el documento que reúne los datos de identificación y las características de tu predio.',
    boton: 'Solicitar cédula catastral',
    // #636: los documentos salen del catálogo (GET /tramites/requisitos); aquí solo lo que no es un documento.
    requisitos: [],
    vigencia: '90 días naturales',
    resultado: 'Cédula catastral firmada digitalmente, con código QR para verificarla.',
  },
  no_adeudo: {
    titulo: 'Constancia de no adeudo',
    descripcion: 'Solicita el documento que acredita que tu predio está al corriente en el impuesto predial.',
    boton: 'Constancia de no adeudo',
    requisitos: ['El predio debe estar al corriente en el impuesto predial.'],
    vigencia: '60 días naturales',
    resultado: 'Constancia firmada digitalmente, con código QR para verificarla.',
  },
  recibos: {
    titulo: 'Recibos del predial',
    descripcion: 'Consulta tus recibos del predial por año y descarga el historial de tu vivienda o lote en CSV.',
    boton: 'Recibos del predial',
    requisitos: ['Inicia sesión y elige una vivienda o lote vinculado a tu cuenta.'],
    resultado: 'Historial del predial por año desde que adquiriste el predio, disponible para descargar en CSV.',
  },
  fusion: {
    titulo: 'Fusión de predios',
    descripcion: 'Solicita unir predios colindantes de la misma manzana.',
    boton: 'Fusionar con otro predio',
    requisitos: ['Dos o más predios activos y trazados en la misma manzana, colindantes, con los mismos propietarios y el predial al corriente.'],
    resultado: 'Se conserva la clave catastral del lote menor y los demás predios causan baja al autorizar la fusión.',
  },
  subdivision: {
    titulo: 'Subdivisión de predio',
    descripcion: 'Solicita dividir un predio activo en hasta 50 lotes.',
    boton: 'Subdividir',
    requisitos: ['Un predio activo y trazado, con el predial al corriente.'],
    resultado: 'Los nuevos lotes reciben claves catastrales propias al autorizar la subdivisión. El predio de origen causa baja.',
  },
  baja: {
    titulo: 'Baja de predio',
    descripcion: 'Solicita retirar un predio del padrón. Su historial se conserva.',
    boton: 'Dar de baja',
    requisitos: ['Un predio activo y sin adeudo. Indica la causa de la baja al hacer la solicitud.'],
    resultado: 'El predio pasa a estado de baja cuando se autoriza. La ficha histórica conserva la causa.',
  },
} satisfies Record<TipoServicio, {
  titulo: string
  descripcion: string
  boton: string
  /** Lo que no es un documento (los documentos vienen del catálogo, salvo en `recibos`, que no es un trámite). */
  requisitos: string[]
  resultado: string
  vigencia?: string
}>
