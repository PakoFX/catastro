//! Cambio de zona de un predio: ventanilla lo abre de oficio y el Director lo autoriza.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use axum::http::StatusCode;
use catastro_core::Rol;
use comun::pedir;
use serde_json::json;

#[tokio::test]
async fn cambio_de_zona_de_oficio_lo_autoriza_el_director() {
    let dueno = comun::dueno_con_datos().await;
    let app = comun::app().await;
    let (ciu, cc) = comun::sesion_de_rol(&dueno, Rol::Ciudadano).await;
    let (_, ven) = comun::sesion_de_rol(&dueno, Rol::Ventanilla).await;
    let (_, dir) = comun::sesion_de_rol(&dueno, Rol::Director).await;
    let (predio, _) = comun::predio_de_prueba(&dueno, Some(ciu.persona_id)).await;
    comun::asignar_clave(&dueno, predio).await;
    let clave: String = sqlx::query_scalar("SELECT clave_catastral::text FROM cartografia.predio WHERE predio_id = $1")
        .bind(predio)
        .fetch_one(&dueno)
        .await
        .unwrap();
    let abrir = async |cookie: &str, zona: &str, motivo: &str| {
        let cuerpo = json!({"clave": clave, "tipo_zona": zona, "motivo": motivo});
        pedir(
            &app,
            "POST",
            "/api/v1/ordenes-trabajo/cambio-zona",
            Some(cookie),
            Some(cuerpo),
        )
        .await
    };
    let motivo = "Dictamen de desarrollo urbano 2026/114";

    let (e, _) = abrir(&cc, "suburbana", motivo).await;
    assert_eq!(e, StatusCode::FORBIDDEN, "solo ventanilla");
    let (e, p) = abrir(&ven, "suburbana", "corto").await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "{p}");
    let (e, d) = abrir(&ven, "suburbana", motivo).await;
    assert_eq!(e, StatusCode::CREATED, "{d}");
    assert_eq!(
        (&d["estado"], &d["zona"]["propuesta"], &d["zona"]["motivo"]),
        (&json!("por_autorizar"), &json!("suburbana"), &json!(motivo)),
        "{d}"
    );
    let (e, _) = abrir(&ven, "rural", motivo).await;
    assert_eq!(e, StatusCode::CONFLICT, "ya tiene un movimiento en curso");

    let ruta = format!("/api/v1/ordenes-trabajo/{}/autorizar", d["id"]);
    let (e, _) = pedir(&app, "POST", &ruta, Some(&ven), None).await;
    assert_eq!(e, StatusCode::FORBIDDEN);
    let (e, d) = pedir(&app, "POST", &ruta, Some(&dir), None).await;
    assert_eq!((e, &d["estado"]), (StatusCode::OK, &json!("cerrada")), "{d}");

    let (zona, fichas, tramite): (String, i64, String) = sqlx::query_as(
        "SELECT (SELECT tipo_zona::text FROM cartografia.predio WHERE predio_id = $1),
                (SELECT count(*) FROM tramites.ficha_catastral WHERE predio_id = $1 AND causa LIKE 'Cambio de zona a suburbana%'),
                (SELECT t.estado::text FROM tramites.tramite t JOIN tramites.tramite_predio tp USING (tramite_id)
                  WHERE tp.predio_id = $1 AND t.tipo = 'cambio_zona')",
    )
    .bind(predio)
    .fetch_one(&dueno)
    .await
    .unwrap();
    assert_eq!((zona.as_str(), fichas, tramite.as_str()), ("suburbana", 1, "emitido"));
    let (e, p) = abrir(&ven, "suburbana", motivo).await;
    assert_eq!(e, StatusCode::UNPROCESSABLE_ENTITY, "ya está en esa zona: {p}");
}
