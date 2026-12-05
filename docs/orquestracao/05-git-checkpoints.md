# 05 — Git, checkpoints e retomada

## Estrutura

| Elemento | Local |
|---|---|
| Checkout principal | `~/projetos/logiflow` — espaço do Codex/proprietário; o driver **não edita** |
| Worktree por pacote | `~/projetos/logiflow-wt/<ID>`, branch `pkg/<ID>-<slug>` a partir de `main` |
| Worktree de integração | `~/projetos/logiflow-wt/_integracao`, HEAD destacado |
| Backup das branches | repositório bare local `$ORQ_HOME/backup.git` (push a cada checkpoint) |

Commits do worker: `<ID>: <ação objetiva>`, trailer `Pacote: <ID>`. Identidade git
do repositório configurada com e-mail `noreply` (repositório público).

## Integração de `APROVADO(H)` (merges serializados)

1. Confere `pkg/<ID> == H`, worktree limpo, aprovação válida.
2. No worktree de integração: checkout de `main` atual (`B`), `git merge --no-ff H`
   → candidato `M`. Conflito → aborta, volta ao worker (`APROVAÇÃO_INVALIDADA`).
3. Gate pré-merge sobre `M`: suíte completa em Docker + gitleaks + compose seguro.
4. Avanço atômico: `git update-ref refs/heads/main M B` (falha se `main` mudou → volta ao passo 2).
   Se o checkout principal estiver em `main`, só avança quando ele estiver limpo,
   via `git -C <principal> merge --ff-only M`; se estiver sujo, a integração aguarda.
5. Gate pós-merge: smoke (subida limpa, migrations do zero, health, E2E crítico) sobre `main == M`.
   Vermelho → `git revert -m 1 M` pelo mesmo caminho atômico, `FALHA_TESTES`.
6. Tag `ckpt/<ID>`; status público atualizado (commit docs-only pelo mesmo caminho);
   limpeza do worktree e dos recursos Docker do pacote.

`main` só avança por fast-forward para commits testados. Cada passo é registrado
no log antes de executado; reinício retoma do passo exato (todos idempotentes).

## Publicação

`git push` para `origin` somente após autorização do proprietário (regra do
`AGENTS.md`). Uma vez autorizado: apenas `main` e tags `ckpt/*`, sem `--force`,
após gitleaks do intervalo a publicar. Branches de trabalho não vão ao remoto público.

## Proibições

`push --force`, `reset --hard`/reescrita de histórico em `main`, merge sem
`APROVADO(H)` válido, merge com gate vermelho, edição do checkout principal.

## Rollback

Por pacote: `git revert` do merge marcado em `ckpt/<ID>`. Estado da orquestração:
snapshot diário de `$ORQ_HOME` (sem segredos) em `$ORQ_HOME/snapshots/`.

## Retomada

| Evento | Comportamento |
|---|---|
| Queda de SSH / fim de sessão | Nenhum efeito (driver não depende de terminal) |
| Reboot | `@reboot` → watchdog → retoma se modo `ATIVO` |
| Limite de uso | `PAUSADO_LIMITE`, retomada automática |
| Driver morto no meio da integração | Retoma do passo registrado |
| Worker morto | Commits preservados; nova sessão com brief + `git log` |
| Parada manual | Nada reinicia até `orq start` (doc 08) |
