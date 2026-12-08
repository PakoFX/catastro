// Pruebas de carga del Catastro (ERS §10.2 y §10.4).
// Se corre con `make estres PERFIL=<perfil> AMBIENTE=<ambiente>`.
//   PERFIL: humo | carga | estres | pico | resistencia
//   BASE_URL: la pone el Makefile según el ambiente.
//
// Mezcla de §10.4: 70 % mapa (teselas), 20 % consultas (ficha del predio y verificador público)
// y 10 % trámites (lista de trámites). Todo es lectura: la prueba no crea trámites ni pagos.
//
// Sesión: se inicia una sola vez en setup() y la comparten todos los usuarios virtuales.
//   K6_CORREO / K6_CONTRASENA: cuenta con la que se entra. Por omisión, el ciudadano demo
//     (`ciu@demo.catastro.example` con `DEMO_CONTRASENA` o la contraseña demo). Con el ciudadano,
//     RLS filtra las teselas a sus predios; para medir teselas llenas usa una cuenta del personal.
//   K6_TOTP: secreto base32 del TOTP de esa cuenta. Hace falta con el personal (segundo factor).
//   K6_DOCUMENTO: uuid de un documento emitido para el verificador. Sin él se piden uuid al azar
//     (responden 404, que también cuenta como respuesta correcta).
//
// Ráfaga de webhooks (§10.4): solo con K6_WEBHOOKS=1 y OPENPAY_WEBHOOK_USER/PASSWORD del ambiente.
//   500 eventos por minuto, 20 % repetidos. Escribe en la base: cada evento nuevo queda en la bandeja
//   de webhooks (`pagos.webhook_evento`) y encola una re-consulta; como el cargo no es nuestro, el worker
//   lo cierra como «pago desconocido» sin llamar a Openpay. En `humo` van 20 por minuto.
//   Mide la respuesta del webhook y que los repetidos no fallen. NO prueba «cero recibos duplicados» (§10.4):
//   eso pide cargos reales de órdenes abiertas y contar recibos al final.
import http from 'k6/http';
import crypto from 'k6/crypto';
import encoding from 'k6/encoding';
import { check, group, fail } from 'k6';

const BASE_URL = __ENV.BASE_URL || 'http://localhost:8080';
const API = `${BASE_URL}/api/v1`;
const PERFIL = __ENV.PERFIL || 'humo';
const CORREO = __ENV.K6_CORREO || 'ciu@demo.catastro.example';
const CONTRASENA = __ENV.K6_CONTRASENA || __ENV.DEMO_CONTRASENA || 'demo-catastro-2026';
const WEBHOOKS = __ENV.K6_WEBHOOKS === '1';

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

function duracionTotal(p) {
  if (p.duration) return p.duration;
  const s = p.stages.reduce((t, e) => t + segundos(e.duration), 0);
  return `${s}s`;
}

function segundos(d) {
  const m = /^(\d+)(s|m|h)$/.exec(d);
  return Number(m[1]) * { s: 1, m: 60, h: 3600 }[m[2]];
}

const ejecutor = perfiles[PERFIL].duration
  ? { executor: 'constant-vus', vus: perfiles[PERFIL].vus, duration: perfiles[PERFIL].duration }
  : { executor: 'ramping-vus', startVUs: 0, stages: perfiles[PERFIL].stages };

const escenariosK6 = { usuarios: { ...ejecutor, exec: 'usuarios' } };
if (WEBHOOKS) {
  escenariosK6.webhooks = {
    executor: 'constant-arrival-rate',
    rate: PERFIL === 'humo' ? 20 : 500,
    timeUnit: '1m',
    duration: duracionTotal(perfiles[PERFIL]),
    preAllocatedVUs: 20,
    maxVUs: 100,
    exec: 'webhook',
  };
}

export const options = {
  scenarios: escenariosK6,
  thresholds: {
    // ERS §10.2.
    'http_req_duration{tipo:tesela}': ['p(95)<150', 'p(99)<400'],
    'http_req_duration{tipo:lectura}': ['p(95)<200', 'p(99)<500'],
    'http_req_duration{tipo:webhook}': ['p(95)<100', 'p(99)<250'],
    'http_req_failed{tipo:webhook}': ['rate==0'],
    // Errores por tipo (sin contar las sondas de setup()); en el pico se toleran hasta 2 %.
    'http_req_failed{tipo:tesela}': [PERFIL === 'pico' ? 'rate<0.02' : 'rate<0.005'],
    'http_req_failed{tipo:lectura}': [PERFIL === 'pico' ? 'rate<0.02' : 'rate<0.005'],
    // Ninguna tesela > 500 KB (§10.4, barrido de teselas).
    'checks{revision:tamano}': ['rate==1'],
  },
};
if (WEBHOOKS) options.thresholds['dropped_iterations{scenario:webhooks}'] = ['count==0'];

// ---------------------------------------------------------------------
//  Sesión
// ---------------------------------------------------------------------

// RFC 6238: código de 6 dígitos con HMAC-SHA1 y pasos de 30 s.
function codigoTotp(secretoBase32) {
  const alfabeto = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  const limpio = secretoBase32.replace(/\s/g, '').replace(/=+$/, '').toUpperCase();
  if (!/^[A-Z2-7]+$/.test(limpio)) throw new Error('K6_TOTP no es base32 válido');
  let bits = '';
  for (const c of limpio) bits += alfabeto.indexOf(c).toString(2).padStart(5, '0');
  const llave = new Uint8Array(Math.floor(bits.length / 8));
  for (let i = 0; i < llave.length; i++) llave[i] = parseInt(bits.slice(i * 8, i * 8 + 8), 2);
  const paso = Math.floor(Date.now() / 1000 / 30);
  const mensaje = new Uint8Array(8);
  for (let i = 7, v = paso; i >= 0; i--, v = Math.floor(v / 256)) mensaje[i] = v % 256;
  const hex = crypto.hmac('sha1', llave.buffer, mensaje.buffer, 'hex');
  const desplazamiento = parseInt(hex.slice(-1), 16);
  const numero = parseInt(hex.slice(desplazamiento * 2, desplazamiento * 2 + 8), 16) & 0x7fffffff;
  return String(numero % 1_000_000).padStart(6, '0');
}

function json(params = {}) {
  return { ...params, headers: { 'Content-Type': 'application/json', ...(params.headers || {}) } };
}

export function setup() {
  const r = http.post(`${API}/sesiones`, JSON.stringify({ correo: CORREO, contrasena: CONTRASENA }), json({ tags: { tipo: 'setup' } }));
  if (r.status < 200 || r.status >= 300) fail(`No se pudo iniciar sesión con ${CORREO}: HTTP ${r.status} ${r.body}`);
  const cookie = r.cookies.catastro_sesion && r.cookies.catastro_sesion[0];
  if (!cookie) fail('El inicio de sesión no devolvió la cookie catastro_sesion');
  const sesion = `catastro_sesion=${cookie.value}`;
  const conSesion = (extra = {}) => ({ ...extra, headers: { Cookie: sesion, ...(extra.headers || {}) } });

  if (__ENV.K6_TOTP) {
    const f = http.post(`${API}/sesiones/actual/segundo-factor`, JSON.stringify({ codigo: codigoTotp(__ENV.K6_TOTP) }), json(conSesion({ tags: { tipo: 'setup' } })));
    if (f.status >= 300) fail(`El segundo factor no pasó: HTTP ${f.status} ${f.body}`);
  }

  const colonias = http.get(`${API}/colonias`, { tags: { tipo: 'setup' } }).json();
  if (!Array.isArray(colonias) || colonias.length === 0) fail('No hay colonias: carga la cartografía con `make datos`');

  // Predios para la ficha: los propios; si la cuenta no tiene, los primeros de la búsqueda del personal.
  let predios = http.get(`${API}/predios/mios`, conSesion({ tags: { tipo: 'setup' } }));
  let uuids = predios.status === 200 ? predios.json().map((p) => p.uuid) : [];
  if (uuids.length === 0) {
    predios = http.get(`${API}/predios?por_pagina=50`, conSesion({ tags: { tipo: 'setup' } }));
    if (predios.status === 200) uuids = (predios.json().elementos || []).map((p) => p.uuid);
  }
  if (uuids.length === 0) fail(`La cuenta ${CORREO} no ve ningún predio`);

  // Trámites: los propios (ciudadano) o la bandeja (personal), lo que la cuenta pueda ver.
  const tramites = http.get(`${API}/tramites/mios`, conSesion({ tags: { tipo: 'setup' } })).status === 200 ? '/tramites/mios' : '/tramites?por_pagina=20';

  return { sesion, cajas: colonias.map((c) => c.bbox), uuids, tramites };
}

// ---------------------------------------------------------------------
//  Escenarios de usuario
// ---------------------------------------------------------------------

const azar = (lista) => lista[Math.floor(Math.random() * lista.length)];

// Las coordenadas se acotan a 0..2^z-2 para que los vecinos (+1) sigan dentro del mundo.
function tesela(lon, lat, z) {
  const n = 2 ** z;
  const acotar = (v) => Math.min(Math.max(v, 0), n - 2);
  const rad = (Math.min(Math.max(lat, -85.0511), 85.0511) * Math.PI) / 180;
  const x = acotar(Math.floor(((lon + 180) / 360) * n));
  const y = acotar(Math.floor(((1 - Math.log(Math.tan(rad) + 1 / Math.cos(rad)) / Math.PI) / 2) * n));
  return { z, x, y };
}

function uuidAlAzar() {
  const h = crypto.randomBytes(16);
  const b = new Uint8Array(h);
  b[6] = (b[6] & 0x0f) | 0x40;
  b[8] = (b[8] & 0x3f) | 0x80;
  const s = Array.from(b, (v) => v.toString(16).padStart(2, '0')).join('');
  return `${s.slice(0, 8)}-${s.slice(8, 12)}-${s.slice(12, 16)}-${s.slice(16, 20)}-${s.slice(20)}`;
}

const escenarios = [
  // Mapa (70 %): un recorrido de 4 teselas vecinas en una colonia al azar, de z15 a z17.
  [70, (d) => group('mapa', () => {
    const [oeste, sur, este, norte] = azar(d.cajas);
    const lon = oeste + Math.random() * (este - oeste);
    const lat = sur + Math.random() * (norte - sur);
    const { z, x, y } = tesela(lon, lat, 15 + Math.floor(Math.random() * 3));
    const fondo = Math.random() < 0.5 ? 'plano' : 'satelital';
    const peticiones = [[0, 0], [1, 0], [0, 1], [1, 1]].map(([dx, dy]) => ({
      method: 'GET',
      url: `${API}/tiles/predios/${z}/${x + dx}/${y + dy}?fondo=${fondo}`,
      params: { headers: { Cookie: d.sesion }, tags: { tipo: 'tesela', name: 'tesela' }, responseType: 'binary', responseCallback: http.expectedStatuses(200, 204) },
    }));
    for (const r of http.batch(peticiones)) {
      check(r, { 'tesela 200/204': (x) => x.status === 200 || x.status === 204 });
      check(r, { 'tesela < 500 KB': (x) => (x.body ? x.body.byteLength : 0) < 500 * 1024 }, { revision: 'tamano' });
    }
  })],

  // Consultas (15 %): ficha de un predio que la cuenta puede ver.
  [15, (d) => group('ficha', () => {
    const r = http.get(`${API}/predios/${azar(d.uuids)}`, { headers: { Cookie: d.sesion }, tags: { tipo: 'lectura', name: 'ficha' } });
    check(r, { 'ficha 200': (x) => x.status === 200 });
  })],

  // Consultas (5 %): verificador público, sin sesión. Con K6_DOCUMENTO se exige 200; con un uuid al azar, 404.
  [5, () => group('verificador', () => {
    const real = Boolean(__ENV.K6_DOCUMENTO);
    const esperado = real ? 200 : 404;
    const r = http.get(`${API}/verificar/${real ? __ENV.K6_DOCUMENTO : uuidAlAzar()}`, {
      tags: { tipo: 'lectura', name: 'verificador' },
      responseCallback: http.expectedStatuses(esperado),
    });
    check(r, { [`verificador ${esperado}`]: (x) => x.status === esperado });
  })],

  // Trámites (10 %): mis trámites (ciudadano) o la bandeja (personal).
  [10, (d) => group('tramites', () => {
    const r = http.get(`${API}${d.tramites}`, { headers: { Cookie: d.sesion }, tags: { tipo: 'lectura', name: 'tramites' } });
    check(r, { 'trámites 200': (x) => x.status === 200 });
  })],
];

const total = escenarios.reduce((s, [p]) => s + p, 0);

export function usuarios(d) {
  let r = Math.random() * total;
  for (const [peso, ejecutar] of escenarios) {
    if ((r -= peso) <= 0) return ejecutar(d);
  }
}

// ---------------------------------------------------------------------
//  Ráfaga de webhooks de Openpay (§10.4)
// ---------------------------------------------------------------------

const autorizacion = `Basic ${encoding.b64encode(`${__ENV.OPENPAY_WEBHOOK_USER || ''}:${__ENV.OPENPAY_WEBHOOK_PASSWORD || ''}`)}`;
let ultimoCargo = null;

export function webhook() {
  // 20 % repite el último cargo de este VU: la API debe aceptarlo sin encolarlo otra vez.
  const repetido = ultimoCargo !== null && Math.random() < 0.2;
  const cargo = repetido ? ultimoCargo : `k6${uuidAlAzar().replace(/-/g, '').slice(0, 18)}`;
  ultimoCargo = cargo;
  const cuerpo = JSON.stringify({ type: 'charge.succeeded', event_date: new Date().toISOString(), transaction: { id: cargo, status: 'completed' } });
  const r = http.post(`${API}/openpay/webhook`, cuerpo, {
    headers: { 'Content-Type': 'application/json', Authorization: autorizacion },
    tags: { tipo: 'webhook', name: repetido ? 'webhook repetido' : 'webhook nuevo' },
  });
  check(r, { 'webhook 200': (x) => x.status === 200 });
}
