/** #960: el buscador del encabezado. Busca en textos que ya tiene la web, sin llamar al servidor. */

/** Sin acentos ni mayúsculas, y sin signos: «¿Vendí?» y «vendi» son lo mismo. */
export function normalizar(texto: string) {
  return texto.normalize('NFD').replace(/\p{Diacritic}/gu, '').toLocaleLowerCase('es-MX').replace(/[^a-z0-9ñ]+/g, ' ').trim()
}

// Palabras que no ayudan a encontrar nada.
const VACIAS = new Set(['a', 'al', 'como', 'con', 'de', 'del', 'el', 'en', 'es', 'la', 'las', 'lo', 'los', 'me', 'mi', 'mis', 'para', 'por', 'que', 'quiero', 'se', 'su', 'tu', 'un', 'una', 'y', 'yo', 'necesito', 'hacer', 'puedo'])

/** Cómo lo dice la gente → cómo lo dice el portal. Se compara por el inicio de la palabra («vend» cubre vendí, vender, vendo). */
const SINONIMOS: [string[], string[]][] = [
  [['vend', 'compr', 'venta', 'traspas', 'herenc', 'hered', 'dueno', 'propietari', 'escritur'], ['propietario', 'compraventa']],
  [['casa', 'terreno', 'lote', 'vivienda', 'departamento', 'propiedad', 'inmueble', 'predio'], ['predio']],
  [['pag', 'impuesto', 'predial', 'tarjeta', 'spei', 'oxxo', 'tienda'], ['pago', 'pagar', 'predial']],
  [['debo', 'deuda', 'adeud', 'corriente'], ['adeudo']],
  [['qr', 'codigo', 'autentic', 'falso', 'valid', 'verific'], ['verificar', 'qr']],
  [['unir', 'junt', 'fusion'], ['fusion', 'unir']],
  [['divid', 'separ', 'partir', 'subdivi', 'fraccion'], ['subdivision', 'dividir']],
  [['baja', 'quitar', 'retirar', 'eliminar'], ['baja']],
  [['contrasena', 'olvid', 'acceso', 'entrar', 'ingres'], ['contrasena', 'sesion']],
  [['cuenta', 'registr', 'crear', 'alta'], ['cuenta', 'registro']],
  [['cedula', 'datos'], ['cedula']],
  [['recibo', 'comprobante', 'factura'], ['recibo']],
  [['tramite', 'folio', 'seguimiento', 'avance'], ['tramite']],
  [['telefono', 'llamar', 'oficina', 'horario', 'direccion', 'atencion'], ['telefono', 'oficinas', 'horario']],
]

/** Las formas en que se busca una palabra de la consulta: ella misma y sus sinónimos. */
function formas(palabra: string) {
  const extra = SINONIMOS.filter(([dichos]) => dichos.some((d) => palabra.startsWith(d) || d.startsWith(palabra))).flatMap(([, portal]) => portal)
  return [palabra, ...extra]
}

export interface Buscable {
  /** Título, descripción y todo lo que deba encontrarse. */
  texto: string
}

/**
 * Lo que coincide con la consulta, mejor primero. Primero lo que tiene todas las palabras; si nada las tiene todas,
 * lo que tiene alguna. Cada palabra cuenta si aparece al inicio de una palabra del texto, ella o un sinónimo.
 */
export function buscar<T extends Buscable>(elementos: readonly T[], consulta: string, maximo = 8): T[] {
  const palabras = normalizar(consulta).split(' ').filter((p) => p.length > 1 && !VACIAS.has(p))
  if (palabras.length === 0) return []
  const buscadas = palabras.map(formas)
  const puntuados = elementos.map((e) => {
    const texto = ' ' + normalizar(e.texto)
    const aciertos = buscadas.filter((f) => f.some((p) => texto.includes(' ' + p))).length
    // La palabra tal cual pesa más que un sinónimo.
    const puntos = aciertos + buscadas.filter(([p]) => texto.includes(' ' + p)).length
    return { e, aciertos, puntos }
  }).filter((x) => x.aciertos > 0)
  const completos = puntuados.filter((x) => x.aciertos === palabras.length)
  const lista = completos.length > 0 ? completos : puntuados
  return lista.sort((a, b) => b.puntos - a.puntos).slice(0, maximo).map((x) => x.e)
}
