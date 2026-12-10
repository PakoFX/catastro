# Respuestas de Didit (CURP contra RENAPO, RF-CTA-05)

Las usa `backend/tests/Catastro.Api.Tests/Cuentas/RenapoPruebas.cs` para probar `RenapoDidit.Interpretar`.

**Todavía no están grabadas del sandbox.** Se armaron con la forma que documenta Didit
(`POST /v3/database-validation/`: `database_validation.match_type` y `validations[].outcome_code`,
https://docs.didit.me/standalone-apis/database-validation). La ERS §9.3 pide respuestas grabadas: cuando
haya `DIDIT_API_KEY` de sandbox, se reemplazan con las reales y se ajusta `Interpretar` si algo cambia.

Ojo: la llave de sandbox (`sk_test_…`) siempre responde `full_match` (`sandbox.json`), así que los demás
casos solo se pueden grabar con una llave de producción y CURP de prueba que dé el proveedor, nunca de personas reales.

| Archivo | `outcome_code` | Resultado |
| --- | --- | --- |
| `coincide.json` | `MATCH` | `coincide` |
| `nombre_distinto.json` | `PARTIAL_MATCH` | `nombre_distinto` |
| `no_encontrada.json` | `DOCUMENT_NOT_FOUND` | `no_encontrada` |
| `dada_de_baja.json` | `DECEASED` | `dada_de_baja` |
| `registro_caido.json` | `REGISTRY_UNAVAILABLE` | excepción: la cola reintenta |
| `sandbox.json` | (sin `validations`, `match_type: full_match`) | `coincide` |
