// Reglas puras de #958 (sin el cliente del API), para el encabezado, la guardia y sus pruebas.
import { esPersonal } from './roles'

/**
 * #958: lo único que usa una cuenta que aún no entrega sus documentos de identidad: «Mi identidad» (con la baja),
 * el verificador, la Ayuda, los avisos legales, las pantallas de error y las de acceso.
 */
const ABIERTAS = /^\/(identidad|verificar|v|ayuda|privacidad|terminos|accesibilidad|error|ingreso|registro|segundo-factor|recuperar|restablecer|verificar-correo|reactivar-cuenta)(?=[/?#]|$)/

export const rutaAbiertaSinIdentidad = (pathname: string) => ABIERTAS.test(pathname)

/** #958: una cuenta ciudadana o moral que no ha entregado sus documentos (en la moral, falta alguno de los 4). */
export const faltaEntregarIdentidad = (sesion: { rol: string } | undefined, identidad: { estado: string } | undefined) =>
  !!sesion && !!identidad && !esPersonal(sesion.rol) && identidad.estado === 'sin_enviar'
