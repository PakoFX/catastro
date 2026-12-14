/** #983: el nombre en español de cada tabla de la bitácora; la técnica se sigue mandando a la API. */
const NOMBRES_TABLA: Record<string, string> = {
  'auditoria.cola_trabajo': 'Trabajos en segundo plano',
  'cartografia.predio': 'Predios',
  'cartografia.colonia': 'Colonias',
  'cartografia.manzana': 'Manzanas',
  'catalogo.dia_inhabil': 'Días inhábiles',
  'catalogo.requisito_tramite': 'Requisitos de trámites',
  'catalogo.tarifa': 'Tarifas',
  'catalogo.tipo_documento': 'Tipos de documento',
  'padron.historial_predial': 'Historial del predial',
  'padron.predio_vinculado': 'Predios vinculados a cuentas',
  'pagos.orden_pago': 'Órdenes de pago',
  'pagos.pago': 'Pagos',
  'pagos.recibo_oficial': 'Recibos oficiales',
  'seguridad.consulta_curp': 'Consultas de CURP',
  'seguridad.llave_firma': 'Llaves de firma',
  'seguridad.rol': 'Roles',
  'seguridad.rol_permiso': 'Permisos de los roles',
  'seguridad.usuario': 'Usuarios',
  'tramites.captura_cedula': 'Capturas de cédula',
  'tramites.caso_movimiento': 'Movimientos de casos',
  'tramites.cedula_catastral': 'Cédulas catastrales',
  'tramites.consulta': 'Consultas con un Gestor',
  'tramites.documento': 'Documentos de trámites',
  'tramites.documento_emitido': 'Documentos emitidos',
  'tramites.tramite': 'Trámites',
  'tramites.visita': 'Visitas',
}

/** El nombre claro de la tabla; si no se conoce, la técnica tal cual. */
export const nombreTabla = (tabla: string) => NOMBRES_TABLA[tabla] ?? tabla
