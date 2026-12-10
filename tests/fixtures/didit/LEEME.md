# Respuestas de Didit (CURP contra RENAPO, RF-CTA-05)

Las usa `backend/tests/Catastro.Api.Tests/Cuentas/RenapoPruebas.cs` para probar `RenapoDidit.Interpretar`.

**`sandbox.json` es real:** se grabó del sandbox de Didit el 2026-12-10 con una llave `sk_test_` y una CURP
ficticia (`PEPJ900101HVZRRN00`, nombre «JUAN PEREZ PEREZ»). La llave de sandbox siempre responde `full_match`.

Lo que enseñó la respuesta real: `validations` llega como **objeto** por campo
(`{"identification_number": "full_match", "full_name": "full_match", …}`), no como la lista con `outcome_code`
de la documentación. `Interpretar` ya lo resuelve: sin códigos, decide por `database_validation.match_type`.

**Las demás siguen armadas con la documentación**
(https://docs.didit.me/standalone-apis/database-validation), porque el sandbox no da otros casos. Solo se pueden
grabar con una llave de producción y CURP de prueba que dé el proveedor, nunca de personas reales.

| Archivo | `outcome_code` | Resultado |
| --- | --- | --- |
| `coincide.json` | `MATCH` | `coincide` |
| `nombre_distinto.json` | `PARTIAL_MATCH` | `nombre_distinto` |
| `no_encontrada.json` | `DOCUMENT_NOT_FOUND` | `no_encontrada` |
| `dada_de_baja.json` | `DECEASED` | `dada_de_baja` |
| `registro_caido.json` | `REGISTRY_UNAVAILABLE` | excepción: la cola reintenta |
| `sandbox.json` (grabada) | (`validations` por campo, `match_type: full_match`) | `coincide` |
