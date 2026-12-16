# ADR-0007 · Tres roles de personal y flujos corregidos

**Estado:** aceptada · 1 dic 2026 (Pako). Cambia parte de [ADR-0006](0006-roles-y-flujos-bpmn.md). El 15 dic 2026 (#1068) la constancia de no adeudo pagada y sin adeudo dejó de esperar la firma de DIR: sale sola con la llave del sistema, como el recibo (ERS §8.1).

## Contexto

El BPMN actualizado pasaba lo del Autorizador y el Cajero al Administrador, que quedaba creando cuentas, dando permisos, autorizando precios y cancelando recibos. Al revisarlo aparecieron además quince errores de lógica: rechazos sin salida, procesos que se aplican dos veces y trabajo que se hace antes del pago.

## Decisión

- **Roles de personal:** GES, DIR y ADM. DIR autoriza planos, precios y movimientos, y firma. ADM no toca trámites ni dinero.
- **Sin caja ni ventanilla de cobro:** todo pago lo confirma Openpay (tarjeta, SPEI o tienda) y el recibo sale solo. Nadie marca un pago a mano.
- **Dos personas:** GES propone resolver una discrepancia o cancelar un recibo; DIR, que debe ser otra persona, decide.
- **Alta:** se pagan los precios autorizados **antes** de visitar y trazar; el predio se activa al autorizar el plano. Si mide más, se cobra la diferencia. Si no procede, se devuelve solo cuando el plano no se hizo.
- **Toda autorización** tiene tres salidas: autoriza, devuelve con motivo o rechaza en definitiva con motivo. Quien autoriza es quien aplica.
- **Cambio de propietario:** por compra o donación, herencia o sentencia, con documento. No bloquea el predio ni muestra datos hasta que GES valida el documento. Aviso, 15 días hábiles, oposición y autorización de DIR por porcentajes. Se cobra.
- **Herencia entre varios (#1064, 15 dic 2026):** cada heredero hace su trámite con su porcentaje y varios avanzan a la vez; el predio queda en copropiedad. Se descartó un solo trámite que reparte entre todos: obligaría a definir quién paga por los demás y qué pasa con quien no tiene cuenta o no está de acuerdo.
- **Oposición solo del dueño (#1064, 15 dic 2026):** al cambio de propietario se opone el dueño vigente del predio; los dueños de predios colindantes ya no ven el aviso, no reciben correo ni se pueden oponer. Lo decidió el equipo. Las oposiciones de vecinos ya presentadas las resuelve el Director.
- **Fusión y subdivisión:** se cobran antes de trazar. **Baja:** gratis y con causa.
- **Zonas, manzanas, servicios y valores:** GES propone y DIR aprueba.
- **Bien municipal, ejido o institución:** lo abre GES y lo autoriza DIR.
- **Cuentas:** quien ya está en el padrón puede registrarse sin que cambien sus datos; la persona moral queda limitada hasta que GES la valida.
- **Recibos:** solo del predial.

## Consecuencias

- Las cuentas AUT y CAJ quedan bloqueadas (migración 0034); el Administrador les da otro rol.
- No se cobra en efectivo en la oficina.
- DIR concentra las autorizaciones: si falta, se necesita otra cuenta DIR.
- Se implementó por fases (`PLAN.md`), todas cerradas en la 0.8.0.
- Las reglas de herencia y los documentos por tipo son de este prototipo, no asesoría legal.
