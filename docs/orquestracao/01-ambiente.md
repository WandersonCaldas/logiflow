# 01 — Ambiente verificado (2026-12-05)

Informações de infraestrutura limitadas ao necessário (repositório público).

## Capacidades confirmadas

| Item | Resultado |
|---|---|
| Host | Linux x86_64, 8 vCPU, 31 GiB RAM, sem swap, disco com folga ampla |
| Docker | Engine 29.x + Compose v5; usuário com acesso ao daemon |
| Imagens em cache no host | .NET SDK/ASP.NET 10, PostgreSQL 17/18, Node 22/24, Playwright |
| Git | git 2.43; `gh` autenticado; remoto `origin` |
| Claude Code headless | `claude -p --output-format json` OK; retorna `session_id`, custo e erro; aliases `haiku`/`sonnet`/`opus` |
| Codex headless | `codex exec -s read-only --output-schema … -o …` OK; JSON conforme `esquemas/validacao.schema.json` |
| Retomada de sessões | `claude --resume <id>`; `codex exec resume <id>` |
| Supervisão | `cron` ativo, `flock`, Python 3.12 stdlib |

## Impedimentos e tratamento

| # | Item | Tratamento |
|---|---|---|
| I1 | `codex exec` aguarda stdin se aberto (travamento reproduzido) | Sempre `</dev/null` ou arquivo em stdin, com `timeout` |
| I2 | `systemd --user` sem linger e sem sudo sem senha | `crontab` do usuário (`@reboot` + `*/5`) respeitando o modo manual (doc 08) |
| I3 | VPS compartilhada com outros projetos, portas e recursos em uso | Daemon Docker dedicado (dind) com limites de CPU/RAM e portas só em loopback (doc 06) |
| I4 | Sem swap; builds .NET pesados | Teto de recursos do dind + máx. 3 workers + checagem de memória livre |
| I5 | Limites de uso Claude/Codex | `PAUSADO_LIMITE` com retomada automática |
| I6 | Imagem Playwright em cache é antiga | Versão fixada na Fundação; imagens carregadas no dind |
| I7 | Checkout principal usado pelo Codex com alterações não commitadas | Driver nunca edita o checkout principal; integração por fast-forward somente quando limpo (doc 05) |
| I8 | Overhead fixo do Codex (~17 mil tokens/chamada) | Chamadas mínimas (doc 04) |

Nenhum impedimento bloqueia a orquestração automatizada.
