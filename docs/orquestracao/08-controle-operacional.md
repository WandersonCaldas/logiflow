# 08 — Controle operacional

## Comandos

| Comando | Efeito |
|---|---|
| `orq start` | Modo `ATIVO`; inicia o driver (se não estiver rodando) |
| `orq pause` | Modo `PAUSADO`: não inicia workers, validações nem integrações; executa até o fim apenas o passo atômico corrente e as chamadas já em curso |
| `orq resume` | `PAUSADO` → `ATIVO` |
| `orq stop` | Modo `PARADO`: encerra workers (SIGTERM, depois SIGKILL em 60 s), conclui ou desfaz o passo atômico corrente, para o driver e o ambiente dind de testes |
| `orq status` | Tabela de pacotes (estado, tentativas, modelo, custo, validações), agentes ativos, modo, pausas por limite, escalonamentos e dúvidas abertas — sem LLM |

`stop` e `start` também aceitam `--motivo "<texto>"`, registrado no log.

## Modo manual × cron

`$ORQ_HOME/controle.json` = `{modo, por, em, motivo}`.

- Cron (`@reboot` e `*/5`) executa apenas `orq watchdog`, que **sai imediatamente**
  se o modo não for `ATIVO`. Assim, `stop` e `pause` nunca são revertidos por reboot ou cron.
- Somente `orq start`/`orq resume` voltam ao modo `ATIVO`.
- `PAUSADO_LIMITE` é automático e por pacote/fila; não altera o modo manual.

## Checklist de ativação

Executado após aprovação dos requisitos e autorização do proprietário:

1. P-ORQ aprovado pelo Codex e bateria do doc 11 verde.
2. `$ORQ_HOME` criado com `chmod 700`; `umask 077` no driver.
3. Identidade git `noreply`; `.gitignore` e hooks de pré-commit (gitleaks) instalados.
4. Container `logiflow-dind` criado com limites; imagens carregadas.
5. Fila importada de `docs/planejamento/pacotes.md` e validada.
6. Instalação das linhas no `crontab` do usuário.
7. `orq start`.
