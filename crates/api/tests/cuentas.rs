//! RepoCuentas contra PostgreSQL: alta, búsqueda por correo, bloqueo y tokens de un uso.
#![allow(clippy::unwrap_used, clippy::expect_used)]

mod comun;

use catastro_api::infra::postgres::Pg;
use catastro_core::cuentas::{NuevaCuenta, NuevaPersonaFisica, PropositoToken, RepoCuentas};
use catastro_core::puertos::{Almacen, Transaccion};
use catastro_core::{Celular, Contexto, Correo, Curp, Rol};
use chrono::{Duration, Utc};
use uuid::Uuid;

fn ctx() -> Contexto {
    Contexto {
        actor: None,
        request_id: Uuid::now_v7(),
    }
}

#[tokio::test]
async fn alta_login_y_tokens() {
    let pg = Pg(comun::pool_app().await);
    let curp = Curp::nueva(&comun::curp_unica()).unwrap();
    let correo = Correo::nuevo(&format!("{}@Prueba.MX", Uuid::now_v7().simple())).unwrap();
    let cuenta = NuevaCuenta {
        persona: NuevaPersonaFisica::nueva("ana", "pérez", None, curp.clone(), None).unwrap(),
        correo: correo.clone(),
        celular: Celular::nuevo("229 123 4567").unwrap(),
        password_hash: "$argon2id$falso".into(),
        rol: Rol::Ciudadano,
    };

    let mut tx = pg.iniciar(&ctx()).await.unwrap();
    assert!(!tx.existe_curp(&curp).await.unwrap());
    let id = tx.crear_cuenta(&cuenta).await.unwrap();
    assert!(tx.existe_curp(&curp).await.unwrap());
    assert!(tx.existe_correo(&correo).await.unwrap());
    tx.confirmar().await.unwrap();

    // Búsqueda por correo y bloqueo persistido.
    let mut tx = pg.iniciar(&ctx()).await.unwrap();
    let mut u = tx.por_correo(&correo).await.unwrap().unwrap();
    assert_eq!((u.id, u.rol), (id, Rol::Ciudadano));
    let ahora = Utc::now();
    for _ in 0..5 {
        u.registrar_fallo(ahora);
    }
    tx.guardar_acceso(&u).await.unwrap();
    assert!(
        tx.por_correo(&correo)
            .await
            .unwrap()
            .unwrap()
            .puede_intentar(ahora)
            .is_err()
    );

    // Token: se consume una sola vez y no después de expirar.
    let (bueno, viejo) = ([7u8; 32].map(|b| b ^ id.0 as u8), [9u8; 32].map(|b| b ^ id.0 as u8));
    let p = PropositoToken::VerificarCorreo;
    tx.crear_token(id, p, bueno, ahora + p.vigencia()).await.unwrap();
    tx.crear_token(id, p, viejo, ahora - Duration::minutes(1))
        .await
        .unwrap();
    assert_eq!(tx.consumir_token(p, bueno, ahora).await.unwrap(), Some(id));
    assert_eq!(tx.consumir_token(p, bueno, ahora).await.unwrap(), None, "un solo uso");
    assert_eq!(tx.consumir_token(p, viejo, ahora).await.unwrap(), None, "expirado");
    assert_eq!(
        tx.consumir_token(PropositoToken::RecuperarPassword, bueno, ahora)
            .await
            .unwrap(),
        None
    );
    // Sin confirmar: rollback, la BD queda como estaba.
}
