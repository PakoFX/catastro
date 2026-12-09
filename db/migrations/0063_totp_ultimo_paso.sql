-- RF-CTA-08: un código TOTP vale una sola vez. Se guarda el último paso de 30 s aceptado (unix / 30)
-- y se rechaza un código de ese paso o de uno anterior, aunque siga dentro de la ventana de ±1 paso.
-- NULL = la cuenta aún no usa su segundo factor (o el administrador lo reinició).
ALTER TABLE seguridad.usuario ADD COLUMN totp_ultimo_paso bigint;
