#!/bin/sh
# CI do LogiFlow — tudo em containers. Uso, na raiz do repositório:
#   sh infra/scripts/ci.sh            # validações, segredos, dependências, testes .NET, frontend, imagens
#   CI_E2E=1 sh infra/scripts/ci.sh   # inclui E2E Playwright sobre a pilha dev em execução
# Requer a pilha de dados dev ativa (postgres, minio, scan): docker compose -f compose.yaml -f compose.dev.yaml up -d --wait postgres init-storage scan
set -eu
cd "$(dirname "$0")/../.."
DC="docker compose -f compose.yaml -f compose.dev.yaml"
GITLEAKS=ghcr.io/gitleaks/gitleaks:v8.28.0
NODE=node:24.22.3-alpine
U="$(id -u):$(id -g)"
step() { printf '\n==> %s\n' "$1"; }

step "Compose: validação dev e produção"
$DC config -q
LOGIFLOW_VERSION=ci LOGIFLOW_DOMAIN=ci.exemplo.test LOGIFLOW_SECRETS_DIR=/nonexistent LOGIFLOW_TLS_DIR=/nonexistent \
  docker compose -f compose.yaml -f compose.prod.yaml config -q

step "Segredos: árvore e histórico (gitleaks)"
docker run --rm -u "$U" -v "$PWD":/repo $GITLEAKS dir /repo --config /repo/.gitleaks.toml --no-banner --redact
GITDIR=$(git rev-parse --git-common-dir); GITDIR=$(cd "$GITDIR" && pwd)
docker run --rm -u "$U" -v "$PWD":/repo -v "$GITDIR":"$GITDIR":ro $GITLEAKS git /repo --config /repo/.gitleaks.toml --no-banner --redact

step "Catálogo de capacidades sincronizado com a matriz"
docker run --rm -u "$U" -v "$PWD":/w -w /w alpine:3.22 sh infra/scripts/gen-capabilities.sh >/dev/null
git diff --exit-code -- src/LogiFlow.Api/Infrastructure/Security/CapabilityCatalog.g.cs

step "Backend: build, testes (unitários, integração, OpenAPI) e dependências vulneráveis"
$DC --profile test run --rm test
$DC --profile test run --rm --no-deps test sh -c \
  "dotnet list LogiFlow.slnx package --vulnerable --include-transitive 2>&1 | tee /tmp/vuln.txt; ! grep -qE '(High|Critical)' /tmp/vuln.txt"

if [ -f src/LogiFlow.Web/package.json ]; then
  step "Frontend: lint, tipos, testes, build e auditoria"
  docker run --rm -u "$U" -v "$PWD/src/LogiFlow.Web":/app -v logiflow_web_node_modules:/app/node_modules -v logiflow_npm_cache:/tmp/npm-cache -w /app -e npm_config_cache=/tmp/npm-cache $NODE sh -c \
    "npm ci --no-audit --no-fund && npm run lint && npm run typecheck && npm test -- --run && npm run build && npm audit --omit=dev --audit-level=high"
fi

step "Imagens de release"
docker build -q -f infra/docker/api.Dockerfile --target runtime -t logiflow/api:ci . >/dev/null
[ -f src/LogiFlow.Web/package.json ] && docker build -q -f infra/docker/web.Dockerfile --target runtime -t logiflow/web:ci . >/dev/null

if [ "${CI_E2E:-0}" = "1" ]; then
  step "E2E Playwright (pilha dev completa)"
  $DC up --build -d --wait
  $DC --profile test run --rm e2e
fi

printf '\nCI concluída com sucesso.\n'
