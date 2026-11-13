// Pruebas de carga del Catastro (ERS §10.2 y §10.4).
// Se corre con `make estres PERFIL=<perfil> AMBIENTE=<ambiente>`.
//   PERFIL: humo | carga | estres | pico | resistencia
//   BASE_URL: la pone el Makefile según el ambiente.
// Cada endpoint nuevo se agrega a `escenarios` con su peso y su umbral de §10.2.
import http from 'k6/http';
import { check, group } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';
const PERFIL = __ENV.PERFIL || 'humo';

const perfiles = {
  humo: { vus: 5, duration: '30s' },
  carga: { stages: [{ duration: '2m', target: 200 }, { duration: '30m', target: 200 }, { duration: '2m', target: 0 }] },
  // +50 VUs cada 2 min hasta romper; luego baja para ver que se recupera solo.
  estres: {
    stages: [
      ...Array.from({ length: 20 }, (_, i) => ({ duration: '2m', target: 50 * (i + 1) })),
      { duration: '5m', target: 0 },
    ],
  },
  pico: { stages: [{ duration: '30s', target: 1000 }, { duration: '2m', target: 1000 }, { duration: '30s', target: 0 }] },
  resistencia: { stages: [{ duration: '5m', target: 120 }, { duration: '4h', target: 120 }, { duration: '5m', target: 0 }] },
};

if (!perfiles[PERFIL]) throw new Error(`PERFIL desconocido: ${PERFIL}. Usa: ${Object.keys(perfiles).join(', ')}`);

export const options = {
  ...perfiles[PERFIL],
  thresholds: {
    // Lectura de la API (ERS §10.2): p95 < 200 ms, p99 < 500 ms, errores < 0.5 %.
    'http_req_duration{tipo:lectura}': ['p(95)<200', 'p(99)<500'],
    http_req_failed: [PERFIL === 'pico' ? 'rate<0.02' : 'rate<0.005'],
  },
};

// [peso, función]. Hoy solo existe salud; se suman mapa (70 %), consultas (20 %) y trámites (10 %).
const escenarios = [
  [1, () => group('salud', () => {
    const r = http.get(`${BASE_URL}/api/v1/salud/lista`, { tags: { tipo: 'lectura' } });
    check(r, { 'salud 200': (x) => x.status === 200 });
  })],
];

const total = escenarios.reduce((s, [p]) => s + p, 0);

export default function () {
  let r = Math.random() * total;
  for (const [peso, ejecutar] of escenarios) {
    if ((r -= peso) <= 0) return ejecutar();
  }
}
