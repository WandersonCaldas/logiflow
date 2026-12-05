# 07 — Economia de tokens

| Regra | Mecanismo |
|---|---|
| Coordenação sem LLM | Fila, gates, merges, retentativas e resumos de log são código |
| Modelo proporcional à tarefa | Tabela de seleção (doc 03): `sonnet` padrão, `opus` só para alta complexidade/escalonamento/supervisor, `haiku` para conversões simples |
| Contexto mínimo | `brief.md` por pacote: objetivo, critérios, **referências** arquivo#seção, escopo, arquivos compartilhados. Regras gerais já estão em `CLAUDE.md`/`AGENTS.md` |
| Instruções de orquestração curtas | `worker-instrucoes.md` (< 40 linhas) via `--append-system-prompt-file` |
| Reaproveitar análise | Correções por `--resume`; sessão nova recebe só diagnóstico condensado |
| Saídas estruturadas | Testes, relatório do worker e veredito Codex em JSON com schema |
| Codex mínimo | Só com gates verdes; um por ciclo; incremental; meta ≤ 1,5 por pacote (doc 04) |
| Sem agentes ociosos | Processo termina ao retornar; nada fica aguardando |
| Paralelismo com propósito | Só frentes independentes do plano, máx. 3 |
| Teto de custo | `--max-budget-usd` por execução; acumulado por pacote; estouro → `BLOQUEADO` |
| Supervisor raro | Só em `BLOQUEADO`, máx. 2 intervenções por pacote |

Qualidade, segurança e completude não são reduzidas: as regras cortam repetição
e contexto inútil, não etapas.
