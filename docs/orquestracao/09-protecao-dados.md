# 09 — Proteção de dados (repositório público)

## O que nunca vai ao repositório

Credenciais, `.env`, chaves, tokens, logs, transcrições de agentes, briefs, relatórios
de worker, pedidos e vereditos do Codex, resumos de testes, capturas, estado da
orquestração, escalonamentos e detalhes de infraestrutura da VPS.

## Onde ficam

| Conteúdo | Local | Permissão |
|---|---|---|
| Estado, logs, relatórios, evidências | `$ORQ_HOME` (`~/.local/state/logiflow-orq`) | `700`, arquivos `600` |
| Segredos de desenvolvimento/teste | `$ORQ_HOME/segredos/` (gerados aleatoriamente), injetados por `env_file` externo | `600`; bloqueado para workers pelo hook |
| Sessões Claude/Codex | diretórios padrão das CLIs, fora do repositório | padrão das CLIs |

No repositório: apenas `.env.example` sem valores reais.

## Barreiras

1. `.gitignore`: `.env*` (exceto `.env.example`), `*.pem`, `*.key`, `secrets/`, `*.log`, `.orq*`, `playwright-report/`, `test-results/`.
2. Hook pré-commit em cada worktree: gitleaks sobre o staged; bloqueia o commit.
3. Gate de integração: gitleaks sobre o diff do candidato `M`.
4. Antes de qualquer push autorizado: gitleaks sobre todo o intervalo a publicar.
5. Redação de saídas: resumos de testes e logs passam por filtro (connection strings,
   JWT, chaves, senhas, `Authorization`) antes de chegar a worker, Codex ou estado.
6. Somente dados fictícios em seeds, testes e capturas (regra do `AGENTS.md`).
7. Status público (`docs/planejamento/status.md`) contém só ID, commits, comandos,
   contagens de testes e pendências — sem logs nem caminhos internos.
8. Dev/teste expostos apenas em `127.0.0.1`; nenhuma exposição externa sem autorização.

Segredo detectado em commit já publicado é **risco crítico de segurança**:
interrompe a fila, rotaciona a credencial e aciona o proprietário (reescrita de
histórico exige autorização).
