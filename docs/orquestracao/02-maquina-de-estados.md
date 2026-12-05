# 02 — Máquina de estados

## Fluxo principal

```
PENDENTE ─(deps INTEGRADAS)─► DISPONÍVEL ─(slot)─► EM_EXECUÇÃO ─(worker ok)─► EM_TESTES
  ─(gates verdes, hash H)─► EM_VALIDAÇÃO ─(Codex aprova H, sem alta/bloqueante)─► APROVADO(H)
  ─► EM_INTEGRAÇÃO ─(candidato M testado, main avançado)─► INTEGRADO
```

## Estados de exceção

| Estado | Entrada | Saída |
|---|---|---|
| `FALHA_TESTES` | Gate vermelho | → `EM_EXECUÇÃO` (correção, sessão retomada) |
| `REPROVADO` | Veredito REPROVADO, ou qualquer item `alta`/`bloqueante` | → `EM_EXECUÇÃO` com itens como tarefa |
| `APROVAÇÃO_INVALIDADA` | HEAD da branch ≠ H, worktree sujo ou conflito na integração | → `EM_TESTES` (revalidação incremental) |
| `PAUSADO_LIMITE` | Limite de uso Claude/Codex | → estado anterior após `retomar_em` |
| `FALHA_INFRA` | Docker/rede/disco/OOM | → estado anterior com backoff |
| `BLOQUEADO` | Limite de tentativas técnico esgotado | → supervisor autônomo (doc 03) |
| `AGUARDANDO_HUMANO` | Supervisor esgotou intervenções | Requer ação do proprietário/Codex |
| `BLOQUEADO_NEGÓCIO` | Dúvida registrada em `docs/planejamento/decisoes.md` | → `DISPONÍVEL` quando a decisão constar como respondida |
| `CANCELADO` | Decisão do proprietário/Codex | Final |

Nenhum bloqueio de pacote paralisa a fila: os demais pacotes disponíveis seguem.
Pausas manuais (doc 08) prevalecem sobre qualquer transição automática.

## Limites (em `config.json`)

| Contador | Limite | Ao estourar |
|---|---|---|
| Ciclos teste→correção por tentativa | 4 | Nova tentativa (sessão nova, modelo superior) |
| Tentativas de implementação | 3 | `BLOQUEADO` |
| Reprovações do Codex | 3 | `BLOQUEADO` |
| Falhas de infra consecutivas | 5 (backoff 2→60 min) | `BLOQUEADO`; se global, pausa a fila |
| Intervenções do supervisor por pacote | 2 | `AGUARDANDO_HUMANO` |
| Worker sem saída (heartbeat) | 20 min | Mata, conta falha |
| Duração máxima de worker | 120 min | Idem |
| Custo acumulado por pacote | `config.custo_max_pacote` | `BLOQUEADO` |

## Persistência

Estado privado em `$ORQ_HOME` (`~/.local/state/logiflow-orq`, `chmod 700`, fora do repositório):

```
config.json            controle.json (modo manual)     fila.json
agentes.json           orq.lock                        eventos.jsonl (global)
pacotes/<ID>/
  estado.json          brief.md          eventos.jsonl
  worker-<n>.jsonl     relatorio-<n>.json
  testes/<n>.json      validacao/<n>-{pedido.md,veredito.json}
  evidencias/
```

Escrita atômica (temporário + `rename`). Cada transição é registrada no log antes
de aplicada, com o **passo** atual (ex.: `integracao:candidato_testado`), para que
um driver reiniciado continue do passo exato. Reconciliação ao iniciar: PID morto →
falha e reagenda; worktree ausente → recria da branch; recursos Docker sem pacote
ativo → removidos dentro do dind.
