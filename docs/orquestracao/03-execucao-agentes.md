# 03 — Execução dos agentes

## Componentes

| Componente | Forma | Ciclo de vida |
|---|---|---|
| Driver `orq` | `scripts/orq/` (Python stdlib) | Processo único (flock), iniciado por `orq start` ou watchdog do cron |
| Worker | `claude -p` no worktree do pacote | Um por pacote em execução; encerrado ao retornar |
| Supervisor | `claude -p` acionado pelo driver em `BLOQUEADO` | Uma chamada por intervenção |
| Validador/Auditor | `codex exec -s read-only` | Uma chamada por validação |
| Sessão interativa | Claude Code humano-assistida | Opcional; nada depende dela |

## Seleção de modelos (determinística)

`complexidade` vem do plano do Codex; se ausente, o driver calcula: `alta` se o
escopo toca autenticação, permissões, multi-tenant, financeiro (faturamento,
comissões, tarifas), migrations de entidades compartilhadas ou infraestrutura;
`baixa` se só UI/CRUD de um módulo sem regra nova; senão `media`.

| Tarefa | Modelo inicial | Escalonamento |
|---|---|---|
| Implementação `baixa` | `sonnet` | `opus` na 3ª tentativa |
| Implementação `media` | `sonnet` | `opus` na 2ª tentativa |
| Implementação `alta` e Fundação | `opus` | — |
| Correção de testes (lint/tipos/formatação) | modelo da sessão (retomada) | — |
| Resolução de conflito de merge / regeneração de migration | `sonnet` | `opus` se falhar |
| Supervisor | `opus` | — |
| Conversão do plano markdown → `fila.json` (uma vez) | `haiku`, conferido por validação de schema | `sonnet` se inválido |
| Resumo de logs e falhas | **sem LLM** (parser determinístico) | — |

Aliases (`haiku`/`sonnet`/`opus`) ficam em `config.json`, ajustáveis sem mudar código.

## Invocação do worker

```bash
cd ~/projetos/logiflow-wt/<ID>
timeout 120m claude -p --model <modelo> --output-format stream-json --verbose \
  --permission-mode acceptEdits --settings $ORQ_HOME/worker.settings.json \
  --append-system-prompt-file $ORQ_HOME/worker-instrucoes.md \
  --add-dir $ORQ_HOME/pacotes/<ID>/saida --max-budget-usd <teto> \
  < $ORQ_HOME/pacotes/<ID>/brief.md > $ORQ_HOME/pacotes/<ID>/worker-<n>.jsonl
```

- O worker lê `CLAUDE.md`/`AGENTS.md` do repositório (regras do Codex) e o brief.
- Grava o relatório (`esquemas/relatorio-worker.schema.json`) em `$ORQ_HOME/.../saida/`
  — nunca dentro do worktree.
- `worker.settings.json`: allowlist `Read/Edit/Write/Glob/Grep`, `Bash(orq-docker *)`,
  `Bash(git add|commit|status|diff|log *)`; nega `git push`, `git rebase`, `git reset`,
  `git checkout`, `docker` direto, `rm -rf`. Hook `PreToolUse` (`orq-guard`) rejeita
  comandos com `docker.sock`, `DOCKER_HOST`, `--host`, caminhos fora do worktree
  ou leitura de `$ORQ_HOME/segredos`.
- Correções: `claude -p --resume <session_id>` com falhas resumidas.
- Heartbeat: mtime do `worker-<n>.jsonl`.

## Supervisor autônomo

Acionado automaticamente quando um pacote entra em `BLOQUEADO` ou em `FALHA_INFRA` global.
Recebe dossiê curto: estado, últimos 2 resumos de teste, últimos itens do Codex,
`git log` da branch, eventos recentes.

Pode: reescrever o brief com diagnóstico, dividir a tarefa em passos, trocar
modelo, reiniciar recursos LogiFlow no dind, reconstruir o dind, ajustar limites
de tempo, corrigir diretamente o código no worktree do pacote, e reiniciar
contadores **uma** vez por pacote.

Não pode: alterar requisitos/regras, aprovar pacote, ignorar gate, tocar recursos
Docker fora do dind, publicar no remoto, alterar `main`.

Resultado (`RETOMAR` | `DÚVIDA_NEGÓCIO` | `ESCALAR`) em JSON. Após 2 intervenções
sem sucesso: `AGUARDANDO_HUMANO`, com resumo em `$ORQ_HOME/escalonamentos.md`
(exibido em `orq status`). Dúvidas de negócio vão para `docs/planejamento/decisoes.md`.

## Paralelismo e conflitos

- Máximo 3 workers; inicia só com memória disponível no dind acima do mínimo configurado.
- Frentes paralelas conforme a seção de paralelismo de `docs/planejamento/pacotes.md`.
  O driver ainda impede simultaneidade de pacotes com `escopo` sobreposto.
- Arquivos compartilhados declarados no plano (ex.: ModelSnapshot, registro de
  módulos) têm um único dono por vez; migrations são regeneradas sobre `main`
  atualizado quando houver conflito (reabre validação — doc 04).
