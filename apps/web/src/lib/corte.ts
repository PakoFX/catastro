// Subdivisión: parte los lotes con una línea (con esquinas si hace falta), como tijeras, y une un lote con su vecino: los lotes comparten bordes exactos y suman la madre.
export type Vertice = [number, number];

const EPS = 1e-10;
const EPS_AREA = 1e-14;
const ESCALA = 1e7;

function redondear(p: Vertice): Vertice {
  return [
    Math.round(p[0] * ESCALA) / ESCALA,
    Math.round(p[1] * ESCALA) / ESCALA,
  ];
}

function iguales(a: Vertice, b: Vertice): boolean {
  return a[0] === b[0] && a[1] === b[1];
}

function limpiar(anillo: Vertice[], cerrado = true): Vertice[] {
  const resultado: Vertice[] = [];

  for (const vertice of anillo) {
    const p = redondear(vertice);
    const ultimo = resultado[resultado.length - 1];

    if (!ultimo || !iguales(ultimo, p)) {
      resultado.push(p);
    }
  }

  if (
    cerrado &&
    resultado.length > 1 &&
    iguales(resultado[0]!, resultado[resultado.length - 1]!)
  ) {
    resultado.pop();
  }

  return resultado;
}

// Trasladar el origen reduce la pérdida de precisión.
function area(anillo: Vertice[]): number {
  if (anillo.length < 3) return 0;

  const [x0, y0] = anillo[0]!;
  let suma = 0;

  for (let i = 1; i < anillo.length - 1; i++) {
    const a = anillo[i]!;
    const b = anillo[i + 1]!;

    suma +=
      (a[0] - x0) * (b[1] - y0) -
      (b[0] - x0) * (a[1] - y0);
  }

  return Math.abs(suma) / 2;
}

function puntoInterior(p: Vertice, anillo: Vertice[]): boolean {
  let dentro = false;

  for (let i = 0; i < anillo.length; i++) {
    const a = anillo[i]!;
    const b = anillo[(i + 1) % anillo.length]!;

    if ((a[1] > p[1]) !== (b[1] > p[1])) {
      const x =
        a[0] + ((p[1] - a[1]) * (b[0] - a[0])) / (b[1] - a[1]);

      if (p[0] < x) dentro = !dentro;
    }
  }

  return dentro;
}

function longitud(a: Vertice, b: Vertice): number {
  return Math.hypot(b[0] - a[0], b[1] - a[1]);
}

function distancia(a: Vertice, b: Vertice, p: Vertice): number {
  const d =
    ((b[0] - a[0]) * (p[1] - a[1]) -
      (b[1] - a[1]) * (p[0] - a[0])) /
    longitud(a, b);

  return Math.abs(d) <= EPS ? 0 : d;
}

type Contacto = {
  t: number;
  u: number;
  punto: Vertice;
};

// t recorre AB (línea) y u recorre CD (borde).
function interseccion(
  a: Vertice,
  b: Vertice,
  c: Vertice,
  d: Vertice,
): Contacto | "solape" | null {
  const dc = distancia(a, b, c);
  const dd = distancia(a, b, d);

  if (dc * dd > 0) return null;

  const l = longitud(a, b);

  const proyectar = (p: Vertice) =>
    ((p[0] - a[0]) * (b[0] - a[0]) +
      (p[1] - a[1]) * (b[1] - a[1])) /
    l;

  if (dc === 0 && dd === 0) {
    const x = proyectar(c);
    const y = proyectar(d);
    const inicio = Math.max(0, Math.min(x, y));
    const fin = Math.min(l, Math.max(x, y));

    if (fin < inicio - EPS) return null;
    if (fin > inicio + EPS) return "solape";

    const t = inicio <= EPS ? 0 : 1;
    const u = Math.abs(x - t * l) <= EPS ? 0 : 1;

    return { t, u, punto: u === 0 ? c : d };
  }

  const u = dc / (dc - dd);
  let punto: Vertice;

  if (u === 0 || u === 1) {
    punto = u === 0 ? c : d;
  } else {
    // Calcular el mismo punto aunque dos lotes recorran CD al revés.
    const origen = dc < 0 ? c : d;
    const fin = dc < 0 ? d : c;
    const f = dc < 0 ? u : dd / (dd - dc);

    punto = [
      origen[0] + f * (fin[0] - origen[0]),
      origen[1] + f * (fin[1] - origen[1]),
    ];
  }

  // Proyectar el propio vértice da el mismo t en sus dos aristas.
  const s = proyectar(punto);

  if (s < -EPS || s > l + EPS) return null;

  const t = s <= EPS ? 0 : s >= l - EPS ? 1 : s / l;

  return { t, u, punto };
}

function esSimple(tramo: Vertice[]): boolean {
  for (let i = 0; i + 1 < tramo.length; i++) {
    for (let j = i + 1; j + 1 < tramo.length; j++) {
      const contacto = interseccion(
        tramo[i]!,
        tramo[i + 1]!,
        tramo[j]!,
        tramo[j + 1]!,
      );

      // Dos segmentos consecutivos pueden compartir su extremo,
      // pero no retroceder sobre el mismo recorrido.
      if (contacto && (j > i + 1 || contacto === "solape")) {
        return false;
      }
    }
  }

  return true;
}

function medioDentro(
  a: Vertice,
  b: Vertice,
  lote: Vertice[],
): boolean {
  return puntoInterior(
    [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2],
    lote,
  );
}

function partirLote(
  lote: Vertice[],
  linea: Vertice[],
): [Vertice[], Vertice[]] | null {
  const n = lote.length;
  if (n < 3) return null;

  // Las partes enteras indican el índice inicial de cada segmento.
  const cruces: Contacto[] = [];

  for (let i = 0; i + 1 < linea.length; i++) {
    const a = linea[i]!;
    const b = linea[i + 1]!;

    for (let j = 0; j < n; j++) {
      const contacto = interseccion(
        a,
        b,
        lote[j]!,
        lote[(j + 1) % n]!,
      );

      if (contacto === "solape") return null;
      if (!contacto) continue;

      const t = i + contacto.t;
      const u = (j + contacto.u) % n;

      // Un vértice del lote o de la polilínea puede aparecer
      // en dos segmentos consecutivos.
      if (cruces.some((c) => c.t === t)) continue;

      // En un extremo de la línea no hay tramo exterior
      // para comprobar la tangencia.
      if (
        (t === 0 || t === linea.length - 1) &&
        Number.isInteger(u)
      ) {
        const antes = distancia(a, b, lote[(u + n - 1) % n]!);
        const despues = distancia(a, b, lote[(u + 1) % n]!);

        if (antes * despues >= 0) return null;
      }

      cruces.push({ t, u, punto: contacto.punto });

      if (cruces.length > 2) return null;
    }
  }

  if (cruces.length !== 2) return null;

  cruces.sort((a, b) => a.t - b.t);

  const entrada = cruces[0]!;
  const salida = cruces[1]!;

  if (iguales(redondear(entrada.punto), redondear(salida.punto))) {
    return null;
  }

  // Los tramos anteriores y posteriores deben quedar fuera.
  // Esto descarta tangencias en las esquinas de la polilínea.
  const anterior = linea[Math.ceil(entrada.t) - 1];
  const siguiente = linea[Math.floor(salida.t) + 1];

  if (anterior && medioDentro(anterior, entrada.punto, lote)) {
    return null;
  }

  if (siguiente && medioDentro(salida.punto, siguiente, lote)) {
    return null;
  }

  const tramo = [
    entrada.punto,
    ...linea.slice(Math.floor(entrada.t) + 1, Math.ceil(salida.t)),
    salida.punto,
  ];

  // Sin más contactos con el borde, basta un punto por segmento.
  for (let i = 1; i < tramo.length; i++) {
    if (!medioDentro(tramo[i - 1]!, tramo[i]!, lote)) {
      return null;
    }
  }

  if (!esSimple(tramo)) return null;

  const corte = limpiar(tramo, false);

  if (!esSimple(corte)) return null;

  // Orientar el corte según el orden de los cruces en el borde.
  if (entrada.u > salida.u) corte.reverse();

  const desde = Math.min(entrada.u, salida.u);
  const hasta = Math.max(entrada.u, salida.u);

  // El recorrido que pasa por el vértice 0 va primero.
  const primero = limpiar([
    ...corte,
    ...lote.slice(Math.floor(hasta) + 1),
    ...lote.slice(0, Math.ceil(desde)),
  ]);

  const segundo = limpiar([
    ...corte.reverse(),
    ...lote.slice(Math.floor(desde) + 1, Math.ceil(hasta)),
  ]);

  const a = area(primero);
  const b = area(segundo);

  if (a <= EPS_AREA || b <= EPS_AREA) return null;

  // El redondeo puede desplazar los cruces sobre aristas oblicuas.
  const perimetro = lote.reduce(
    (s, p, i) => s + longitud(p, lote[(i + 1) % n]!),
    0,
  );

  if (Math.abs(a + b - area(lote)) > perimetro / ESCALA) {
    return null;
  }

  return [primero, segundo];
}

export function cortarLotes(
  lotes: Vertice[][],
  linea: Vertice[],
): { lotes: Vertice[][]; cortados: number } {
  if (!linea.some((p, i) => i > 0 && longitud(linea[i - 1]!, p) > EPS)) {
    return { lotes, cortados: 0 };
  }

  const puntos: Vertice[] = [];

  for (const p of linea) {
    if (!puntos.length || longitud(puntos[puntos.length - 1]!, p) > EPS) {
      puntos.push(p);
    }
  }

  if (puntos.length < 2) return { lotes, cortados: 0 };

  const resultado: Vertice[][] = [];
  let cortados = 0;

  for (const lote of lotes) {
    const borde = lote.filter(
      (p, i) => longitud(p, lote[(i + 1) % lote.length]!) > EPS,
    );

    const partes = partirLote(borde, puntos);

    if (partes) {
      resultado.push(...partes);
      cortados++;
    } else {
      resultado.push(lote);
    }
  }

  return {
    lotes: cortados === 0 ? lotes : resultado,
    cortados,
  };
}

// Subdivide cada arista en el orden en que se recorre, incluido el cierre.
function insertarVertices(anillo: Vertice[], otro: Vertice[]): Vertice[] {
  const resultado: Vertice[] = [];

  for (let i = 0; i < anillo.length; i++) {
    const a = anillo[i]!;
    const b = anillo[(i + 1) % anillo.length]!;
    const dx = b[0] - a[0];
    const dy = b[1] - a[1];
    const interiores: { punto: Vertice; t: number }[] = [];

    for (const punto of otro) {
      if (iguales(a, punto) || iguales(b, punto)) continue;
      if (Math.abs(distancia(a, b, punto)) > 1e-9) continue;

      const t = (punto[0] - a[0]) * dx + (punto[1] - a[1]) * dy;
      if (t > 0 && t < dx * dx + dy * dy) {
        interiores.push({ punto, t });
      }
    }

    resultado.push(a);
    interiores.sort((u, v) => u.t - v.t);
    for (const { punto } of interiores) resultado.push(punto);
  }

  return resultado;
}

function claveArista(anillo: Vertice[], i: number): string {
  const a = anillo[i]!.join(",");
  const b = anillo[(i + 1) % anillo.length]!.join(",");
  return a < b ? `${a}|${b}` : `${b}|${a}`;
}

// Devuelve el recorrido exterior con los dos extremos de la cadena común.
function exterior(anillo: Vertice[], comunes: Set<string>): Vertice[] | null {
  const n = anillo.length;
  const compartida = anillo.map((_, i) => comunes.has(claveArista(anillo, i)));
  const inicio = compartida.findIndex(
    (actual, i) => !actual && compartida[(i + n - 1) % n],
  );
  if (inicio < 0) return null;

  const arco = [anillo[inicio]!];
  for (let j = 0; j < n - comunes.size; j++) {
    const i = (inicio + j) % n;
    // Dos cadenas separadas no dejan un único contorno simple.
    if (compartida[i]) return null;
    arco.push(anillo[(i + 1) % n]!);
  }

  return arco;
}

function enRejilla([x, y]: Vertice): Vertice {
  return [Math.round(x * ESCALA), Math.round(y * ESCALA)];
}

function simplificar(anillo: Vertice[]): Vertice[] {
  const puntos = anillo.map(enRejilla);
  const n = puntos.length;

  return anillo.filter((_, i) => {
    const a = puntos[(i + n - 1) % n]!;
    const b = puntos[i]!;
    const c = puntos[(i + 1) % n]!;
    const dx = b[0] - a[0];
    const dy = b[1] - a[1];
    const ex = c[0] - b[0];
    const ey = c[1] - b[1];

    return (
      !Number.isSafeInteger(dx * ey) ||
      dx * ey !== dy * ex ||
      dx * ex + dy * ey <= 0
    );
  });
}

function anilloSimple(anillo: Vertice[]): boolean {
  const n = anillo.length;
  if (n < 3 || !esSimple(anillo)) return false;

  // esSimple comprueba un tramo abierto. Falta la arista de cierre.
  for (let i = 0; i < n - 1; i++) {
    const contacto = interseccion(
      anillo[n - 1]!,
      anillo[0]!,
      anillo[i]!,
      anillo[i + 1]!,
    );
    if (contacto === "solape" || (contacto && i > 0 && i < n - 2)) {
      return false;
    }
  }

  return true;
}

/** Une el lote `i` con el vecino que comparte más borde. null si no comparte borde con ninguno. */
export function unirConVecino(
  lotes: Vertice[][],
  i: number,
): { lotes: Vertice[][]; con: number } | null {
  if (!Number.isInteger(i) || i < 0 || i >= lotes.length) return null;

  const lote = limpiar(lotes[i]!);
  if (lote.length < 3) return null;

  let con = -1;
  let mayor = 0;
  let unido: Vertice[] = [];

  for (let j = 0; j < lotes.length; j++) {
    if (j === i) continue;
    const vecino = limpiar(lotes[j]!);
    if (vecino.length < 3) continue;

    const a = insertarVertices(lote, vecino);
    const b = insertarVertices(vecino, lote);
    const aristas = new Set(a.map((_, k) => claveArista(a, k)));
    const comunes = new Set<string>();
    let total = 0;

    for (let k = 0; k < b.length; k++) {
      const clave = claveArista(b, k);
      if (!aristas.has(clave)) continue;

      comunes.add(clave);
      // Medir en unidades de la rejilla evita sesgar empates por la posición.
      total += longitud(
        enRejilla(b[k]!),
        enRejilla(b[(k + 1) % b.length]!),
      );
    }

    if (total <= mayor) continue;

    const primero = exterior(b, comunes);
    const segundo = exterior(a, comunes);
    if (!primero || !segundo) continue;

    if (iguales(primero[0]!, segundo[0]!)) segundo.reverse();

    const contorno = simplificar([...primero, ...segundo.slice(1, -1)]);
    if (!anilloSimple(contorno)) continue;
    if (Math.abs(area(contorno) - area(lote) - area(vecino)) > 1e-12) continue;

    con = j;
    mayor = total;
    unido = contorno;
  }

  if (con < 0) return null;

  const resultado = lotes.slice();
  resultado[con] = unido;
  resultado.splice(i, 1);

  return { lotes: resultado, con };
}
