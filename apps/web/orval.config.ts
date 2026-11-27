import { defineConfig } from 'orval'

// `bun run api:generar`: hooks de TanStack Query + esquemas Zod desde el contrato
// docs/api/openapi.json (una prueba exige que la API coincida con él). Lo de
// src/lib/api/{endpoints,modelos} NO se edita a mano.
export default defineConfig({
  catastro: {
    input: '../../docs/api/openapi.json',
    output: {
      mode: 'tags-split',
      target: 'src/lib/api/endpoints',
      schemas: { path: 'src/lib/api/modelos', type: 'zod' },
      client: 'react-query',
      httpClient: 'fetch',
      clean: true,
      baseUrl: { runtime: 'entorno.VITE_API_URL', imports: [{ name: 'entorno', importPath: '@/lib/entorno' }] },
      override: {
        fetch: {
          // Cada respuesta se valida con su esquema Zod en la frontera.
          runtimeValidation: true,
          // Un 4xx/5xx lanza (status + problem+json en `info`); ver interpretarError.
          forceSuccessResponse: true,
        },
      },
    },
  },
})
