-- #677 (RF-TRA-03): alta, cambio de propietario, fusión, subdivisión y baja también llevan acuse de recibo.
-- Desde ahora la API lo encola al pedir el trámite (Acuses.LlevaAcuse). Aquí se encola el de los que ya
-- se habían pedido sin acuse; el worker lo emite igual que en la cédula y la constancia, y es idempotente.
INSERT INTO auditoria.cola_trabajo (tipo, payload)
SELECT 'emitir_acuse', jsonb_build_object('tipo', 'emitir_acuse', 'tramite_id', t.tramite_id)
  FROM tramites.tramite t
 WHERE t.tipo IN ('alta', 'cambio_propietario', 'fusion', 'subdivision', 'baja')
   AND NOT EXISTS (SELECT 1 FROM tramites.acuse_solicitud a WHERE a.tramite_id = t.tramite_id)
   AND NOT EXISTS (SELECT 1 FROM auditoria.cola_trabajo c
                    WHERE c.tipo = 'emitir_acuse' AND c.terminado_en IS NULL
                      AND (c.payload->>'tramite_id')::bigint = t.tramite_id);
