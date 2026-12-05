# Decisões técnicas da orquestração

Decisões de negócio ficam em `docs/planejamento/decisoes.md` (registro único do Codex).

| # | Decisão | Motivo |
|---|---|---|
| DT-001 | Driver determinístico (Python stdlib) acionado por cron, não por sessão interativa/tmux | Retomada após SSH/reboot/limites; coordenação sem tokens |
| DT-002 | Workers `claude -p` por pacote em worktree isolado | Contexto pequeno, encerrável, retomável |
| DT-003 | Validação `codex exec -s read-only` com `--output-schema` e eco do hash | Independência e veredito parseável vinculado ao commit |
| DT-004 | `crontab` do usuário com watchdog que respeita o modo manual | Sem linger nem sudo; `stop` não é revertido |
| DT-005 | Daemon Docker dedicado (dind) com teto de recursos | Isolamento real dos demais projetos da VPS |
| DT-006 | `main` avança só por fast-forward atômico (`update-ref` CAS) para candidatos testados | Estabilidade; não interfere no checkout principal do Codex |
| DT-007 | Rollback só por `git revert`; checkpoints `ckpt/<ID>` | Histórico nunca reescrito |
| DT-008 | Estado e artefatos internos fora do repositório (`$ORQ_HOME`, `700`) | Repositório público |
| DT-009 | `sonnet` padrão; `opus` por complexidade/escalonamento; `haiku` em conversões | Custo proporcional |
| DT-010 | Item `alta`/`bloqueante` reprova mesmo com veredito APROVADO | Gate de merge inequívoco |
| DT-011 | Supervisor autônomo antes de escalar a humano (máx. 2 intervenções) | Autonomia técnica |
| DT-012 | Branches de trabalho só em backup local; remoto recebe `main`/tags após autorização | Repositório público e regra do `AGENTS.md` |
| DT-013 | Dúvidas de negócio e status público nos registros do Codex (`docs/planejamento/`) | Fonte única, conforme `AGENTS.md` |
| DT-014 | PK-01 executado diretamente por ordem do proprietário, com o host Docker da VPS (projeto Compose `logiflow`, porta só em loopback 7100), sem dind nem validação prévia P-ORQ | Instrução explícita do proprietário; isolamento por projeto, redes internas e volumes dedicados |
| DT-015 | Frentes paralelas em worktrees com `--no-deps` sobre os serviços de dados compartilhados; banco `lf_test_*` descartável por execução; migrations e merge centralizados no orquestrador | Paralelismo sem recriar serviços nem colidir dados |
| DT-016 | Segredos de desenvolvimento com permissão 644 no volume dedicado; produção usa diretório do operador (`LOGIFLOW_SECRETS_DIR`) | Serviços com UIDs distintos leem o volume dev; nunca usado fora do desenvolvimento |
| DT-017 | MFA desligado em Development (`EnforceMfa=false`); testes de integração rodam com MFA obrigatório | Spec exige TOTP por papel privilegiado em produção; demo navegável sem autenticador |
| DT-018 | Commits locais com identidade genérica `Claude Code <noreply@anthropic.com>` | VPS sem identidade Git; repositório público não deve expor e-mail pessoal |
