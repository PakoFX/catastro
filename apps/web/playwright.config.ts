import { defineConfig, devices } from '@playwright/test'

// Pruebas de pantalla con el API simulado (`page.route`): no necesitan base ni Openpay.
export default defineConfig({
  testDir: 'e2e',
  fullyParallel: true,
  reporter: 'list',
  use: { baseURL: 'http://localhost:5174', trace: 'retain-on-failure' },
  projects: [
    { name: 'escritorio', use: { ...devices['Desktop Chrome'] } },
    { name: 'telefono', use: { ...devices['Pixel 7'] } },
  ],
  webServer: {
    command: 'bun x vite --port 5174 --strictPort',
    url: 'http://localhost:5174',
    reuseExistingServer: !process.env.CI,
    env: {
      VITE_OPENPAY_MERCHANT_ID: 'mprueba0000000000000',
      VITE_OPENPAY_PUBLIC_KEY: 'pk_prueba00000000000000000000000',
    },
  },
})
