# Orquestração do LogiFlow — Estratégia

Status: **APROVADA PRELIMINARMENTE** — ativação aguarda requisitos do Codex
aprovados e autorização expressa do proprietário. Cron **não** ativado.

## Índice

| Documento | Conteúdo |
|---|---|
| [01-ambiente.md](01-ambiente.md) | Capacidades verificadas e impedimentos |
| [02-maquina-de-estados.md](02-maquina-de-estados.md) | Estados, transições, limites de retentativa |
| [03-execucao-agentes.md](03-execucao-agentes.md) | Driver, workers, seleção de modelos, supervisor |
| [04-integracao-codex.md](04-integracao-codex.md) | Validação independente, vínculo ao commit, severidades |
| [05-git-checkpoints.md](05-git-checkpoints.md) | Branches, integração, rollback, retomada |
| [06-docker-testes-visual.md](06-docker-testes-visual.md) | Isolamento Docker, testes, validação visual |
| [07-economia-tokens.md](07-economia-tokens.md) | Regras de contexto e custo |
| [08-controle-operacional.md](08-controle-operacional.md) | Comandos `start/stop/pause/resume/status` |
| [09-protecao-dados.md](09-protecao-dados.md) | Repositório público: segredos, logs, estado |
| [10-auditoria-final.md](10-auditoria-final.md) | Auditoria independente do produto completo |
| [11-validacao-orquestrador.md](11-validacao-orquestrador.md) | Testes do orquestrador com pacotes fictícios |
| [decisoes-tecnicas.md](decisoes-tecnicas.md) | Registro de decisões técnicas |
| [esquemas/](esquemas/) | Contratos JSON |

## Alinhamento com a especificação do Codex

Fontes canônicas mantidas pelo Codex, que a orquestração **consome e não altera**
(exceto registros previstos em `AGENTS.md`):

| Assunto | Fonte |
|---|---|
| Papéis e regras de trabalho | `AGENTS.md`, `CLAUDE.md` |
| Plano, ordem e paralelismo dos pacotes | `docs/planejamento/pacotes.md` |
| Registro único de dúvidas/decisões de negócio | `docs/planejamento/decisoes.md` |
| Status público dos pacotes | `docs/planejamento/status.md` |
| Composição Docker da aplicação | `docs/fundacao/docker.md` |
| Política de segurança | `docs/fundacao/seguranca.md` |

## Decisão central

Coordenação por um **driver determinístico** (`orq`, Python 3.12 só biblioteca
padrão), com estado privado em disco fora do repositório. LLMs só onde há
julgamento: implementar/corrigir (worker Claude), destravar (supervisor Claude) e
validar/auditar (Codex). Fila, dependências, testes, gates, merges, checkpoints e
retentativas são código.

```
cron (@reboot, */5) ─► orq watchdog ─► [modo ATIVO?] ─► flock ─► orq run
   ├─ reconcilia estado × realidade
   ├─ libera pacotes (deps INTEGRADAS) e inicia workers (≤3, modelo por complexidade)
   ├─ testes e gates determinísticos em Docker isolado (dind)
   ├─ validação Codex vinculada ao hash do commit
   ├─ integra em main por fast-forward atômico após gates
   └─ BLOQUEADO → supervisor autônomo → só então intervenção humana
```

## Ordem de ativação

1. **P-ORQ** — implementar driver, wrappers, dind, hooks; passar a bateria de
   [11-validacao-orquestrador.md](11-validacao-orquestrador.md); validação Codex do P-ORQ.
2. Checklist de ativação ([08](08-controle-operacional.md#checklist-de-ativação)) e autorização do proprietário.
3. Pacotes conforme `docs/planejamento/pacotes.md` (Fundação sequencial; módulos em paralelo).
4. Auditoria final ([10](10-auditoria-final.md)).
