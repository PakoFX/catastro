// Reglas puras de #958 (sin el cliente del API), para el encabezado, la guardia y sus pruebas.
import { esPersonal } from './roles'

/**
 * #958, #973: lo único que usa una cuenta que aún no entrega sus documentos de identidad: «Mi identidad» (con la baja),
 * la verificación de un documento por su QR (`/v/…`), las pantallas de error y las de acceso. Lo demás, también la Ayuda,
 * el verificador por folio y los avisos legales, la regresa a «Mi identidad».
 */
const ABIERTAS = /^\/(identidad|v|error|ingreso|registro|segundo-factor|recuperar|restablecer|verificar-correo|confirmar-correo|reactivar-cuenta)(?=[/?#]|$)/

export const rutaAbiertaSinIdentidad = (pathname: string) => ABIERTAS.test(pathname)

/** #958: una cuenta ciudadana o moral que no ha entregado sus documentos (en la moral, falta alguno de los 4). */
export const faltaEntregarIdentidad = (sesion: { rol: string } | undefined, identidad: { estado: string } | undefined) =>
  !!sesion && !!identidad && !esPersonal(sesion.rol) && identidad.estado === 'sin_enviar'
