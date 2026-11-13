/// Enum espejo de un `ENUM` de PostgreSQL: mismas etiquetas, `as_str`,
/// `FromStr` y `Display`. El adaptador de BD convierte con esto y nada más.
macro_rules! enum_bd {
    ($(#[$m:meta])* $vis:vis enum $nombre:ident { $($variante:ident => $texto:literal),+ $(,)? }) => {
        $(#[$m])*
        #[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, serde::Serialize, serde::Deserialize)]
        #[serde(rename_all = "snake_case")]
        $vis enum $nombre { $($variante),+ }

        impl $nombre {
            pub const TODOS: &'static [$nombre] = &[$($nombre::$variante),+];

            pub fn as_str(self) -> &'static str {
                match self { $($nombre::$variante => $texto),+ }
            }
        }

        impl std::str::FromStr for $nombre {
            type Err = $crate::valores::ErrorValor;
            fn from_str(s: &str) -> Result<Self, Self::Err> {
                match s {
                    $($texto => Ok($nombre::$variante),)+
                    _ => Err($crate::valores::ErrorValor(concat!("valor desconocido de ", stringify!($nombre)))),
                }
            }
        }

        impl std::fmt::Display for $nombre {
            fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
                f.write_str(self.as_str())
            }
        }
    };
}

/// Identificador interno (PK `bigint`). Un tipo por entidad para no pasar
/// un `PredioId` donde va un `TramiteId`.
macro_rules! id {
    ($($nombre:ident),+ $(,)?) => {$(
        #[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, PartialOrd, Ord, serde::Serialize, serde::Deserialize)]
        #[serde(transparent)]
        pub struct $nombre(pub i64);

        impl std::fmt::Display for $nombre {
            fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
                self.0.fmt(f)
            }
        }
    )+};
}
