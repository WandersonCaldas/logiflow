#!/bin/sh
# Executado só na criação do volume. Papéis segregados: migrator (dono, BYPASSRLS), runtime (sem bypass), backup.
set -eu
MIG=$(cat /run/secrets/logiflow/db_migrator_password)
RUN=$(cat /run/secrets/logiflow/db_runtime_password)
BKP=$(cat /run/secrets/logiflow/db_backup_password)
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v mig="$MIG" -v run="$RUN" -v bkp="$BKP" <<'SQL'
CREATE ROLE logiflow_migrator LOGIN BYPASSRLS CREATEDB PASSWORD :'mig';
CREATE ROLE logiflow_runtime LOGIN NOBYPASSRLS PASSWORD :'run';
CREATE ROLE logiflow_backup LOGIN BYPASSRLS PASSWORD :'bkp';
CREATE DATABASE logiflow OWNER logiflow_migrator;
REVOKE ALL ON DATABASE logiflow FROM PUBLIC;
GRANT CONNECT ON DATABASE logiflow TO logiflow_runtime, logiflow_backup;
SQL
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname logiflow <<'SQL'
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
CREATE EXTENSION IF NOT EXISTS btree_gist;
CREATE EXTENSION IF NOT EXISTS unaccent;
SQL
# Bancos de teste criados pelo migrator herdam as extensões.
psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname template1 -c "CREATE EXTENSION IF NOT EXISTS btree_gist" -c "CREATE EXTENSION IF NOT EXISTS unaccent"
