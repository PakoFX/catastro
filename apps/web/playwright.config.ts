import { defineConfig, devices } from '@playwright/test'

// Pruebas de pantalla con el API simulado (`page.route`): no necesitan base ni Openpay.
export default defineConfig({
  testDir: 'e2e',
  fullyParallel: true,
  reporter: 'list',
  use: { baseURL: 'http://localhost:5174', trace: 'retain-on-failure' },
  projects: [
    { name: 'escritorio', use: { ...devices['Desktop Chrome'] } },
    // #484: en teléfono el mapa se dibuja por software y, con varios navegadores en paralelo (CI), un redibujo tarda
    // varios segundos: las aserciones esperan hasta 15 s en vez de 5.
    { name: 'telefono', use: { ...devices['Pixel 7'] }, expect: { timeout: 15_000 } },
  ],
  webServer: {
    command: 'bun x vite --port 5174 --strictPort',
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
