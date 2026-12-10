# Pruebas de carga (k6)

Resultados de `make estres` contra staging (ERS §10.2 y §10.4). Los JSON de cada corrida se guardan en
`tests/k6/resultados/`, que no se sube al repositorio; aquí queda el resumen.

## Cómo se midió (9 de diciembre de 2026)

- **Dónde:** staging levantado en una PC de desarrollo, no en la VPS. Es el mismo compose de despliegue con la imagen de release (`make desplegar AMBIENTE=staging`), en Windows 11 con Docker Desktop (12 CPU, 8 GB para Docker). k6 corre en la misma máquina, así que compite por CPU con la API y la base. **No se estresó producción:** la VPS solo tiene producción y staging no cabe ahí (ver `docs/despliegue.md`).
- **Datos:** Datagen completo, con 184 235 predios, 171 205 construcciones, 141 860 personas y 2.2 millones de bimestres de predial.
- **Cuenta:** el Gestor (`ges@`, con TOTP), que ve todos los predios: las teselas salen llenas, que es el peor caso. Con el ciudadano, RLS deja solo sus predios.
- **Mezcla (§10.4):** 70 % teselas de z15 a z17, plano y satelital; 20 % lecturas, que son la ficha y el verificador; 10 % la lista de trámites. Todo es de lectura.
- **Umbrales de la ERS §10.2:** las teselas piden un p95 < 150 ms y un p99 < 400 ms; las lecturas, un p95 < 200 ms y un p99 < 500 ms. Los errores deben quedar por debajo del 0.5 %, o del 2 % en `pico`.

Para repetirla:

```bash
K6_BASE_URL=http://host.docker.internal:8081 K6_CORREO=ges@demo.catastro.example K6_TOTP=<secreto base32> \
  make estres PERFIL=carga AMBIENTE=staging
```

## Resultados

El p99 no aparece porque el resumen exportado de k6 solo trae hasta el p95.

### Sin caché de teselas (antes de #260)

| Perfil | Usuarios | p95 de teselas | Teselas con error | p95 de lecturas | Lecturas con error | Peticiones/s |
| --- | --- | --- | --- | --- | --- | --- |
| humo | 5 | 1.46 a 1.61 s | 0 % | 136 a 169 ms | 0 % | 36 a 42 |
| carga | 200 | 11.1 s | 58.9 % | 10.3 s | 47.2 % | 70 |
| estres | hasta 1 000 | 10.7 s | 88.4 % | 10.4 s | 72.4 % | 225 |
| pico | 1 000 | 10.9 s | 94.8 % | 10.7 s | 78.2 % | 369 |

Sin carga, una sola tesela tardaba 0.12 a 0.27 s en plano y 0.24 a 0.76 s en satelital, porque cada petición la armaba en PostGIS.

### Con caché de teselas (#260, PR #261)

| Perfil | Usuarios | p95 de teselas | Teselas con error | p95 de lecturas | Lecturas con error | Peticiones/s |
| --- | --- | --- | --- | --- | --- | --- |
| humo | 5 | 1.45 s | 0 % | 237 ms | 0 % | 36 |
| carga | 200 | 7.7 s | 1.9 % | 6.6 s | 1.5 % | 128 |
| pico | 1 000 | 12.5 s | 90.8 % | 10.2 s | 71.7 % | 373 |
| estres | hasta 1 000 | No se corrió: Claude Code detuvo la corrida porque la PC se quedó sin memoria | | | | |

Sin carga, una tesela que ya está guardada responde en **12 a 22 ms** (antes, 0.5 a 0.76 s).

## Qué dicen los números

1. **Las teselas eran el primer cuello de botella.** Se armaban en cada petición, y un `304` costaba lo mismo que un `200`. Con la caché, las repetidas responden en milisegundos. En `carga`, los errores bajaron de 59 % a 1.9 % y las peticiones por segundo casi se duplicaron, de 70 a 128.
2. **`humo` casi no cambia** porque dura 30 s con 5 usuarios: hay unas 720 teselas distintas en el recorrido y casi todas se piden por primera vez. La caché rinde cuando las teselas se repiten.
3. **Con 200 o más usuarios, la máquina se satura en todo, no solo en las teselas.** Las lecturas, que no pasan por la caché, también suben a varios segundos. Con k6, la API, PostGIS y Martin en la misma PC, todavía no se sabe si el límite está en el pool de conexiones, en la CPU o en la base. Queda en #265.
4. **Ningún perfil con 200 o más usuarios cumple los umbrales de la ERS en esta máquina.** Hace falta repetir `carga` en un staging separado, con hardware parecido al de la VPS y k6 en otra máquina, antes de dar la Fase 10 por cerrada.
   - **Decisión (2026-12-10):** Pako da la Fase 10 por cerrada sin esa corrida (no urge). Si se repite en un staging aparte, el resultado se agrega aquí.
