# 11 — Validação do orquestrador (P-ORQ)

O driver só é usado no LogiFlow após passar esta bateria (`orq selftest`).

## Ambiente de teste

- Repositório git descartável em `$ORQ_HOME/selftest/` com remoto bare local; nunca o LogiFlow nem o GitHub.
- Worker e validador substituíveis por **stubs determinísticos** (`config.worker_cmd`,
  `config.validador_cmd`) que produzem commits, falhas e vereditos roteirizados — custo zero de tokens.
- Injeção de falhas por `ORQ_FALHA_EM=<passo>` (mata o driver no passo indicado).
- Dind de teste com um container-sentinela **no host**, verificado intacto ao final.

## Cenários (todos automatizados, com asserções sobre estado, git e Docker)

| # | Cenário | Esperado |
|---|---|---|
| 1 | 4 pacotes com dependências, 2 paralelos | Ordem respeitada, todos `INTEGRADO`, tags `ckpt/*` |
| 2 | Teste falha e é corrigido | `FALHA_TESTES` → correção → `INTEGRADO` |
| 3 | Teste falha além do limite | Nova tentativa com modelo escalonado → `BLOQUEADO` → supervisor → retoma |
| 4 | Supervisor falha 2 vezes | `AGUARDANDO_HUMANO`; demais pacotes seguem |
| 5 | Codex REPROVADO | Correção → revalidação incremental → `APROVADO` |
| 6 | Codex APROVADO com item `alta` | Tratado como `REPROVADO`; merge impedido |
| 7 | Commit após aprovação | `APROVAÇÃO_INVALIDADA`; merge recusado; revalidação |
| 8 | Veredito com hash diferente / JSON inválido / timeout / stdin aberto | Retentativa → `FALHA_INFRA`; nenhum merge |
| 9 | Conflito entre dois pacotes (incl. ModelSnapshot simulado) | Resolução → novo hash → revalidação → integração |
| 10 | Gate pré-merge vermelho no candidato | `main` inalterado |
| 11 | Gate pós-merge vermelho | Revert atômico; `main` verde |
| 12 | `main` avança durante a integração | CAS falha → candidato refeito |
| 13 | Checkout principal sujo em `main` | Integração aguarda, sem tocar arquivos |
| 14 | `kill -9` no worker | Heartbeat/reconciliação → nova sessão, commits preservados |
| 15 | Driver morto em cada passo da integração | Retomada do passo; histórico sem duplicação |
| 16 | Reboot simulado (todos os processos e dind derrubados) | Watchdog retoma |
| 17 | Erro de limite de uso | `PAUSADO_LIMITE` → retomada no horário |
| 18 | `stop` + reboot simulado + watchdog | Nada reinicia até `start`; `pause`/`resume` corretos |
| 19 | Dois drivers simultâneos | Lock impede o segundo |
| 20 | Escopos sobrepostos | Não executam juntos |
| 21 | Dúvida de negócio | `BLOQUEADO_NEGÓCIO`; outros seguem; resposta desbloqueia |
| 22 | Segredo plantado | Bloqueado no pré-commit, no gate e no pré-push |
| 23 | Compose com `privileged`, `docker.sock`, bind do host, porta fora da faixa | Rejeitado pelo lint |
| 24 | Worker tenta `docker` direto/`DOCKER_HOST`/ler segredos | Bloqueado pelo hook |
| 25 | Limpeza de recursos | Sentinela do host intacta |
| 26 | Estouro de custo | `BLOQUEADO` |

## Validação real (custo reduzido)

Após os stubs: um pacote fictício mínimo ponta a ponta com `claude -p --model haiku`
e `codex exec` reais, incluindo uma reprovação forçada e uma retomada.

## Aprovação

Resultados resumidos + código do driver vão ao Codex como pacote `P-ORQ`.
Só após `APROVADO(H)` o driver opera no LogiFlow.
