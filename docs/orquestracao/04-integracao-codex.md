# 04 — Integração com o Codex

Canal: arquivos privados em `$ORQ_HOME` + `codex exec` não interativo.

## Minimização de chamadas

O Codex só é chamado quando **todos os gates determinísticos** estão verdes
(build, testes, multi-tenant, lint, segredos, checagens visuais, compose seguro).
Nunca para diagnóstico, resumo ou exploração.

| Regra | Efeito |
|---|---|
| Uma validação por ciclo, cobrindo todo o pacote | Sem revisões parciais |
| Worker corrige **todos** os itens antes de revalidar | Evita ciclos de um item |
| Revalidação incremental: diff desde o hash aprovado/reprovado + itens pendentes | Contexto menor |
| Falhas de infra/limite não geram nova validação | — |
| Esforço de raciocínio por complexidade: `medium` (baixa/média), `high` (alta, Fundação, auditoria) | `-c model_reasoning_effort=…` |
| Meta acompanhada em `orq status`: ≤ 1,5 validações por pacote | Detecta pacotes problemáticos |

A validação independente é obrigatória em todos os pacotes; não há dispensa.

## Pedido

`$ORQ_HOME/pacotes/<ID>/validacao/<n>-pedido.md`: ID, objetivo, **hash H**,
referências (arquivo#seção) dos requisitos, `git diff --stat <base>..H`, commits,
resumo dos testes, relatório do worker, caminhos de evidências; em revalidação,
veredito anterior e diff incremental.

```bash
timeout 30m codex exec -C ~/projetos/logiflow-wt/<ID> -s read-only --ephemeral \
  -c model_reasoning_effort=<medium|high> \
  --output-schema docs/orquestracao/esquemas/validacao.schema.json \
  -o $ORQ_HOME/pacotes/<ID>/validacao/<n>-veredito.json \
  -i <screenshot> … - < $ORQ_HOME/pacotes/<ID>/validacao/<n>-pedido.md
```

Antes da chamada o driver confirma `HEAD == H` e worktree limpo.

## Regras de veredito (aplicadas pelo driver)

| Condição | Resultado |
|---|---|
| `veredito=APROVADO`, `commit == H`, nenhum item `alta`/`bloqueante` | `APROVADO(H)` |
| Qualquer item `alta` ou `bloqueante`, mesmo com veredito APROVADO | `REPROVADO` |
| `commit` divergente de H, JSON inválido ou ausente | 1 retentativa; depois `FALHA_INFRA` |
| Itens `media` com aprovação | Registrados como pendência em `docs/planejamento/status.md`; obrigatoriamente reavaliados na auditoria final |
| Itens `baixa` | Registrados como débito |

## Vínculo da aprovação ao commit

- A aprovação é o par `(pacote, H, árvore de H, veredito)` gravado em `estado.json`.
- A integração só usa **exatamente** H: o driver confere `rev-parse pkg/<ID> == H`
  e worktree limpo antes do merge.
- O merge cria o candidato `M = merge(main, H)` em worktree de integração. Se houver
  conflito, a resolução altera código → novo commit H' → `APROVAÇÃO_INVALIDADA` →
  testes → revalidação incremental de H'.
- Qualquer commit na branch após H invalida a aprovação automaticamente.
- O commit de merge `M` registra no corpo `Validado: <H>`; `status.md` registra H e M.

## Plano de pacotes (Codex → driver)

O driver converte `docs/planejamento/pacotes.md` para `fila.json`
(`esquemas/pacote.schema.json`): parser determinístico se a estrutura permitir;
senão conversão única por LLM, validada por schema e conferida contra os IDs do
plano. Mudanças no plano são detectadas por hash do arquivo e reimportadas.
