import { z } from 'zod'

import { formatoPesos } from '@/lib/formato'

export const gruposTramites = [
  { nombre: 'Documentos y pagos', tipos: ['cedula', 'no_adeudo', 'predial'] },
  { nombre: 'Registro y propiedad', tipos: ['alta', 'cambio_propietario'] },
  { nombre: 'Cambios al predio', tipos: ['fusion', 'subdivision', 'baja'] },
] as const

/** Los que más se piden: los únicos que salen en la portada. */
export const tramitesPrincipales = gruposTramites[0].tipos

export const tramitesCiudadanos = gruposTramites.flatMap(({ tipos }) => [...tipos])
export const tipoServicio = z.enum([...tramitesCiudadanos, 'recibos'] as const)
export const servicioDelPredio = tipoServicio.exclude(['alta', 'cambio_propietario', 'predial'])
export type TipoServicio = z.infer<typeof tipoServicio>

/** RF-MOV-03/04/05: cambian el predio y se piden en su propia pantalla. */
export const tipoMovimiento = z.enum(gruposTramites[2].tipos)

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
    resultado: 'Constancia firmada digitalmente, con código QR para verificarla. Se emite en cuanto se confirma tu pago.',
  },
  predial: {
    titulo: 'Pagos del predial',
    descripcion: 'Consulta tu adeudo del impuesto predial, paga bimestres en línea y descarga tus recibos.',
    boton: 'Ir a Pagos del predial',
    requisitos: ['Selecciona el predio y revisa el saldo antes de pagar.'],
    resultado: 'Podrás consultar y descargar tu recibo oficial y tu historial de pagos.',
  },
  alta: {
    titulo: 'Alta de predio',
    descripcion: 'Registra un terreno o vivienda que aún no tiene clave catastral.',
    boton: 'Registrar mi predio',
    requisitos: ['Ubica el terreno en el mapa e indica su dirección.'],
    resultado: 'Al autorizar el alta, Catastro asigna una clave al predio.',
  },
  cambio_propietario: {
    titulo: 'Cambio de propietario',
    descripcion: 'Registra a tu nombre un predio que compraste.',
    boton: 'Cambiar el propietario',
    requisitos: ['Ten a la mano la clave catastral y los datos de la compraventa.', 'Catastro debe resolver las oposiciones antes de autorizar el cambio.'],
    resultado: 'Al autorizar el cambio, Catastro actualiza los datos del propietario.',
  },
  recibos: {
    titulo: 'Pagos del predial',
    descripcion: 'Consulta tu adeudo del impuesto predial, paga bimestres en línea y descarga tus recibos.',
    boton: 'Pagos del predial',
    requisitos: ['Inicia sesión y elige una vivienda o lote vinculado a tu cuenta.'],
    resultado: 'Bimestres por pagar e historial del predial por año, disponible para descargar en CSV.',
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

export function accesoServicio(tipo: TipoServicio) {
  return tipo === 'alta' || tipo === 'cambio_propietario'
    ? 'Necesitas una cuenta con identidad confirmada.'
    : 'Necesitas una cuenta con identidad confirmada y un predio vinculado.'
}

/** #1073 (ADR-0007): la baja no se cobra; no tiene tarifa y antes decía «Importe no disponible». */
export const SIN_COSTO: readonly TipoServicio[] = ['baja']

/** El importe de una ficha: la tarifa vigente, «Sin costo» o por qué no se muestra. */
export function textoImporte(tipo: TipoServicio, monto: string | null | undefined, consultando: boolean) {
  if (SIN_COSTO.includes(tipo)) return 'Sin costo'
  return monto != null ? formatoPesos(monto) : consultando ? 'Consultando tarifa…' : 'Importe no disponible'
}

export function plazoTramite(tipo: TipoServicio) {
  return tipo === 'cambio_propietario' ? '15 días hábiles para presentar oposiciones' : 'Hasta 15 días hábiles'
}
