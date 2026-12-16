import { describe, expect, test } from "bun:test";
import { cortarLotes, unirConVecino, type Vertice } from "./corte";

// Cada unidad equivale a 0.0001 grados.
// El cuadrado de 4 × 4 está centrado en [-94.476, 18.1497].
function p(x: number, y: number): Vertice {
  return [
    Math.round((-94.4762 + x * 0.0001) * 1e7) / 1e7,
    Math.round((18.1495 + y * 0.0001) * 1e7) / 1e7,
  ];
}

const cuadrado: Vertice[] = [
  p(0, 0),
  p(4, 0),
  p(4, 4),
  p(0, 4),
];

const contiguo: Vertice[] = [
  p(4, 0),
  p(8, 0),
  p(8, 4),
  p(4, 4),
];

const poligonoL: Vertice[] = [
  p(0, 0),
  p(4, 0),
  p(4, 1),
  p(1, 1),
  p(1, 4),
  p(0, 4),
];

function area(anillo: Vertice[]): number {
  if (anillo.length < 3) return 0;

  const [x0, y0] = anillo[0]!;
  let suma = 0;

  for (let i = 0; i < anillo.length; i++) {
    const a = anillo[i]!;
    const b = anillo[(i + 1) % anillo.length]!;

    suma +=
      (a[0] - x0) * (b[1] - y0) -
      (b[0] - x0) * (a[1] - y0);
  }

  return Math.abs(suma) / 2;
}

function esperarArea(actual: number, esperada: number): void {
  expect(Math.abs(actual - esperada)).toBeLessThanOrEqual(1e-12);
}

function compartidos(a: Vertice[], b: Vertice[]): Vertice[] {
  return a.filter((v) =>
    b.some((w) => v[0] === w[0] && v[1] === w[1]),
  );
}

function verificarAnillo(anillo: Vertice[]): void {
  expect(anillo.length).toBeGreaterThanOrEqual(3);
  expect(area(anillo)).toBeGreaterThan(0);

  for (let i = 0; i < anillo.length; i++) {
    const actual = anillo[i]!;
    const siguiente = anillo[(i + 1) % anillo.length]!;

    expect(actual).not.toEqual(siguiente);
    expect(actual[0]).toBe(Math.round(actual[0] * 1e7) / 1e7);
    expect(actual[1]).toBe(Math.round(actual[1] * 1e7) / 1e7);
  }
}

describe("cortarLotes", () => {
  test("divide un cuadrado verticalmente por la mitad", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(2, -1), p(2, 5)],
    );

    expect(resultado.cortados).toBe(1);
    expect(resultado.lotes).toHaveLength(2);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;
    const original = area(cuadrado);

    esperarArea(area(a), original / 2);
    esperarArea(area(b), original / 2);
    esperarArea(area(a) + area(b), original);

    expect(a).toContainEqual(cuadrado[0]!);

    const comunes = compartidos(a, b);

    expect(comunes).toHaveLength(2);
    expect(comunes).toContainEqual(p(2, 0));
    expect(comunes).toContainEqual(p(2, 4));

    verificarAnillo(a);
    verificarAnillo(b);
  });

  test("no corta cuando el segmento termina dentro del lote", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(2, -1), p(2, 2)],
    );

    expect(resultado.cortados).toBe(0);
    expect(resultado.lotes).toEqual([cuadrado]);
  });

  test("corta dos lotes contiguos respetando su posición y orden", () => {
    const resultado = cortarLotes(
      [cuadrado, contiguo],
      [p(-1, 2), p(9, 2)],
    );

    expect(resultado.cortados).toBe(2);
    expect(resultado.lotes).toHaveLength(4);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;
    const c = resultado.lotes[2]!;
    const d = resultado.lotes[3]!;

    expect(a).toContainEqual(p(0, 0));
    expect(b).toContainEqual(p(0, 4));
    expect(c).toContainEqual(p(4, 0));
    expect(d).toContainEqual(p(8, 4));

    for (const lote of resultado.lotes) {
      expect(lote).toContainEqual(p(4, 2));
      verificarAnillo(lote);
    }

    esperarArea(area(a) + area(b), area(cuadrado));
    esperarArea(area(c) + area(d), area(contiguo));
  });

  test("conserva un polígono en L cuando hay cuatro cruces", () => {
    // La diagonal x + y = 3 atraviesa ambos brazos de la L.
    const resultado = cortarLotes(
      [poligonoL],
      [p(-1, 4), p(4, -1)],
    );

    expect(resultado.cortados).toBe(0);
    expect(resultado.lotes).toEqual([poligonoL]);
  });

  test("divide un polígono en L cuando hay dos cruces", () => {
    const resultado = cortarLotes(
      [poligonoL],
      [p(2, -1), p(2, 5)],
    );

    expect(resultado.cortados).toBe(1);
    expect(resultado.lotes).toHaveLength(2);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;

    esperarArea(area(a) + area(b), area(poligonoL));

    expect(a).toContainEqual(poligonoL[0]!);
    expect(compartidos(a, b)).toHaveLength(2);
    expect(compartidos(a, b)).toContainEqual(p(2, 0));
    expect(compartidos(a, b)).toContainEqual(p(2, 1));

    verificarAnillo(a);
    verificarAnillo(b);
  });

  test("el sentido de giro no cambia las áreas ni el orden", () => {
    const horario: Vertice[] = [
      cuadrado[0]!,
      ...cuadrado.slice(1).reverse(),
    ];

    const linea: Vertice[] = [p(1, -1), p(1, 5)];

    const antihorario = cortarLotes([cuadrado], linea);
    const invertido = cortarLotes([horario], linea);

    expect(antihorario.cortados).toBe(1);
    expect(invertido.cortados).toBe(1);

    for (let i = 0; i < 2; i++) {
      esperarArea(
        area(antihorario.lotes[i]!),
        area(invertido.lotes[i]!),
      );
    }

    esperarArea(area(invertido.lotes[0]!), area(cuadrado) / 4);
    esperarArea(area(invertido.lotes[1]!), area(cuadrado) * 0.75);
  });

  test("cuenta una sola vez cada cruce sobre un vértice", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(-1, -1), p(5, 5)],
    );

    expect(resultado.cortados).toBe(1);
    expect(resultado.lotes).toHaveLength(2);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;
    const original = area(cuadrado);

    expect(a).toHaveLength(3);
    expect(b).toHaveLength(3);

    const comunes = compartidos(a, b);

    expect(comunes).toHaveLength(2);
    expect(comunes).toContainEqual(p(0, 0));
    expect(comunes).toContainEqual(p(4, 4));

    esperarArea(area(a), area(cuadrado) / 2);
    esperarArea(area(b), area(cuadrado) / 2);

    verificarAnillo(a);
    verificarAnillo(b);
  });

  test("usa todos los tramos para localizar los dos cruces", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(2, -1), p(10, 10), p(-5, 3), p(2, 5)],
    );

    expect(resultado.cortados).toBe(1);

    const comunes = compartidos(
      resultado.lotes[0]!,
      resultado.lotes[1]!,
    );

    expect(comunes).toHaveLength(2);
    expect(comunes).toContainEqual(p(2 + 8 / 11, 0));
    expect(comunes).toContainEqual(p(4, 1.75));
  });

  test("un corte en L separa el cuadro de la esquina superior derecha", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(2, 5), p(2, 2), p(5, 2)],
    );

    expect(resultado.cortados).toBe(1);
    expect(resultado.lotes).toHaveLength(2);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;

    expect(a).toContainEqual(cuadrado[0]!);
    expect(b).toHaveLength(4);

    for (const v of [p(2, 4), p(2, 2), p(4, 2), p(4, 4)]) {
      expect(b).toContainEqual(v);
    }

    expect(compartidos(a, b)).toHaveLength(3);

    esperarArea(area(b), area(cuadrado) / 4);
    esperarArea(area(a) + area(b), area(cuadrado));

    verificarAnillo(a);
    verificarAnillo(b);
  });

  test("un corte en U entra y sale por el mismo lado", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(1, 5), p(1, 1), p(3, 1), p(3, 5)],
    );

    expect(resultado.cortados).toBe(1);
    expect(resultado.lotes).toHaveLength(2);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;

    expect(a).toContainEqual(cuadrado[0]!);
    expect(a).toHaveLength(8);
    expect(b).toHaveLength(4);
    expect(compartidos(a, b)).toHaveLength(4);

    esperarArea(area(b), area(cuadrado) * 6 / 16);
    esperarArea(area(a) + area(b), area(cuadrado));

    verificarAnillo(a);
    verificarAnillo(b);
  });

  test("no corta si sale y vuelve a entrar con cuatro cruces", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(-1, 1), p(5, 1), p(5, 3), p(-1, 3)],
    );

    expect(resultado.cortados).toBe(0);
    expect(resultado.lotes).toEqual([cuadrado]);
  });

  test("una polilínea con esquina corta dos lotes contiguos en orden", () => {
    const resultado = cortarLotes(
      [cuadrado, contiguo],
      [p(2, 5), p(2, 2), p(4, 2), p(9, 2)],
    );

    expect(resultado.cortados).toBe(2);
    expect(resultado.lotes).toHaveLength(4);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;
    const c = resultado.lotes[2]!;
    const d = resultado.lotes[3]!;

    expect(a).toContainEqual(p(0, 0));
    expect(b).toContainEqual(p(4, 4));
    expect(c).toContainEqual(p(4, 0));
    expect(d).toContainEqual(p(8, 4));

    expect(compartidos(a, b)).toContainEqual(p(2, 2));

    for (const parte of resultado.lotes) {
      expect(parte).toContainEqual(p(4, 2));
      verificarAnillo(parte);
    }

    esperarArea(area(a) + area(b), area(cuadrado));
    esperarArea(area(c) + area(d), area(contiguo));
  });

  test("conserva los lotes con líneas vacías o degeneradas", () => {
    const lineas: Vertice[][] = [
      [],
      [p(2, 2)],
      [p(2, 2), p(2, 2)],
      [p(2, 2), p(8, 8), p(2, 2)],
      [
        [-94.476, 18.1497],
        [-94.476 + 1e-12, 18.1497],
      ],
    ];

    for (const linea of lineas) {
      const resultado = cortarLotes([cuadrado], linea);

      expect(resultado.cortados).toBe(0);
      expect(resultado.lotes).toEqual([cuadrado]);
    }
  });

  test("no corta si el segmento queda completamente fuera", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(2, 5), p(2, 8)],
    );

    expect(resultado.cortados).toBe(0);
    expect(resultado.lotes).toEqual([cuadrado]);
  });

  test("no corta por tangencia ni por coincidencia con un borde", () => {
    const lineas: Vertice[][] = [
      [p(-1, 1), p(1, -1)],
      [p(-1, 0), p(5, 0)],
      [p(0, 0), p(4, 0)],
    ];

    for (const linea of lineas) {
      const resultado = cortarLotes([cuadrado], linea);

      expect(resultado.cortados).toBe(0);
      expect(resultado.lotes).toEqual([cuadrado]);
    }
  });

  test("no une dos cruces que delimitan un tramo exterior de la L", () => {
    const resultado = cortarLotes(
      [poligonoL],
      [p(0.5, 2.5), p(2.5, 0.5)],
    );

    expect(resultado.cortados).toBe(0);
    expect(resultado.lotes).toEqual([poligonoL]);
  });

  test("acepta un segmento cuyos extremos están en el borde", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [p(2, 0), p(2, 4)],
    );

    expect(resultado.cortados).toBe(1);
    expect(resultado.lotes).toHaveLength(2);

    esperarArea(
      area(resultado.lotes[0]!) + area(resultado.lotes[1]!),
      area(cuadrado),
    );
  });

  test("redondea los cruces a siete decimales", () => {
    const resultado = cortarLotes(
      [cuadrado],
      [
        [-94.476123456, 18.1494],
        [-94.476123456, 18.15],
      ],
    );

    expect(resultado.cortados).toBe(1);

    const a = resultado.lotes[0]!;
    const b = resultado.lotes[1]!;
    const comunes = compartidos(a, b);

    expect(comunes).toHaveLength(2);
    expect(comunes).toContainEqual([-94.4761235, 18.1495]);
    expect(comunes).toContainEqual([-94.4761235, 18.1499]);

    verificarAnillo(a);
    verificarAnillo(b);
    esperarArea(area(a) + area(b), area(cuadrado));
  });

  test("descarta una parte que colapsa después de redondear", () => {
    const x = -94.4762 + 0.00000001;

    const resultado = cortarLotes(
      [cuadrado],
      [
        [x, 18.1494],
        [x, 18.15],
      ],
    );

    expect(resultado.cortados).toBe(0);
    expect(resultado.lotes).toEqual([cuadrado]);
  });

  test("elimina vértices consecutivos repetidos tras redondear", () => {
    const lote: Vertice[] = [
      p(0, 0),
      [-94.4762 + 0.00000001, 18.1495],
      p(4, 0),
      p(4, 4),
      p(0, 4),
    ];

    const resultado = cortarLotes(
      [lote],
      [p(2, -1), p(2, 5)],
    );

    expect(resultado.cortados).toBe(1);

    for (const parte of resultado.lotes) {
      expect(parte).toHaveLength(4);
      verificarAnillo(parte);
    }
  });

  test("no modifica los arreglos de entrada", () => {
    const lotes = [cuadrado, contiguo];
    const linea: Vertice[] = [p(-1, 2), p(9, 2)];

    const lotesOriginales = lotes.map((lote) =>
      lote.map(([x, y]): Vertice => [x, y]),
    );

    const lineaOriginal = linea.map(([x, y]): Vertice => [x, y]);

    cortarLotes(lotes, linea);

    expect(lotes).toEqual(lotesOriginales);
    expect(linea).toEqual(lineaOriginal);
  });
});

describe("unirConVecino", () => {
  function comprobarCuadrado(anillo: Vertice[]): void {
    verificarAnillo(anillo);
    expect(anillo).toHaveLength(4);
    for (const v of cuadrado) expect(anillo).toContainEqual(v);
    esperarArea(area(anillo), area(cuadrado));
  }

  test("recompone el cuadrado partido por la mitad", () => {
    const { lotes } = cortarLotes([cuadrado], [p(2, -1), p(2, 5)]);
    const resultado = unirConVecino(lotes, 1);

    expect(resultado).not.toBeNull();
    expect(resultado!.con).toBe(0);
    expect(resultado!.lotes).toHaveLength(1);
    comprobarCuadrado(resultado!.lotes[0]!);
  });

  test("une la franja central por el borde más largo", () => {
    const madre = [p(0, 0), p(4, 0), p(4, 6), p(0, 2)];
    const corte = cortarLotes([madre], [p(1, -1), p(1, 7)]);
    const { lotes } = cortarLotes(corte.lotes, [p(3, -1), p(3, 7)]);
    expect(lotes).toHaveLength(3);

    // La franja central comparte 3 unidades a la izquierda y 5 a la derecha.
    const resultado = unirConVecino(lotes, 1);
    expect(resultado).not.toBeNull();
    expect(resultado!.con).toBe(2);
    expect(resultado!.lotes).toHaveLength(2);

    const [izquierda, unido] = resultado!.lotes;
    expect(izquierda).toEqual(lotes[0]!);
    verificarAnillo(unido!);
    esperarArea(area(unido!), area(lotes[1]!) + area(lotes[2]!));
    esperarArea(area(izquierda!) + area(unido!), area(madre));
  });

  test("elimina toda la escuadra al reintegrar el cuadro de la esquina", () => {
    const { lotes } = cortarLotes(
      [cuadrado],
      [p(2, 5), p(2, 2), p(5, 2)],
    );
    const resultado = unirConVecino(lotes, 1);

    expect(resultado).not.toBeNull();
    expect(resultado!.con).toBe(0);
    expect(resultado!.lotes).toHaveLength(1);
    comprobarCuadrado(resultado!.lotes[0]!);
  });

  test("devuelve null para un lote aislado o un contacto puntual", () => {
    const otro = [p(4, 4), p(6, 4), p(6, 6), p(4, 6)];
    expect(unirConVecino([cuadrado], 0)).toBeNull();
    expect(unirConVecino([cuadrado, otro], 0)).toBeNull();
  });

  test("subdivide el borde en T y elige la porción más larga", () => {
    const { lotes } = cortarLotes([cuadrado], [p(2, -1), p(2, 5)]);
    const a = lotes[0]!;
    const b = cortarLotes([lotes[1]!], [p(1, 3), p(5, 3)]);
    expect(b.lotes).toHaveLength(2);

    const superior = b.lotes[0]!;
    const inferior = b.lotes[1]!;
    expect(inferior).toContainEqual(p(4, 0));

    const resultado = unirConVecino([a, superior, inferior], 0);
    expect(resultado).not.toBeNull();
    expect(resultado!.con).toBe(2);
    expect(resultado!.lotes).toHaveLength(2);
    expect(resultado!.lotes[0]).toEqual(superior);

    const unido = resultado!.lotes[1]!;
    verificarAnillo(unido);
    expect(unido).toContainEqual(p(2, 3));
    esperarArea(area(unido), area(a) + area(inferior));
    esperarArea(area(unido) + area(superior), area(cuadrado));
  });
});
