#!/usr/bin/env bash
set -euo pipefail

cuenta="${1:-}"
if [ -z "$cuenta" ]; then
  echo "Uso: $0 <cuenta>   (ej: $0 adm)" >&2
  exit 1
fi

if ! command -v openssl >/dev/null 2>&1; then
  echo "openssl no esta instalado o no esta en PATH" >&2
  exit 1
fi

key_pem="efirma-${cuenta}-key.pem"
cert_pem="efirma-${cuenta}-cert.pem"
key="efirma-${cuenta}.key"
cer="efirma-${cuenta}.cer"

openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:2048 -out "$key_pem"
MSYS_NO_PATHCONV=1 openssl req -new -x509 -key "$key_pem" -sha256 -days 365 -subj "/CN=CATASTRO ${cuenta}" -out "$cert_pem"
openssl pkcs8 -topk8 -nocrypt -in "$key_pem" -outform DER -out "$key"
openssl x509 -in "$cert_pem" -outform DER -out "$cer"

echo "Listo: $cer y $key"
echo "La .key no se sube al servidor ni a git. Un certificado = una sola cuenta (huella unica)."
