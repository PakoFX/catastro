import { defineConfig, devices } from '@playwright/test'

// Pruebas de pantalla con el API simulado (`page.route`): no necesitan base ni Openpay.
export default defineConfig({
  testDir: 'e2e',
  fullyParallel: true,
  // El runner del CI tiene 4 CPU y Playwright usa la mitad por omisión. Con 3, cada parte termina antes sin ahogar el
  // dibujo por software del mapa en teléfono (#484).
  workers: process.env.CI ? 3 : undefined,
  reporter: 'list',
  use: { baseURL: 'http://localhost:5174', trace: 'retain-on-failure' },
  projects: [
    { name: 'escritorio', use: { ...devices['Desktop Chrome'] } },
    // #484: en teléfono el mapa se dibuja por software y, con varios navegadores en paralelo (CI), un redibujo tarda
    // varios segundos: las aserciones esperan hasta 15 s en vez de 5.
    { name: 'telefono', use: { ...devices['Pixel 7'] }, expect: { timeout: 15_000 } },
  ],
  webServer: {
    // En el CI se prueba el build (un archivo por ruta, ya minificado): cada contexto nuevo de Playwright carga unos
    // cuantos archivos en vez de los cientos de módulos sueltos del servidor de desarrollo. En local se usa el de
    // desarrollo para no compilar en cada corrida. `vite preview` usa el mismo proxy que `server.proxy`.
    command: process.env.CI
      ? 'bun x vite build --logLevel warn && bun x vite preview --port 5174 --strictPort'
      : 'bun x vite --port 5174 --strictPort',
    // El build tarda unos segundos más que levantar el de desarrollo.
    timeout: 180_000,
    url: 'http://localhost:5174',
    reuseExistingServer: !process.env.CI,
    env: {
      // Puerto 9 (discard): cerrado. Sin API ni Martin, como en el CI; antes, en local, la prueba recibía lo que
      // hubiera en el 8080 (la API de desarrollo u otro programa) y KAT-13 fallaba solo en algunas máquinas.
      PROXY_API: 'http://127.0.0.1:9',
      PROXY_MARTIN: 'http://127.0.0.1:9',
      VITE_OPENPAY_MERCHANT_ID: 'mprueba0000000000000',
      VITE_OPENPAY_PUBLIC_KEY: 'pk_prueba00000000000000000000000',
    },
  },
})
