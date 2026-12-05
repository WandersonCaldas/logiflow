#!/bin/sh
# Gera segredos locais de DESENVOLVIMENTO uma única vez, em volume dedicado. Nunca sobrescreve.
# Produção usa segredos provisionados por serviço (ver docs/fundacao/docker.md).
set -eu
D=/secrets
gen() {
  [ -s "$D/$1" ] || head -c 48 /dev/urandom | base64 | tr -d '/+=\n' | cut -c1-40 > "$D/$1"
}
for f in db_superuser_password db_migrator_password db_runtime_password db_backup_password \
         s3_root_password s3_app_secret bootstrap_secret csrf_key demo_password; do
  gen "$f"
done
[ -s "$D/s3_root_user" ] || printf 'lfroot%s' "$(head -c 6 /dev/urandom | od -An -tx1 | tr -d ' \n')" > "$D/s3_root_user"
[ -s "$D/s3_app_access" ] || printf 'lfapp%s' "$(head -c 6 /dev/urandom | od -An -tx1 | tr -d ' \n')" > "$D/s3_app_access"
[ -s "$D/jwt_signing_key.pem" ] || openssl ecparam -name prime256v1 -genkey -noout -out "$D/jwt_signing_key.pem"
# Volume montado somente nos serviços do LogiFlow; leitura pelos usuários não-root de cada serviço.
chmod 755 "$D"
chmod 644 "$D"/* 2>/dev/null || true
echo "segredos prontos"
