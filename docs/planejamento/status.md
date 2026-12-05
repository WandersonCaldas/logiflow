# Status de implementação

Especificação inicial registrada. PK-01 implementado e em revisão independente; demais pacotes aguardam a aprovação do PK-01 conforme o grafo. Todos os módulos M01–M25 e pacotes PK-01–PK-14 estão planejados. A especificação libera início de PK-01 e preparação das frentes subsequentes segundo o grafo. A prontidão de produção depende de implementação, decisões aplicáveis, auditoria e aceite independente.

| Marco | Estado |
| --- | --- |
| Especificação, matriz e pacote inicial | Documentados |
| Infraestrutura, código, migrations e testes automatizados | PK-01 em revisão |
| Entrega mínima ponta a ponta | Planejada |
| Homologação e recuperação | Planejadas |
| Auditoria independente e produção | Planejadas |

Ao entregar cada pacote, adicionar uma linha com ID, estado (`planejado`, `em andamento`, `em revisão`, `aprovado`, `reprovado`), commit, testes em Docker, integrações pendentes e resultado da revisão do Codex. Registrar separadamente o estado do módulo se ele depender de mais de um pacote.

## Pacotes

| Pacote | Estado | Commit | Testes em Docker | Integrações pendentes | Revisão Codex |
| --- | --- | --- | --- | --- | --- |
| PK-01 | em revisão | `70ec476` (branch `pk-01-fundacao`) | CI `infra/scripts/ci.sh` aprovada: 64/64 backend, 36/36 frontend, 40/40 E2E, 0 vulnerabilidades e 0 segredos | M04 (PK-03), M25 (PK-03), M24 (PK-12), SMTP (D05) e módulos donos de arquivos | pendente |

### PK-01 — evidências

Commit avaliado: `70ec4767efde49a237c0065520030a7422cfb72a`. Todos os comandos rodam em containers, a partir da raiz do repositório.

**Testes .NET** — `docker compose -f compose.yaml -f compose.dev.yaml --profile test run --rm test`: 64 de 64 passaram. Cada execução usa um banco `lf_test_*` próprio, com dois tenants, duas filiais e dois clientes. Cobertura:
- **Fundação:** sessão e contexto (NT-03, TE-02-01) e RLS com runtime sem contexto e conexão reaproveitada (NT-01, NT-02).
- **OpenAPI (NT-17):** restrição por ambiente, erro tipado e linha de base de compatibilidade.
- **M02:** TE-02-02 a 06, NT-01, NT-02, NT-03 e NT-07, além da entrega SMTP de ponta a ponta via outbox.
- **M03:** TE-03-01 e 02, NT-01, NT-02 e NT-06 (provisionamento concorrente) e semente.
- **M23:** TE-23-01 a 03, NT-01, NT-05 (arquivos válidos e inválidos, EICAR no ClamAV real, bomba de descompressão), NT-06 (outbox e jobs concorrentes com efeito único) e NT-23 (correlationId).

**Frontend** — lint, `tsc` estrito, Vitest com 36 de 36 testes e `vite build` sem erros. `npm audit --omit=dev` encontrou 0 vulnerabilidades.

**E2E Playwright** (serviço `e2e` sobre a pilha dev completa): 40 de 40 passaram, cobrindo os shells público, administrativo e cliente.
- Viewports de 320, 768, 1280 e 1920 px.
- Verificação axe WCAG 2.2 AA e ausência de rolagem horizontal.
- Fumaça autenticada contra a API real com usuário da semente `seed-demo`.
- Na CI sem credenciais, são 36 testes e a fumaça é ignorada.

**Pilha (NT-10)** — `docker compose -f compose.yaml -f compose.dev.yaml up --build -d --wait`.
- Todos os serviços ficam saudáveis.
- Dados preservados após parar e subir de novo.
- Só o Nginx publica porta, em `127.0.0.1:7100`.
- Produção validada por `config` com variáveis obrigatórias.

**Segurança e dependências** — gitleaks (árvore e histórico) não encontrou nada; `dotnet list package --vulnerable` não encontrou nada. O catálogo de capacidades bate com a matriz de `acesso-*.md`, e a migration está sem mudanças pendentes no modelo.

### PK-01 — integrações pendentes

- **M04 (PK-03):**
  - administração de clientes;
  - recorte de cliente por filial para TA restrito;
  - `GET /admin/clientes/{id}` usado pela TL-02-09;
  - validação integrada do convite inicial de cliente.
  
  O PK-01 entrega o schema mínimo `org.client` e o contrato de habilitação (EP-02-33 a 35).
- **M25 (PK-03):** `GET /admin/calendarios`. O frontend tem fallback para os calendários das filiais visíveis.
- **M10/M12/M13:** registrar `IOrganizacaoDependencyProbe` para bloquear a inativação de filial ou depósito por carga, rota, transferência, coleta ou custódia.
- **Módulos donos de arquivos:** registrar `IFileOwnerResolver` (prova, ocorrência, custódia, privacidade, financeiro). Até lá, upload com `ownerType` retorna 400.
- **M24 (PK-12):** consulta e retenção da trilha de auditoria. O PK-01 já grava a auditoria na mesma transação e o runtime não altera a trilha.
- **D05:** envio SMTP real. O PK-01 usa `DisabledEmailSender`; o compositor de convite e redefinição já está ligado.

### PK-01 — pontos para a revisão do Codex

Lacunas de especificação ou escolhas técnicas adotadas provisoriamente (as de negócio estão em D08–D10):
1. **`TenantView.locale`:** acrescentado para atender o "idioma" da TL-03-01; `projecoes.md` não tem o campo.
2. **Status HTTP:** EP-02-10 e EP-02-17 respondem 200 e EP-02-34 responde 201. Erros de código de convite ou redefinição respondem 422 `REGRA_VIOLADA` com a mesma mensagem.
3. **Motivo na inativação de membro:** EP-02-11 e EP-02-18 não têm campo `reason`, embora a TL-02-04 peça motivo; a UI confirma sem motivo.
4. **MFA em perfil personalizado:** a exigência segue o código do perfil-base (TA, PP, AU, FI). Perfil personalizado com capacidade sensível ainda não exige MFA.
5. **Cancelamento de job:** não há endpoint nem capacidade na spec; existe só `JobService.CancelAsync` para os módulos donos.
6. **Chaves de `emailEvents`:** a spec não as define. Adotei as categorias de RN-23-01 (`incident`, `pickup`, `delivery`, `return`, `sla`, `invoice`, `job`), as mesmas no backend e na UI; o desalinhamento anterior foi corrigido.
7. **Pendências de M03 e M23:** suspensão de tenant (RN-03-01), limpeza de uploads órfãos e expirados, e métricas e alertas de backlog (parte operacional do NT-23).
8. **Deriva da API de leasing:** convivem as assinaturas de leasing antigas e as com relógio (`p_now`); remover as antigas quando nenhum chamador restar.
9. **Desvios técnicos:** registrados em `docs/orquestracao/decisoes-tecnicas.md` (DT-014 a 018).
