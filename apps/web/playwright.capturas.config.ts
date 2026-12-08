import { defineConfig, devices } from '@playwright/test'

// Capturas del README contra la app local real (`make capturas`); no es parte de las pruebas ni del CI.
export default defineConfig({
  testDir: 'capturas',
  workers: 1,
  reporter: 'list',
  use: { ...devices['Desktop Chrome'], baseURL: process.env.CAPTURAS_URL ?? 'http://localhost:5173' },
})
