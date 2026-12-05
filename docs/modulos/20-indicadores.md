# M20 · SLA, dashboards, relatórios e exportações

Medir desempenho com definições reproduzíveis, filtros e exportação segura.

Pacote PK-11. Navegação Início, Indicadores ou Relatórios.

## Requisitos e aceite

### RF-20-01

Versionar política de SLA, calcular vencimento, pausar mediante guarda e acompanhar alertas.

Regras [RN-20-01](#rn-20-01), [RN-20-02](#rn-20-02). Telas [TL-20-01](#tl-20-01), [TL-20-02](#tl-20-02). API [EP-20-01](#ep-20-01), [EP-20-02](#ep-20-02), [EP-20-03](#ep-20-03), [EP-20-04](#ep-20-04), [EP-20-05](#ep-20-05), [EP-20-06](#ep-20-06).

<a id="te-20-01"></a>**TE-20-01 · unitário de domínio** — Calendário 08–18, prazo de 120 minutos úteis, aceite às 17h na sexta e segunda feriado resulta terça às 09h. Pausa autorizada desloca prazo efetivo e conserva prazo original.

### RF-20-02

Exibir painel e indicadores por escopo com detalhamento coerente e exportar relatórios em ambos os portais.

Regras [RN-20-03](#rn-20-03), [RN-20-04](#rn-20-04). Telas [TL-20-03](#tl-20-03), [TL-20-04](#tl-20-04), [TL-20-05](#tl-20-05), [TL-20-06](#tl-20-06). API [EP-20-07](#ep-20-07), [EP-20-08](#ep-20-08), [EP-20-09](#ep-20-09), [EP-20-10](#ep-20-10), [EP-20-11](#ep-20-11), [EP-20-12](#ep-20-12).

<a id="te-20-02"></a>**TE-20-02 · ponta a ponta** — Aplicar mesmo período e filial no painel e relatório reproduz contagem. CSV protege células com prefixos de fórmula. Revogar permissão impede download de arquivo pronto.

## Regras de negócio

### RN-20-01

SLA nasce no aceite da encomenda ou agendamento da coleta. Fixar política, fuso, calendário e início; somar minutos úteis pelas janelas locais ou minutos corridos conforme versão. Vence no instante calculado; fechamento exatamente no vencimento é pontual.

### RN-20-02

Pausa exige motivo permitido e supervisor. Intervalos não se sobrepõem. Fixar prazo original e recalcular efetivo somando apenas tempo elegível congelado pela pausa. Em pausa aberta, indicador mostra pausa e duração corrente. SLA original/efetivo são medidas separadas e reentrega não reinicia nenhum deles.

### RN-20-03

Data operacional usa fuso da filial. Agrupar por dia, cliente, filial e serviço segundo escopo. Usar faixa de tempo inclusiva no início e exclusiva no fim. Indicador leva ao filtro correspondente e reporta atualizadoEm e denominador.

### RN-20-04

Exportação aplica permissões e filtros consultados novamente no download, gera artefato privado com expiração e eventos. CSV/XLSX derivam da mesma projeção sem fórmulas, linhas de outros escopos ou campos internos no cliente. Limite 100 mil linhas por job.

## Telas

### TL-20-01

**Acompanhamento de SLA** · `/admin/indicadores/sla`

Tabela tipo, código, cliente, prazo original/efetivo, duração, estado e motivo da pausa. Filtros atrasado/em risco/pausado, filial, serviço e período. Pausar ou retomar com motivo e prévia.

Carregamento e acesso [EP-20-01](#ep-20-01). Ações vinculadas [EP-20-04](#ep-20-04), [EP-20-05](#ep-20-05), [EP-20-06](#ep-20-06).

### TL-20-02

**Políticas de SLA** · `/admin/configuracoes/prazos`

Lista versão, calendário, modo e vigência. Editor de duração, limiar e motivos. Publicar nova versão sem recalcular histórico.

Carregamento e acesso [EP-20-02](#ep-20-02), [EP-20-03](#ep-20-03). Ações vinculadas [EP-20-04](#ep-20-04), [EP-20-05](#ep-20-05), [EP-20-06](#ep-20-06).

### TL-20-03

**Painel operacional** · `/admin`

Faixa de métricas, fila de pendências e timeline de operação. Acompanhar coletas de hoje, volumes em custódia, expedição pendente, entregas no prazo e ocorrências abertas. Filtros por filial, período, serviço. Links para filas.

Carregamento e acesso [EP-20-07](#ep-20-07). Ações vinculadas [EP-20-10](#ep-20-10).

### TL-20-04

**Painel do cliente** · `/cliente`

Métricas de solicitações, em trânsito, entregues e ações requeridas; prazo e buscas dos próprios pedidos. Atalhos Solicitar coleta, Solicitar entrega e Importar.

Carregamento e acesso [EP-20-08](#ep-20-08). Ações vinculadas [EP-20-12](#ep-20-12).

### TL-20-05

**Relatórios operacionais** · `/admin/indicadores/relatorios`

Seletor de tipo, filtros, tabela de resultado e exportação. Tipos: coletas, entregas, custódia, ocorrências, SLA, financeiro e comissões. Ver precisão, período e total; mascarar conforme permissão.

Carregamento e acesso [EP-20-09](#ep-20-09). Ações vinculadas [EP-20-10](#ep-20-10).

### TL-20-06

**Relatórios e exportações do cliente** · `/cliente/relatorios`

Tipos coletas, entregas, ocorrências, SLA e faturamento. Filtros data, serviço e status. Históricos de exportação e download via M23.

Carregamento e acesso [EP-20-11](#ep-20-11). Ações vinculadas [EP-20-12](#ep-20-12).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-20-01

`GET /api/v1/admin/sla` · `indicadores.read-sla` · TA,OS,OP,PL,AU

Entrada `Q; branchId, serviceId, status, from, to`. Resposta `Page<SlaView>`.

### EP-20-02

`GET /api/v1/admin/politicas-sla` · `indicadores.read-policy` · TA,OS,AU

Entrada `Q`. Resposta `Page<SlaPolicyView>`.

### EP-20-03

`GET /api/v1/admin/politicas-sla/{id}` · `indicadores.read-policy` · TA,OS,AU

Entrada `—`. Resposta `SlaPolicyView`.

### EP-20-04

`PUT /api/v1/admin/politicas-sla/{id}` · `indicadores.manage-policy` · TA,OS

Entrada `code:str, calendarId:id, minutes:i32, mode:business/elapsed, alertMinutes:i32, pauseCodes:str[], effectiveAt:ts`. Resposta `SlaPolicyView`.

### EP-20-05

`POST /api/v1/admin/sla/{id}/pausar` · `indicadores.pause` · TA,OS

Entrada `reasonCode:str, reason:str`. Resposta `SlaView`.

### EP-20-06

`POST /api/v1/admin/sla/{id}/retomar` · `indicadores.pause` · TA,OS

Entrada `reason:str`. Resposta `SlaView`.

### EP-20-07

`GET /api/v1/admin/painel` · `indicadores.read-dashboard` · TA,OS,OP,PL,AU

Entrada `from:date, to:date, branchId?:id, serviceId?:id`. Resposta `Dashboard`.

### EP-20-08

`GET /api/v1/cliente/painel` · `indicadores.read-client-dashboard` · CA,CO,CF,CL

Entrada `from:date, to:date, serviceId?:id`. Resposta `ClientDashboard`.

### EP-20-09

`GET /api/v1/admin/relatorios/{type}` · `indicadores.read-report` · TA,OS,OP,PL,FI,AU

Entrada `Q; filtros ReportFilter`. Resposta `Page<ReportRow>`.

### EP-20-10

`POST /api/v1/admin/relatorios/{type}/exportacoes` · `indicadores.export` · TA,OS,OP,PL,FI,AU

Entrada `format:csv/xlsx, filters:ReportFilter`. Resposta `202 JobRef`.

### EP-20-11

`GET /api/v1/cliente/relatorios/{type}` · `indicadores.read-client-report` · CA,CO,CF,CL

Entrada `Q; filtros ClientReportFilter`. Resposta `Page<ClientReportRow>`.

### EP-20-12

`POST /api/v1/cliente/relatorios/{type}/exportacoes` · `indicadores.export-client` · CA,CO,CF,CL

Entrada `format:csv/xlsx, filters:ClientReportFilter`. Resposta `202 JobRef`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### sla.policy

Escopo T. Campos `code:str, version:i32, calendarId:@cfg.calendar, minutes:i32, mode:business/elapsed, alertMinutes:i32, pauseCodes:str[], effectiveAt:ts`.

UQ tenant, code, versão e vigência. Calendário efetivo imutável por versão.

### sla.clock

Escopo T/B/C. Campos `shipmentId?:@ops.shipment, pickupId?:@ops.pickup, policyId:@sla.policy, startsAt:ts, originalDueAt:ts, effectiveDueAt:ts, completedAt?:ts, canceledAt?:ts, timezone:iana, status:SlaStatus`.

Exatamente um alvo. UQ alvo. Índice por estado e vencimento.

### sla.pause

Escopo T/B/C. Campos `clockId:@sla.clock, startsAt:ts, endsAt?:ts, reasonCode:str, actorId:@iam.membership, reason:str`.

UQ parcial pausa aberta. Intervalos sem sobreposição. Gravar retomada e novo prazo no mesmo commit.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Relógio ativo ↔ pausado. Ativo ou pausado → concluído/cancelado. Ativo pode exibir em risco e atrasado por cálculo. Em risco quando faltam até alertMinutes.

## Detalhes operacionais

Indicadores: pontualidade = entregas integralmente concluídas até dueAt ÷ encomendas integralmente entregues no período com SLA; apurar por prazo original e efetivo e sinalizar denominador zero. Primeira tentativa = encomendas entregues integralmente na primeira tentativa ÷ encomendas entregues com tentativa registrada no período. Reentrega/devolução contam casos por conclusão e volumes resolvidos. Posição atual de custódia é fotografia com data de corte. Perdas, parciais, atrasos em aberto, divergências e cancelamentos têm contadores próprios. As colunas e os filtros analíticos estão no [catálogo](../operacao/relatorios.md).

Relógio útil soma minutos de interseção nos intervalos locais convertidos ao fuso versionado; completar pausa aberta no instante de término e registrar mudança de prazo. Parâmetros de filtro dateBasis são opcionais e exclusivos de SLA, antes da seleção e exportação. Proporções no painel usam o mesmo denominador e critério do drill-down.
