#!/bin/sh
# Provisiona buckets privados e a credencial restrita da aplicação. Idempotente.
set -eu
S=/run/secrets/logiflow
export MC_CONFIG_DIR=/tmp/mc
mc alias set lf "http://minio:9000" "$(cat $S/s3_root_user)" "$(cat $S/s3_root_password)" >/dev/null
for b in lf-quarantine lf-files lf-artifacts; do
  mc mb --ignore-existing "lf/$b" >/dev/null
  mc anonymous set none "lf/$b" >/dev/null
done
mc version enable lf/lf-files >/dev/null
cat > /tmp/policy.json <<'JSON'
{"Version":"2012-10-17","Statement":[
 {"Effect":"Allow","Action":["s3:GetObject","s3:PutObject","s3:DeleteObject","s3:GetObjectVersion"],
  "Resource":["arn:aws:s3:::lf-quarantine/*","arn:aws:s3:::lf-files/*","arn:aws:s3:::lf-artifacts/*"]},
 {"Effect":"Allow","Action":["s3:ListBucket","s3:GetBucketLocation"],
  "Resource":["arn:aws:s3:::lf-quarantine","arn:aws:s3:::lf-files","arn:aws:s3:::lf-artifacts"]}]}
JSON
mc admin policy create lf logiflow-app /tmp/policy.json >/dev/null 2>&1 || true
mc admin user add lf "$(cat $S/s3_app_access)" "$(cat $S/s3_app_secret)" >/dev/null
mc admin policy attach lf logiflow-app --user "$(cat $S/s3_app_access)" >/dev/null 2>&1 || true
echo "armazenamento pronto"
