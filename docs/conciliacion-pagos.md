# Conciliación de pagos (RF-PAG-07)

El worker ejecuta la conciliación a las 03:00, hora de Coatzacoalcos. Un Gestor o Director puede iniciar una corrida en **Pagos y conciliación → Conciliar ahora** (`/personal/conciliacion`). El botón llama a `POST /api/v1/pagos/conciliacion`. El reporte se puede consultar en esa pantalla o con `GET /api/v1/pagos/conciliacion` usando la misma sesión de personal.

## Secuencia de la corrida

1. La API programa la siguiente corrida y consulta las páginas de cargos de Openpay por fecha de creación. El intervalo incluye hoy y los seis días anteriores en hora local. La vinculación exige que el `order_id` corresponda a una orden del sistema, directamente o con el sufijo de intento, y que cualquier registro previo del `openpay_id` pertenezca a esa orden.
2. La API registra los cargos recuperados. Un cargo completado que cubre una orden pendiente sigue las reglas vigentes para avanzar el trámite y encolar el recibo. **Mis trámites → detalle del trámite → Recibos** consulta el resultado en `GET /api/v1/tramites/{folio}/recibos` una vez que el worker emite el PDF.
3. La corrida expira las órdenes vencidas y encola consultas por identificador para los cargos abiertos (`in_progress`, `charge_pending`) y los completados sin resolución cuyo `completado_en` esté dentro de los últimos 90 días. Esta ventana de 90 días es un criterio operativo de respaldo al webhook (no un plazo legal ni garantía de detección de devoluciones posteriores); el webhook de Openpay sigue procesando devoluciones sin límite de antigüedad. Tras procesar la cola, la bandeja muestra **Cargo devuelto en Openpay** cuando encuentra una devolución ajena al procedimiento interno de devolución. El Gestor puede proponer una resolución al Director. La cancelación del recibo sigue su procedimiento habitual.
4. Si Openpay falla (error de pasarela, red o timeout) durante una corrida manual en `POST /api/v1/pagos/conciliacion`, la programación de las 03:00 ya quedó confirmada y la API responde `503` con un mensaje general indicando que la conciliación automática lo reintentará.

## Pruebas con una base aislada

Desde la raíz del repositorio, con .NET 10 y Docker Desktop, en PowerShell. Usa un proyecto de Compose exclusivo y un puerto libre para PostGIS. Typst se ejecuta mediante Docker o el binario indicado en `TYPST_BIN`.

```powershell
$env:POSTGRES_PUERTO = '55442'
$env:DATABASE_URL_MIGRACIONES = 'postgres://catastro_dueno:catastro@127.0.0.1:55442/catastro'
$env:DATABASE_URL = 'postgres://catastro_app:catastro@127.0.0.1:55442/catastro'
$env:DATABASE_URL_PUBLICO = 'postgres://catastro_publico:catastro@127.0.0.1:55442/catastro'
$env:PASARELA = 'falsa'
$env:ARCHIVOS = 'memoria'

docker compose -p catastro-conciliacion-test --env-file .env.test up -d --wait postgis
dotnet run --project backend/src/Catastro.Api -- migrar
dotnet test backend/tests/Catastro.Api.Tests --filter 'FullyQualifiedName~PagosPruebas|FullyQualifiedName~OpenpayPruebas|FullyQualifiedName~ElegirPasarelaPruebas'
```

La prueba de integración simula la pérdida de la respuesta después de que la pasarela aceptó el cargo, el cierre del webhook como pago desconocido y la repetición de la corrida. Consulta el pago y el recibo por trámite, y comprueba en el reporte la devolución de un cargo excluido del listado por antigüedad. La prueba de Openpay cubre los filtros por fecha y una segunda página de cargos.

Para revisar un pago de demostración desde el navegador, inicia la API en `Development` con `PASARELA=falsa` y `PASARELA_COMPLETAR=1` en el proceso. Con una cuenta ciudadana ficticia y un trámite por pagar, elige SPEI o tienda y consulta **Recibos** en el expediente. Usa los fixtures de integración para los escenarios de respuesta perdida y devolución.
