import { expect, test, type Page } from '@playwright/test'
import { datosCuenta } from './datos-cuenta'
import { sinBrincos } from './sinBrincos'

// #687 · RF-CTA-13: la validación de identidad es un estado de la cuenta, no un trámite. En el inicio salen los pasos (#913),
// «Mi identidad» está en el menú y tiene «Regresar». RF-CTA-16: sin validar, Mis predios, Mis trámites y Mis recibos
// muestran «Antes valida tu identidad». API simulada (page.route), sin base.

const ciudadano = {
  rol: 'CIU',
  nombre: 'Demo Ciudadano',
  elevada: false,
  segundo_factor: false,
  tiene_efirma: false,
  permisos: ['predio:ver:propios', 'tramite:solicitar:propios'],
}
const enRevision = {
  probada: false,
  tipo_persona: 'fisica',
  estado: 'por_revisar',
  motivo: null,
  documentos: [{ clave: 'INE', nombre: 'Identificación oficial', subido_en: '2026-12-10T10:00:00Z' }],
  datos: datosCuenta,
}
const tramite = (n: number) => ({
  asignado: null,
  clave: '3003900101001001000000',
  direccion: 'Calle Prueba 12',
  devolucion: null,
  mio: null,
  dias_habiles: 10,
  estado: 'en_revision',
  fecha_limite: '2026-12-30',
  fecha_solicitud: '2026-12-09T10:00:00Z',
  folio: `CAT-2026-00012${n}`,
  predio_uuid: null,
  tipo: 'cedula',
  titular: 'DEMO CIU',
})

const validada = { probada: true, tipo_persona: 'fisica', estado: 'validada', motivo: null, documentos: [], datos: datosCuenta }

async function simular(page: Page, sesion: object = ciudadano, identidad: object = enRevision) {
  const pedidas: string[] = []
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 404, contentType: 'application/problem+json', json: { status: 404, title: 'No existe' } }))
  await page.route('**/martin/**', (r) => r.fulfill({ status: 204 }))
  await page.route('**/api/v1/sesiones/actual', (r) => r.fulfill({ json: sesion }))
  await page.route('**/api/v1/cuentas/identidad', (r) => {
    pedidas.push(r.request().url())
    return r.fulfill({ json: identidad })
  })
  await page.route('**/api/v1/tramites/mios?**', (r) => {
    const pagina = Number(new URL(r.request().url()).searchParams.get('pagina'))
    return r.fulfill({ json: { elementos: pagina === 1 ? [1, 2, 3].map(tramite) : [], total: 3 } })
  })
  return pedidas
}

for (const [ruta, nombre] of [['/mis-predios', 'Mis predios'], ['/mis-tramites', 'Mis trámites'], ['/recibos', 'Pagos del predial']]) {
  test(`RF-CTA-16 · sin validar, «${nombre}» pide validar la identidad y lleva a «Mi identidad»`, async ({ page }) => {
    // #958: sin entregar la INE ni siquiera se llega aquí; en revisión, la pantalla pide esperar la validación.
    await simular(page)
    await page.goto('/')
    await page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: nombre }).click()
    await expect(page.getByRole('heading', { name: 'Antes valida tu identidad' })).toBeVisible()
    await expect(page.getByText('Ya recibimos tus documentos. Un Gestor los está revisando')).toBeVisible()
    await page.getByRole('link', { name: 'Ir a Mi identidad' }).click()
    await expect(page).toHaveURL(/\/identidad$/)
    await expect(page.getByRole('heading', { name: 'Mi identidad' })).toBeVisible()
  })
}

test('RF-CTA-16 · «Verificar documento» sigue abierta para una cuenta sin validar', async ({ page }) => {
  await simular(page)
  await page.goto('/verificar')
  await expect(page.getByRole('heading', { name: 'Verificar documento' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Antes valida tu identidad' })).toHaveCount(0)
})

test('#687 · con la identidad en revisión, «Mis trámites» lo dice y lleva a «Mi identidad», que tiene «Regresar»', async ({ page }) => {
  await simular(page)
  await page.goto('/mis-tramites')
  await expect(page.getByText('Ya recibimos tus documentos. Un Gestor los está revisando')).toBeVisible()
  await page.getByRole('link', { name: 'Ir a Mi identidad' }).click()
  await expect(page.getByRole('heading', { name: 'Mi identidad' })).toBeVisible()
  // Ya enviada, la página no vuelve a pedir que valide.
  await expect(page.getByText('Los revisa un Gestor y te avisamos por correo cuando termine.')).toBeVisible()
  await expect(page.getByText('valida tu identidad aquí')).toHaveCount(0)
  await page.getByRole('link', { name: 'Regresar' }).click()
  await expect(page).toHaveURL(/\/mis-tramites/)
})

test('#687 · «Mi identidad» está en el menú y, abierta directo, regresa a «Mis predios» (o al inicio, sin validar)', async ({ page }) => {
  await simular(page)
  await page.goto('/mis-tramites')
  await page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Mi identidad' }).click()
  await expect(page).toHaveURL(/\/identidad$/)
  await page.goto('/identidad')
  await expect(page.getByRole('main').getByRole('link', { name: /^(Regresar|Inicio)$/ })).toHaveAttribute('href', '/')
})

test('#687 · validada, «Mi identidad» abierta directo regresa a «Mis predios»', async ({ page }) => {
  await simular(page, ciudadano, validada)
  await page.goto('/identidad')
  await expect(page.getByRole('main').getByRole('link', { name: /^(Regresar|Mis predios)$/ })).toHaveAttribute('href', '/mis-predios')
})

test('#913 · el inicio muestra los pasos en orden a la cuenta que aún no valida su identidad', async ({ page }) => {
  await simular(page)
  await page.goto('/')
  const pasos = page.getByRole('region', { name: 'Para empezar, sigue estos pasos' })
  await expect(pasos.getByRole('listitem')).toHaveCount(4)
  await expect(pasos.locator('[aria-current="step"]')).toContainText('Un Gestor los revisa y te avisamos por correo')
  await expect(pasos.getByRole('listitem').last()).toContainText('Haz tus trámites')
})

test('#913 · con un documento observado, el paso de la identidad lleva a corregirlo', async ({ page }) => {
  await simular(page, ciudadano, { ...enRevision, estado: 'observada' })
  await page.goto('/')
  const pasos = page.getByRole('region', { name: 'Para empezar, sigue estos pasos' })
  await pasos.getByRole('link', { name: 'Corregir mis documentos' }).click()
  await expect(page).toHaveURL(/\/identidad$/)
})

test('#913 · validada, el inicio ya no muestra los pasos', async ({ page }) => {
  await simular(page, ciudadano, validada)
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Trámites en línea' })).toBeVisible()
  await expect(page.getByRole('region', { name: 'Para empezar, sigue estos pasos' })).toHaveCount(0)
})

test('#687 · el personal no ve «Mi identidad» ni pide el estado de identidad', async ({ page }) => {
  const pedidas = await simular(page, { rol: 'GES', nombre: 'Demo GES', elevada: true, segundo_factor: true, tiene_efirma: false, permisos: ['tramite:ver:todos'] })
  await page.goto('/')
  await expect(page.getByRole('navigation', { name: 'Principal' }).getByRole('link', { name: 'Ir al backoffice' })).toBeVisible()
  await expect(page.getByRole('link', { name: 'Mi identidad' })).toHaveCount(0)
  expect(pedidas).toEqual([])
})

test('#687 · una página fuera de rango en «Mis trámites» lleva a la última válida', async ({ page }) => {
  await simular(page, ciudadano, validada)
  await page.goto('/mis-tramites?pagina=99999')
  await expect(page).toHaveURL(/pagina=1$/)
  await expect(page.getByText('CAT-2026-000121')).toBeVisible()
  await expect(page.getByText('Página 1 de 1')).toBeVisible()
  await expect(page.getByText('Aún no has solicitado trámites.')).toHaveCount(0)
})

test('#919 · «Mi identidad» muestra nombre, CURP, RFC, correo y celular, sin botón de baja de la cuenta', async ({ page }) => {
  await simular(page, ciudadano, { ...validada, datos: { ...datosCuenta, celular_verificado: false } })
  await page.route('**/api/v1/cuentas/actual/solicitud-baja', (r) => r.fulfill({ json: { solicitud: null } }))
  await page.goto('/identidad')
  const datos = page.getByRole('region', { name: 'Demo Ciudadano' })
  await expect(datos.getByRole('definition').first()).toHaveText('XAXA000101HVZXXX00')
  // Sin RFC registrado se dice, en vez de dejar el hueco.
  await expect(datos.getByText('Sin registrar')).toBeVisible()
  const contacto = page.getByRole('region', { name: 'Número de celular y correo electrónico' })
  await expect(contacto.getByText('+52 2290000000')).toBeVisible()
  await expect(contacto.getByText('ciu@demo.catastro.example')).toBeVisible()
  await expect(contacto.getByText('Verificado', { exact: true })).toHaveCount(1)
  await expect(contacto.getByText('Sin verificar')).toHaveCount(0)
  // RF-CTA-14 (15 dic 2026): el ciudadano ya no pide la baja desde el portal; la da el Administrador.
  await expect(page.getByRole('button', { name: /baja/i })).toHaveCount(0)
  await expect(page.getByRole('heading', { name: 'Baja de mi cuenta' })).toHaveCount(0)
})

test('RF-CTA-17 · cambiar el contacto propio conserva el correo hasta confirmar', async ({ page }) => {
  const datos = { ...datosCuenta, correo_pendiente: '' }
  await simular(page, ciudadano, { ...validada, datos })
  await page.route('**/api/v1/cuentas/actual/celular', (r) => {
    expect(r.request().method()).toBe('PUT')
    expect(r.request().postDataJSON()).toEqual({ celular: '9211234567' })
    datos.celular = '+529211234567'
    datos.celular_verificado = false
    return r.fulfill({ status: 204 })
  })
  await page.route('**/api/v1/cuentas/actual/correo', (r) => {
    const cuerpo = r.request().postDataJSON()
    if (cuerpo.contrasena === 'incorrecta') return r.fulfill({
      status: 422,
      json: { type: 'validacion-fallida', title: 'Revisa los datos', status: 422, campos: { contrasena: 'Contraseña incorrecta' } },
    })
    datos.correo_pendiente = cuerpo.correo_nuevo
    return r.fulfill({ status: 202 })
  })
  await page.goto('/identidad')
  await page.getByRole('button', { name: 'Cambiar celular' }).click()
  await page.getByLabel('Celular nuevo').fill('9211234567')
  await page.getByRole('button', { name: 'Guardar', exact: true }).click()
  await expect(page.getByText('+52 9211234567')).toBeVisible()
  await page.getByRole('button', { name: 'Cambiar correo' }).click()
  const nuevo = page.getByLabel('Correo nuevo')
  await nuevo.fill('nuevo@correo.mx')
  await page.getByLabel('Tu contraseña').fill('incorrecta')
  const enviar = page.getByRole('button', { name: 'Enviar enlace' })
  await sinBrincos(page, { nuevo, enviar }, async () => {
    await enviar.click()
    await expect(page.getByText('Contraseña incorrecta')).toBeVisible()
  })
  await page.getByLabel('Tu contraseña').fill('una-contrasena-larga')
  await enviar.click()
  await expect(page.getByText(/Te mandamos un enlace a nuevo@correo.mx/)).toBeVisible()
  await page.getByRole('button', { name: 'Entendido' }).click()
  await expect(page.getByText('Pendiente de confirmar: nuevo@correo.mx')).toBeVisible()
  await expect(page.getByText(datosCuenta.correo)).toBeVisible()
})

test('RF-CTA-17 · el personal ve su contacto sin subir documentos', async ({ page }) => {
  await simular(page, { ...ciudadano, rol: 'GES', segundo_factor: true, permisos: [] }, validada)
  await page.goto('/identidad')
  await expect(page.getByRole('button', { name: 'Cambiar correo' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Cambiar celular' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Documentos' })).toHaveCount(0)
})

test('RF-CTA-17 · el enlace público se envía una vez y avisa si se reutiliza', async ({ page }) => {
  let veces = 0
  await page.route('**/api/v1/**', (r) => r.fulfill({ status: 401 }))
  await page.route('**/api/v1/cuentas/confirmar-correo', (r) => {
    expect(r.request().postDataJSON()).toEqual({ token: 'prueba' })
    return ++veces === 1 ? r.fulfill({ status: 204 }) : r.fulfill({
      status: 422,
      json: { type: 'validacion-fallida', title: 'Revisa los datos', status: 422, campos: { token: 'El enlace ya se usó' } },
    })
  })
  await page.goto('/confirmar-correo?token=prueba')
  await expect(page.getByText('Inicia sesión con el nuevo.')).toBeVisible()
  expect(veces).toBe(1)
  await page.reload()
  await expect(page.getByText('El enlace ya se usó')).toBeVisible()
})
