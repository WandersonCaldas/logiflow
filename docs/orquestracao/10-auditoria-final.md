# 10 — Auditoria final independente

Iniciada quando todos os pacotes do plano estão `INTEGRADO` (ou `CANCELADO` por decisão).

## 1. Candidato

Tag `rc-<n>` sobre `main`. Toda a auditoria vale **somente** para esse hash.

## 2. Evidências determinísticas (sem LLM)

| Dimensão | Execução em ambiente limpo no dind |
|---|---|
| Instalação | Clone limpo, `compose up` do zero, migrations em banco vazio, seed fictício, health |
| Funcionamento | Suíte completa + E2E dos fluxos ponta a ponta de `docs/operacao/fluxos.md` |
| Segurança | gitleaks no histórico completo, vulnerabilidades de dependências e imagens, varredura DAST baseline na aplicação em execução, testes de isolamento multi-tenant e matriz de permissões |
| UI/UX | Captura de todas as telas (desktop/mobile, estados principais), axe-core, regressão visual |
| Continuidade | Backup e restauração conforme `docs/fundacao/recuperacao.md` |
| Rastreabilidade | Mapa requisito → teste → tela gerado dos IDs em código/testes contra `docs/rastreabilidade-funcional.md` |

## 3. Auditoria Codex

Quatro chamadas independentes, read-only, esforço `high`, com evidências resumidas:

1. Requisitos e regras de negócio (cobertura da rastreabilidade, RN, aceites).
2. Segurança, privacidade, multi-tenant e auditoria.
3. UI/UX e aderência ao design system.
4. Integração, operação e RNF (instalação, desempenho, recuperação).

Inclui reavaliação de todos os itens `media`/`baixa` registrados durante os pacotes.

## 4. Correções

Itens `alta`/`bloqueante` (e `media` que o Codex mantiver) viram pacotes `COR-*`
no fluxo normal. Novo `rc-<n+1>`: repete as evidências determinísticas por inteiro
e reaudita as dimensões reprovadas por completo e as aprovadas de forma incremental
(diff entre candidatos). Limite: 3 rodadas; depois, escalonamento.

## 5. Conclusão

Com as quatro dimensões aprovadas no mesmo hash: tag `v<versão>-candidata`, relatório
resumido ao proprietário. Nenhuma ação em produção sem autorização.
