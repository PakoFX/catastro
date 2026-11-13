# ADR-0002 · Correo transaccional con Resend

**Estado:** aceptada · 12 nov 2026

## Contexto

La ERS (§9.1) usaba Mailpit en desarrollo y el sandbox de un proveedor en staging. Mantener un contenedor de correo por ambiente agrega piezas sin beneficio para el equipo.

## Decisión

Todo correo (verificación de cuenta, recuperación de contraseña, avisos de trámite) sale por **Resend** mediante su API HTTP.

- Configuración: `RESEND_API_KEY` y `CORREO_REMITENTE` por ambiente; el dominio remitente se verifica en Resend (SPF/DKIM).
- La API usa el trait `Correo` (`integraciones/correo`) con dos implementaciones: Resend y un falso en memoria para las pruebas automáticas (sin red).
- El envío nunca ocurre con la transacción abierta: el trámite encola el correo en `auditoria.cola_trabajo` y el worker lo manda después del commit (outbox).
- Las plantillas se arman en HTML del lado de la API con el branding SND; los correos solo llevan identificadores y enlaces, nunca CURP, RFC ni datos del predio.

## Consecuencias

- No hay contenedor de correo en `docker-compose.yml`.
- En local, una llave de Resend de prueba manda correos de verdad solo a direcciones verificadas; para pruebas sin red se usa el falso.
