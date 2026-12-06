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
| PK-01 | em revisão | `ffc59b1` (integrado à `main` em `42ecc23`) | CI `infra/scripts/ci.sh` aprovada: 68/68 backend, 36/36 frontend, 40/40 E2E, 0 vulnerabilidades e 0 segredos | M04 (PK-03), M25 (PK-03), M24 (PK-12), SMTP (D05) e módulos donos de arquivos | pendente |
| PK-02 | em revisão | `9af9d5d` (integrado à `main` em `42ecc23`; índigo em `3ee93a2`) | Vitest 51/51; E2E sobre o build 148/148 (4 ignorados sem credenciais); E2E na pilha dev 112/112 (40 de build ignorados); Lighthouse mobile mediana LCP 2,10 s (/) e 1,95 s (/demonstracao), CLS ≤ 0,008 | `og:image` sem arte aprovada; SBOM e avisos .NET no PK-14; revisão manual com leitor de tela | pendente |
| PK-03 | em revisão | `0f972a3` (integrado à `main`) | Backend 57/57 unitários + 103/103 integração na `main` integrada; Vitest 75/75; E2E sobre o build 164/164 (4 ignorados); gitleaks limpo; OpenAPI só acréscimos | Sondas de dependência (PK-04/07/08), registro de exceção de cobertura (PK-04), pausas e snapshot de SLA (PK-04/11), restrição de contato em notificações e cobrança (M23/PK-10) | pendente |
| PK-12 (base) | em revisão | `96438f5` (integrado à `main`) | Backend 42/42 unitários + 86/86 integração; Vitest 58/58; E2E sobre o build 156/156 (4 ignorados); gitleaks limpo; OpenAPI só acréscimos | Fontes de dados pessoais e retenção de cadastros (PK-03), retenção de importações (PK-06), trilhas de fatura e comprovante (PK-09/PK-10), expurgo em backup (PK-14), agendamento do expurgo (D04) | pendente |
| PK-05 | em revisão | `e1ee426` (integrado à `main`) | Backend 81/81 unitários + 108/108 integração na `main` integrada; Vitest 86/86; E2E sobre o build 168/168 (4 ignorados); gitleaks limpo; OpenAPI só acréscimos | Captura de preço no aceite e FK de snapshot (PK-04); ajustes faturados e consumo de ajustes pendentes (PK-10); simulador no portal do cliente sem contrato no M07 | pendente |
| PK-04 | em revisão | `4b7b39e` (integrado à `main`) | Backend 117/117 unitários + 120/120 integração na `main` integrada; Vitest 96/96; E2E sobre o build 176/176 (4 ignorados); gitleaks limpo; OpenAPI só acréscimos | Faturamento (PK-10); custódia e frota completas (PK-07/PK-08); redação de PDFs já emitidos na anonimização (PK-12) | pendente |
| PK-06 | em revisão | `267d645` (integrado à `main`) | Backend 149/149 unitários + 128/128 integração na `main` integrada; Vitest 104/104; E2E sobre o build 184/184 (4 ignorados); sem pacotes vulneráveis; gitleaks limpo; OpenAPI só acréscimos | Correção do `FileInspector` do M23 (fórmula com prefixo `x:f` e CSV com BOM e UTF-8 inválido), já barrados pelo leitor do PK-06 | pendente |
| PK-08 | em revisão | `5735baa` (integrado à `main`) | Backend 160/160 unitários + 139/139 integração na `main` integrada; Vitest 113/113; E2E sobre o build 192/192; gitleaks limpo; OpenAPI só acréscimos | Saída integrada ao romaneio (PK-07, contrato `IManifestRelease`); resultado de parada real (PK-09); semente de demonstração de rotas | pendente |
| PK-07 | em revisão | `074b979` (integrado à `main`) | Backend 199/199 unitários + 149/149 integração na `main` integrada; Vitest 125/125; E2E sobre o build 200/200 (4 ignorados); gitleaks limpo; OpenAPI só acréscimos | Baixa por perda e ocorrência automática por avaria (PK-09, via `ICustodyIncidentSink`) | pendente |
| PK-09 | em revisão | `2f155c7` (integrado à `main`) | Backend 226/226 unitários + 163/163 integração na `main` integrada; Vitest 130/130; E2E sobre o build 208/208; gitleaks limpo; OpenAPI só acréscimos | Efeitos financeiros e ajuste após correção de endereço (PK-10); indicadores sobre `IExecutionReader` (PK-11); compensação de entrega não desfaz o desfecho da parada; perda em transferência via Reversa | pendente |
| PK-10 | em revisão | `e06126d` (integrado à `main`) | Backend 245/245 unitários + 175/175 integração na `main` integrada, agora com validação de DI; Vitest 141/141; E2E sobre o build 220/220 (4 ignorados); gitleaks limpo; OpenAPI só acréscimos | Exportação dos relatórios financeiros (PK-11 via `IFinancialReports`); evento próprio de correção de endereço aprovada (PK-09); PDF do documento de ajuste; semente de demonstração financeira | pendente |
| PK-11 | em revisão | `a91b05a` (integrado à `main`) | Backend 267/267 unitários + 185/185 integração na `main` integrada; Vitest 154/154; E2E sobre o build 228/228 (4 ignorados); NT-09 com 100 mil linhas em CSV e XLSX; gitleaks limpo; OpenAPI só acréscimos | Semente de demonstração de indicadores | pendente |
| PK-12 (fechamento) | em revisão | `ba6f7b8` (integrado à `main`) | Backend 273/273 unitários + 196/196 integração na `main` integrada; Vitest 157/157; E2E de auditoria 12/12; `docker compose config` dev e prod; gitleaks limpo; OpenAPI só acréscimos | Backup e restauração com expurgo (PK-14); credencial dedicada para a retenção agendada (dívida técnica) | pendente |

### PK-01 — evidências

Commit avaliado: `ffc59b161dd6197559c76f1b5c05b89c00f0dd6a`. Todos os comandos rodam em containers, a partir da raiz do repositório.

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

### PK-02 — observações

Iniciado por autorização expressa do proprietário antes da aprovação do PK-01 pelo Codex. Branch `pk-02-site` derivada de `pk-01-fundacao` e com o visual mais recente dos portais incorporado. A aprovação do PK-02 depende da do PK-01. Commit avaliado: `9af9d5d6b52e8e7e5099587004b3ef5ae77cc36e`.

- **Páginas entregues:** TL-01-01 a 05 (landing, demonstração, documentação, perguntas, privacidade), licença e páginas 403/404/indisponível.
- **Build:** prerender estático no build Vite, metadados por página, `sitemap.xml` e `robots.txt`. As rotas de portal usam o shell SPA com `noindex`.
- **Licenças:** AGPL-3.0 publicada no site, com as licenças OFL das fontes e `terceiros.txt` gerado das dependências de runtime.
- **Rodapé:** traz a versão publicada e o link do código correspondente, configuráveis por build args.
- Conteúdo, domínio e contatos são provisórios; ver D11.

## Integração e execução autônoma (2026-12-05)

Por decisão do proprietário, PK-01 e PK-02 foram integrados à `main` (`42ecc23`) antes da revisão do Codex, e as branches de trabalho foram encerradas. O proprietário também autorizou a implementação autônoma de PK-03 a PK-12 sem aguardar aprovação entre pacotes; PK-13 e PK-14 concentram a validação conjunta. A revisão independente do Codex continua aplicável a cada pacote registrado aqui.

### PK-12 (base) — evidências

Commit `96438f5`, migration `20261205224132_PK12Auditoria`. Entrega a trilha (EP-24-01..03, com leitura por filial, mascaramento e exportação por job), os casos de titular (EP-24-04..07, com dupla validação para eliminação), o legal hold e a retenção por política (rotina `migrate retention-run`), além das telas TL-24-01..03. Pontos de extensão `IPersonalDataSource` e `IRetentionPolicy`, com testes de contrato, ficam para os módulos donos dos dados. Acréscimos de contrato a validar: `GET /admin/privacidade/inventario`, filtro `legalHold` em EP-24-04 e campo `subjectHint` em `PrivacyDetail`. Na `main` integrada, a suíte completa passou: 128/128 backend e 58/58 Vitest.

### PK-03 — evidências

Commit `0f972a3`, migration `20261205230935_PK03Cadastros`, aplicada sobre a do PK-12. Entrega:
- M04: clientes, filiais vinculadas, portal e destinatários. Desabilitar o portal revoga as sessões do cliente, e o fluxo de convite inicial do cliente foi verificado de ponta a ponta.
- M05: entregadores, veículos, disponibilidade, bloqueios e capacidade.
- M06: áreas de cobertura, serviços versionados e elegibilidade nos dois portais.
- M25: política da empresa, calendários e motivos versionados.
- Persistência das políticas de SLA (RN-20-01).

Os contratos estáveis para os próximos pacotes estão em `Modules/Cadastros/Contracts.cs`. Fontes LGPD registradas: `clientes.contato-cobranca` e `clientes.destinatario`.

### PK-05 — evidências

Commit `e1ee426`, migration `20261205232804_PK05Tarifas` (schema `billing`). Entrega:
- Tabelas de preço versionadas com faixas de peso e adicionais (TL-07-01).
- Simulador administrativo com memória de cálculo e ajuste por encomenda (TL-07-02).
- Prioridade por especificidade e vigência não retroativa (RN-07-01).
- Cálculo puro com peso tarifável e arredondamento por componente (RN-07-02, `ITariffCalculator`).
- Snapshot imutável de cotação e ajustes pendentes sem fatura (RN-07-03, `IPricingService.CaptureAsync`).

O CSS global das tabelas largas, da área de toque do resumo de erros e da rolagem do menu lateral foi corrigido.

### PK-04 — evidências

Commit `4b7b39e`, migration `20261206002415_PK04Operacao`. Entrega:
- M09: coletas nos dois portais, com aceite e agenda, recusa, reagendamento, designação com reserva mínima de frota, execução com divergências e transferência de posse, falha, cancelamento e relógio de SLA.
- M10: encomendas com Idempotency-Key, aceite com captura de preço do PK-05 (snapshot imutável), edição com If-Match, cancelamento, rastreamento pelo cliente e custódia mínima.
- M11: minuta A4 e etiqueta 100×150 mm com Code128 e QR em PDF por job, reimpressão e revisões, numeração por filial e ano, emissão em lote e estação de leitura.
- RNF-19: dimensões dos PDFs com tolerância de 0,5 mm e códigos validados com zbarimg.

Registra a fonte LGPD de remetentes e destinatários e respeita a restrição de contato no outbox.

### PK-06 — evidências

Commit `267d645`, migration `20261206011417_PK06Importacoes`. Entrega:
- Modelos CSV/XLSX, envio, prévia e erros por linha nos dois portais (RF-08-01).
- Confirmação, aplicação e retentativa sem duplicar (RF-08-02).
- Regras de formato e limites (RN-08-01) e agrupamento por referência, com prévia em savepoint desfeito (RN-08-02).
- Execução exatamente uma vez por grupo, com retomada (RN-08-03, NT-05).
- Varredura no ClamAV antes da validação (RNF-09).
- Retenção `importacoes.lote` de 30 dias e fonte LGPD `importacoes.linha-contato`.

Os pedidos são criados só pelos comandos do PK-04. Biblioteca XLSX: DocumentFormat.OpenXml 3.5.1 (MIT).

### PK-08 — evidências

Commit `5735baa`, migration `20261206015455_PK08Roteirizacao`.

M14 (rotas, EP-14-01..10):
- Rascunho, validação e publicação com reserva exclusiva de recurso e itens (409 `RECURSO_RESERVADO`).
- Despublicação e arquivamento.
- Otimização assíncrona por job, com motor determinístico de inserção mais barata e recusas codificadas (RN-14-02).
- Sondas de frota `IFleetDependencyProbe` e `IRouteConflictProbe`.

M15 (romaneios, EP-15-01..08):
- Romaneio criado a partir de rota publicada.
- Fechamento com revisão imutável e PDF A4 com Code128.
- Reabertura com motivo, impressão em lote e finalização com desfecho derivado da custódia.

Contratos para os próximos pacotes: `IManifestRelease`, `IRouteExecution` e `IManifestDispatchHooks`.

Telas: TL-14-01..03 e TL-15-01..02. O editor de rota é operável por teclado e anuncia as mudanças por região viva.

### PK-07 — evidências

Commit `074b979`, migration `20261206021541_PK07Custodia`.

M12:
- Posição de custódia com contadores, recebimento e triagem individual e em lote.
- Conciliação com tratativa por supervisor e compensação do último movimento com evidência.
- Extrato do volume e sonda `IClientDependencyProbe`.

M13:
- Expedição com conferência por leitura e liberação atômica pelo contrato `IManifestRelease` do PK-08.
- `IManifestDispatchHooks`: reabrir ou cancelar o romaneio cancela a expedição aberta.
- Transferências com reserva, embarque por leitura exata, chegada parcial e relação A4.

Cobre RNF-02 (If-Match e Idempotency-Key) e RNF-06 (RLS FORCE), com NT-02/NT-06. Também corrige o `FileInspector` do M23: fórmula com prefixo `x:f` e CSV com BOM e UTF-8 inválido agora são rejeitados.

Na integração, o orquestrador corrigiu o gerador `infra/scripts/gen-capabilities.sh`, que descartava perfis quando a mesma capacidade aparecia em vários endpoints com listas diferentes. PL ganhou `coletas.execute` e `custodia.read`, e FI ganhou `encomendas.read`, como a matriz prevê. A versão dos perfis-base subiu para 2, para sincronizar as empresas existentes (ver D19).

### PK-09 — evidências

Commit `2f155c7`, migration `20261206031529_PK09Entregas`. Entrega:
- M16: entregas pela execução do romaneio (`IRouteExecution`) ou direta com motivo, falha com limite de tentativas, compensação auditada e fechamento integrado do romaneio.
- M17: ocorrências com relógio de SLA, correção de endereço e publicação ao cliente sem notas internas.
- M18: comprovantes com ciclo de vida, PDF, imagens com quarentena no ClamAV e retenção de 90 dias.
- M19: reentrega, devolução e perda em duas etapas (proposta e aprovação por outro supervisor).
- Portal do cliente: ocorrências, comprovantes, pedidos de reentrega e painel de pós-entrega.

Integração com o PK-07: avaria no recebimento abre ocorrência (`ICustodyIncidentSink`). A baixa por perda da conciliação passa pelo novo `ICustodyLossSink`, e a custódia usa o modelo completo do PK-07. Projeções congeladas para o PK-11 em `IExecutionReader`.

### PK-10 — evidências

Commit `e06126d`, migration `20261206034240_PK10Financeiro`.

M21:
- Encargos de frete, coleta, reentrega e devolução, com elegibilidade pelos desfechos reais do PK-09.
- Faturas com rascunho, emissão `FAT-{filial}-{ano}-{seq}` e PDF por job.
- Livro da fatura (recebimentos, estornos, créditos, débitos e cancelamento) com dupla decisão.
- Contas a receber e área financeira do cliente.

M22:
- Políticas de comissão versionadas e lançamentos com simulação e compensação.
- Acertos com aprovação por outra pessoa e saldo negativo transportado.

Integrações:
- `IInvoicedAdjustmentSink` do PK-05 (D07).
- `ExecutionFinancialGuard` no lugar do `NoFinancialGuard` do PK-09.
- Recálculo após correção de endereço pelo calculador do PK-05.
- Fontes LGPD `faturamento.fatura-cliente` e `faturamento.comprovante` (retenção de 1825 dias).

Na integração, a API não subia em Development: o consumidor de outbox do faturamento era *scoped* e era consumido pelo despacho *singleton*. O orquestrador fez duas mudanças:
- passou o consumidor a singleton com escopo por evento;
- ativou `ValidateScopes`/`ValidateOnBuild` na fábrica de testes de integração.

Sem a correção, a suíte agora falha com o mesmo erro.

### PK-11 — evidências

Commit `a91b05a`, migration `20261206043844_PK11Indicadores`. Entrega:
- Relógio de SLA estendido por `ISlaClockExtension`, sem relógio paralelo: pausas com motivos da política e do M25, prazo efetivo, limiar de risco e alerta `sla.risco` pelo outbox.
- Lista de SLA com pausa e retomada (EP-20-01/05/06).
- Painéis administrativo e do cliente (EP-20-07/08); razão com denominador zero devolve nulo.
- 7 relatórios do catálogo, inclusive faturamento e comissões sobre o `IFinancialReports` do PK-10 (EP-20-09..12).
- Exportação CSV/XLSX por job, com fórmulas neutralizadas, mascaramento, auditoria e limite de 100 mil linhas (NT-09).

Não usa visões materializadas, porque o PostgreSQL não aplica RLS a elas. As consultas correm ao vivo sobre índices analíticos; a estratégia está documentada em `IndicadoresModel.cs`.

### PK-12 (fechamento) — evidências

Commit `ba6f7b8`, sem migration (função `audit.fn_retention_pending` em `security.sql`).

Testes de fechamento:
- `TitularPontaAPontaTests` cobre extração, bloqueio e eliminação do titular em todas as fontes, com chaves e contagens preservadas. O teste achou e corrigiu a localização do titular nas faturas: o snapshot passou a guardar chaves de contato em hash. Os PDFs emitidos são preservados, e a resposta ao titular avisa isso.
- `CoberturaAuditoriaTests` (TE-24-01) percorre os comandos críticos de M02/04/05/07/08/09/10/14/15/18/21/24 sem lacunas.
- `RestricaoContatoNotificacoesTests`: o fan-out e o envio SMTP não alcançam contatos restritos.

Novidades:
- Retenção legal da empresa inteira ou por categoria (`/admin/privacidade/retencoes-legais`), com tela.
- Retenção agendada: comando `retention-schedule` e serviço Compose `retention`. Roda diariamente às 03:00 de America/Sao_Paulo, com credencial de runtime e container somente leitura. É idempotente por marca diária e lock por empresa, e aceita simulação por `LOGIFLOW_RETENTION_DRY_RUN`. A rotina manual `migrate retention-run` continua disponível.

A trilha de auditoria fica sem expurgo, porque o D04 não fixa prazo.

## Execução autônoma PK-03 a PK-12 concluída (2026-12-06)

Todos os pacotes de PK-03 a PK-12 estão integrados à `main` local e aguardam a revisão independente do Codex. A semente de demonstração (`seed-demo`) cobre todas as telas dos dois portais. O manual de uso foi reescrito para todas as funcionalidades.

Validação final na `main`, em Docker:
- Backend: 273/273 unitários e 196/196 de integração, com validação de DI.
- Vitest: 157/157.
- Build, lint e typecheck limpos; gitleaks limpo no histórico.
- E2E contra a pilha real (Nginx, API e banco com a semente): 191 passaram, 44 ignorados por serem exclusivos do build e 1 falha intermitente corrigida. Depois da correção, `client.spec.ts` repetido 3 vezes passou 24/24.

O nome do banco passou a ser configurável no Compose (`LOGIFLOW_DB_NAME`, padrão `logiflow`). A pilha de desenvolvimento usa `logiflow_demo`, com a semente nova. O banco anterior foi preservado.

PK-13 e PK-14 seguem como fase de validação conjunta com o proprietário.
