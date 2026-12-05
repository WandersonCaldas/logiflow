# 06 — Docker, testes e validação visual

A composição da aplicação segue `docs/fundacao/docker.md` (Codex). Este documento
define o **ambiente de execução isolado** em que ela roda.

## Isolamento: daemon Docker dedicado

Prefixo de nome não é mecanismo de segurança. Todo container, rede, volume e
imagem do LogiFlow vive dentro de um **daemon Docker próprio** (`docker:dind`),
invisível aos demais projetos da VPS.

| Camada | Mecanismo |
|---|---|
| Separação | Container `logiflow-dind` com daemon interno; workers e driver usam apenas `DOCKER_HOST` desse daemon. `prune`, `down -v` e limpezas atingem só o dind |
| Teto de recursos | Limites de CPU, memória e PIDs no container dind (ex.: 5 vCPU, 16 GiB, 4096 PIDs) — protege os outros projetos de OOM e saturação |
| Rede | Portas publicadas só em `127.0.0.1:7100-7199`; redes de teste `internal: true` |
| Acesso | Workers só usam o wrapper `orq-docker` (DOCKER_HOST fixo); `docker` direto, `docker.sock`, `--host`, `DOCKER_HOST` bloqueados por allowlist + hook |
| Lint de compose | Antes de cada `up`, `docker compose config` é verificado: proibido `privileged`, `network_mode/pid/ipc: host`, `cap_add` amplo, montagem de `docker.sock`, bind mount fora do worktree, portas fora da faixa, recursos `external` |
| Host | Operações no Docker do host restritas ao container `logiflow-dind` e ao volume `logiflow-dind-data`, por **ID** gravado em `config.json`; nunca `prune`/remoções por filtro no host |
| Rastreabilidade | Labels `org.logiflow.pacote=<ID>` em todos os recursos internos, usados para limpeza por pacote dentro do dind |

O dind requer `--privileged` no host; o risco é contido pelo lint de compose (nenhum
container interno privilegiado ou com montagens do host) e pela allowlist dos
workers. Imagens já em cache no host são transferidas com `docker save | docker load`
para evitar downloads. Plano B, se o dind se mostrar inviável no P-ORQ: wrapper
obrigatório + lint + labels + cgroup dedicado — decisão registrada em `decisoes-tecnicas.md`.

## Isolamento por pacote (dentro do dind)

Projeto Compose `logiflow-<id>` por worktree, com rede, volumes e banco próprios;
caches NuGet/npm compartilhados em volumes nomeados; `mem_limit`, `cpus` e
`pids_limit` por serviço; health checks; `down -v` ao fim dos testes. Ambiente
integrado `logiflow-dev` sobre `main`.

## Gates determinísticos

| Etapa | Bloqueia |
|---|---|
| Lint do compose | Sim |
| Build backend `-warnaserror` e testes unitários | Sim |
| Integração com PostgreSQL real, migrations do zero | Sim |
| Isolamento multi-tenant e permissões (acesso cruzado deve falhar) | Sim |
| Lint, typecheck e testes frontend | Sim |
| E2E + capturas | Sim |
| gitleaks no diff | Sim |
| Vulnerabilidades de dependências (alta/crítica) | Sim |

Saída resumida em `$ORQ_HOME/pacotes/<ID>/testes/<n>.json` (contagens, até 20
falhas truncadas, já redigidas — doc 09).

## Validação visual

Playwright headless no dind percorre as telas do pacote em 1440×900 e 390×844
(vazio, com dados fictícios, erro, carregando). Checagens: sem erro de console, sem
overflow horizontal, axe-core sem violações sérias, estilos restritos aos tokens
de `docs/fundacao/design.md`, regressão visual das telas compartilhadas após a
Fundação. Capturas em `$ORQ_HOME/.../evidencias/` e enviadas ao Codex.
