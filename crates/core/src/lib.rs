//! Capa de dominio del Catastro.
//!
//! Sin red, sin base de datos, sin reloj del sistema: todo lo que toca el
//! mundo exterior entra por un **puerto** (trait) que implementa la API
//! (`crates/api/src/infra/…`) o un doble falso en las pruebas.
//!
//! ```text
//! compartido   errores, roles, permisos, actor, identificadores
//! valores      value objects: Dinero, Curp, Rfc, ClaveCatastral, Correo, Celular, Contrasena
//! puertos      unidad de trabajo (una transacción por trámite), reloj, cola, servicios externos
//! cuentas      usuarios, sesiones, bloqueo por intentos            (RF-CTA)
//! predios      estados del predio, exentos, vinculación             (RF-VIN, RF-MAP, RF-MOV)
//! tramites     máquina de estados, días hábiles, vigencias          (RF-TRA)
//! documentos   máquina de estados del expediente                    (RF-DOC)
//! firmas       carga canónica y firma Ed25519 de documentos emitidos (RF-43)
//! pagos        orden de pago y cargo de Openpay                     (RF-PAG)
//! trabajos     estados de la cola de trabajos (outbox) para su administración
//! administracion usuarios, tarifas, catálogos, bitácora, panel       (RF-ADM)
//! estadisticas cobertura de servicios por colonia y calle            (RF-EST)
//! ```
//!
//! Cada módulo declara SUS puertos (`Repo…`) con los métodos que necesita;
//! las firmas se ajustan cuando se implementa el módulo.

#[macro_use]
mod macros;

pub mod administracion;
pub mod catalogos;
pub mod compartido;
pub mod cuentas;
pub mod documentos;
pub mod emision;
pub mod estadisticas;
pub mod firmas;
pub mod ordenes;
pub mod pagos;
pub mod predios;
pub mod propiedad;
pub mod puertos;
pub mod recibos;
pub mod trabajos;
pub mod tramites;
pub mod valores;

pub use compartido::{Actor, Contexto, ErrorDominio, Pagina, Permiso, Rol};
pub use valores::{Celular, ClaveCatastral, Contrasena, Correo, Curp, Dinero, ErrorDinero, ErrorValor, Rfc};
