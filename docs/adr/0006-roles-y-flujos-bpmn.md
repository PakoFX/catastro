# ADR-0006 · Roles y flujos de los BPMN

**Estado:** aceptada · 28 nov 2026 (Pako). Cambiada en parte por [ADR-0007](0007-tres-roles-y-flujos-corregidos.md)

## Contexto

El equipo levantó 51 BPMN en una reunión (draw.io «BD Catastro», 28 nov 2026). Cambian los roles y agregan módulos, y en varios puntos se contradicen entre sí o con la ERS: cuándo se activa un predio, quién emite el recibo, quién firma la constancia, cómo se siguen predios ajenos.

## Decisión

Los BPMN son la base. Donde se contradicen, vale lo siguiente (detalle en la ERS §14):

- **Roles:** CIU, MOR, GES, AUT, DIR, CAJ y ADM. VEN y EDI se unen en GES; NOT pasa a MOR; ANA desaparece.
- **Alta:** la autoriza AUT (plano y precios) y el predio se activa al pagar; si es exento, al autorizar. DIR autoriza baja, fusión, subdivisión, cambio de propietario, zonas y valores, y firma cédulas y constancias.
- **Pagos:** en línea confirma Openpay (sandbox) y el recibo sale solo; en ventanilla cobra y confirma CAJ.
- **Cuentas:** persona física y moral son cuentas separadas. Se entra con correo, CURP o RFC. El código va por correo, no por SMS.
- **Predios ajenos:** MOR necesita la autorización del dueño. Vincular pide CURP o RFC y folio.
- **Fuera:** chat y asesoría (S6, C7), recibos de luz y agua, cambio de zona por predio.

## Consecuencias

- Los roles están en `CHECK`, RLS, triggers y código: la conversión va en una migración propia y no se edita ninguna anterior.
- Unir VEN y EDI concentra funciones. Lo limitan `CHECK` de separación: GES no autoriza lo que capturó o trazó ni confirma cobros.
- Con cuentas separadas no hace falta la pantalla «Elegir perfil» de S1. Como el correo es único, cada cuenta usa el suyo.
- El código por correo no prueba que el celular sea de la persona.
- Se implementa por fases (`PLAN.md`, 11 a 16). Hasta que cierre la suya, cada regla anterior sigue vigente.
