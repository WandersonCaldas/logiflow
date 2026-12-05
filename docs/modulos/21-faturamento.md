# M21 · Financeiro operacional e faturamento

Consolidar cobranças de serviço, emitir fatura operacional e controlar baixas.

Pacote PK-10. Navegação Financeiro › Encargos, faturas e recebimentos.

## Requisitos e aceite

### RF-21-01

Gerar encargos de frete e extras, revisar, cancelar rascunho e fechar fatura por período/cliente.

Regras [RN-21-01](#rn-21-01), [RN-21-02](#rn-21-02). Telas [TL-21-01](#tl-21-01), [TL-21-02](#tl-21-02), [TL-21-03](#tl-21-03). API [EP-21-01](#ep-21-01), [EP-21-02](#ep-21-02), [EP-21-03](#ep-21-03), [EP-21-04](#ep-21-04), [EP-21-16](#ep-21-16), [EP-21-17](#ep-21-17), [EP-21-05](#ep-21-05), [EP-21-06](#ep-21-06).

<a id="te-21-01"></a>**TE-21-01 · integração com PostgreSQL/MinIO quando aplicável** — Duas emissões concorrentes não faturam a mesma cobrança. Total da fatura bate com itens e snapshot, mantendo número e PDF estáveis.

### RF-21-02

Registrar baixas parciais/totais, créditos e estornos com separação de aprovação.

Regras [RN-21-02](#rn-21-02), [RN-21-03](#rn-21-03). Telas [TL-21-03](#tl-21-03), [TL-21-04](#tl-21-04). API [EP-21-07](#ep-21-07), [EP-21-08](#ep-21-08), [EP-21-09](#ep-21-09), [EP-21-10](#ep-21-10), [EP-21-11](#ep-21-11).

<a id="te-21-02"></a>**TE-21-02 · integração com PostgreSQL/MinIO quando aplicável** — Em fatura de R$ 100, pagar R$ 40 mantém saldo R$ 60. Estorno de R$ 40 restaura saldo a R$ 100 e preserva baixa original. Aprovação pelo proponente falha.

### RF-21-03

Consultar faturas, extrato e documentos financeiros no próprio cliente.

Regras [RN-21-03](#rn-21-03). Telas [TL-21-05](#tl-21-05), [TL-21-06](#tl-21-06). API [EP-21-12](#ep-21-12), [EP-21-13](#ep-21-13), [EP-21-14](#ep-21-14), [EP-21-15](#ep-21-15).

<a id="te-21-03"></a>**TE-21-03 · ponta a ponta** — Perfil financeiro do cliente vê apenas faturas emitidas e pagamentos autorizados no seu cliente. Perfil operacional sem grant não abre a rota nem baixa o PDF.

## Regras de negócio

### RN-21-01

Cobrança transita em BRL com origem única (encomenda e tipo de evento). Frete emitido a partir da condição do cliente configurada e snapshots do M07. Ajustes, reentregas e devoluções geram lançamentos próprios. Registrar competência pelo ocorridoEm no fuso da filial e vínculo único ao evento.

### RN-21-02

Fatura seleciona encargos elegíveis, não faturados, da mesma empresa, cliente, filial e competência. Emitir congela itens, valor, vencimento, número, faturado e documento operacional. Um rascunho por escopo/período exato. Crédito/cancelamento de emitida usa lançamento compensatório aprovado, nunca edita valores originais.

### RN-21-03

Recebimento manual exige valor positivo, data, meio, referência externa única por cliente e comprovante opcional. Saldo = total + débitos aprovados − créditos aprovados − pagamentos líquidos. Compensações exigem ator diferente; vedar saldo negativo. Cancelamento formal exige crédito integral e pagamentos previamente estornados. Extrato do cliente lista só registros emitidos/publicados.

## Telas

### TL-21-01

**Encargos operacionais** · `/admin/financeiro/encargos`

Tabela cliente, encomenda, origem, competência, valor e estado. Filtrar filial, cliente, período e tipo; abrir origem e simular ajuste via M07.

Carregamento e acesso [EP-21-01](#ep-21-01). Ações vinculadas [EP-21-04](#ep-21-04), [EP-21-05](#ep-21-05), [EP-21-16](#ep-21-16), [EP-21-17](#ep-21-17).

### TL-21-02

**Faturas operacionais** · `/admin/financeiro/faturas`

Tabela número, cliente, filial, vencimento, total, saldo e estado. Criar rascunho informando filial, cliente, competência, vencimento e seleção de encargos.

Carregamento e acesso [EP-21-02](#ep-21-02). Ações vinculadas [EP-21-04](#ep-21-04), [EP-21-05](#ep-21-05), [EP-21-16](#ep-21-16), [EP-21-17](#ep-21-17).

### TL-21-03

**Ficha da fatura** · `/admin/financeiro/faturas/:id`

Itens, totais, histórico e pagamentos. Emitir com confirmação, baixar, registrar baixa, propor/decidir ajuste e estorno com motivo. Mostrar dependências no cancelamento.

Carregamento e acesso [EP-21-03](#ep-21-03), [EP-21-06](#ep-21-06). Ações vinculadas [EP-21-04](#ep-21-04), [EP-21-05](#ep-21-05), [EP-21-16](#ep-21-16), [EP-21-17](#ep-21-17), [EP-21-07](#ep-21-07), [EP-21-08](#ep-21-08), [EP-21-09](#ep-21-09), [EP-21-10](#ep-21-10).

### TL-21-04

**Contas a receber** · `/admin/financeiro/recebiveis`

Tabela cliente, vencidas, a vencer, saldo e data da última baixa. Filtrar filial, faixa de vencimento e situação. Atalho para fatura e extrato.

Carregamento e acesso [EP-21-11](#ep-21-11). Ações vinculadas [EP-21-07](#ep-21-07), [EP-21-08](#ep-21-08), [EP-21-09](#ep-21-09), [EP-21-10](#ep-21-10).

### TL-21-05

**Financeiro do cliente** · `/cliente/financeiro`

Tabela número, competência, vencimento, total, saldo e estado. Alternar extrato e faturas, filtros e exportação M20.

Carregamento e acesso [EP-21-12](#ep-21-12), [EP-21-15](#ep-21-15). Ações vinculadas conforme comportamento descrito acima.

### TL-21-06

**Detalhe financeiro do cliente** · `/cliente/financeiro/faturas/:id`

Itens autorizados, datas, saldo e recebimentos. Download PDF operacional. Exibir créditos aplicados e saldo discriminado.

Carregamento e acesso [EP-21-13](#ep-21-13), [EP-21-14](#ep-21-14). Ações vinculadas conforme comportamento descrito acima.

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-21-01

`GET /api/v1/admin/encargos` · `faturamento.read-charges` · TA,FI,AU

Entrada `Q; branchId, clientId, from, to, status, type`. Resposta `Page<ChargeView>`.

### EP-21-02

`GET /api/v1/admin/faturas` · `faturamento.read` · TA,FI,AU

Entrada `Q; branchId, clientId, from, to, status`. Resposta `Page<InvoiceView>`.

### EP-21-03

`GET /api/v1/admin/faturas/{id}` · `faturamento.read` · TA,FI,AU

Entrada `—`. Resposta `InvoiceDetail`.

### EP-21-04

`POST /api/v1/admin/faturas` · `faturamento.create` · TA,FI

Entrada `branchId:id, clientId:id, period:DateRange, dueDate:date, chargeIds:id[]`. Resposta `201 InvoiceDetail`.

### EP-21-05

`POST /api/v1/admin/faturas/{id}/emitir` · `faturamento.issue` · TA,FI

Entrada `—`. Resposta `InvoiceDetail`.

### EP-21-06

`GET /api/v1/admin/faturas/{id}/arquivo` · `faturamento.download` · TA,FI,AU

Entrada `—`. Resposta `arquivo PDF`.

### EP-21-07

`POST /api/v1/admin/faturas/{id}/recebimentos` · `faturamento.receive` · TA,FI

Entrada `amount:money, paidAt:ts, method:str, externalRef:str, fileId?:id`. Resposta `201 LedgerView`.

### EP-21-08

`POST /api/v1/admin/faturas/{id}/recebimentos/{entryId}/estornos` · `faturamento.propose-adjust` · TA,FI

Entrada `amount:money, reason:str`. Resposta `201 AdjustmentView`.

### EP-21-09

`POST /api/v1/admin/faturas/{id}/ajustes` · `faturamento.propose-adjust` · TA,FI

Entrada `kind:credit/debit/cancel, amount:money, reason:str`. Resposta `201 AdjustmentView`.

### EP-21-10

`POST /api/v1/admin/faturas/{id}/ajustes/{entryId}/decidir` · `faturamento.approve-adjust` · TA,FI

Entrada `decision:approve/reject, reason:str`. Resposta `InvoiceDetail`.

### EP-21-11

`GET /api/v1/admin/recebiveis` · `faturamento.read-receivables` · TA,FI,AU

Entrada `Q; branchId, clientId, from, to, status`. Resposta `Page<ReceivableView>`.

### EP-21-12

`GET /api/v1/cliente/faturas` · `faturamento.read-client` · CA,CF

Entrada `Q; from, to, status`. Resposta `Page<ClientInvoiceView>`.

### EP-21-13

`GET /api/v1/cliente/faturas/{id}` · `faturamento.read-client` · CA,CF

Entrada `—`. Resposta `ClientInvoiceDetail`.

### EP-21-14

`GET /api/v1/cliente/faturas/{id}/arquivo` · `faturamento.download-client` · CA,CF

Entrada `—`. Resposta `arquivo PDF`.

### EP-21-15

`GET /api/v1/cliente/extrato` · `faturamento.read-client` · CA,CF

Entrada `Q; from, to`. Resposta `Page<ClientLedgerView>`.

### EP-21-16

`PATCH /api/v1/admin/faturas/{id}` · `faturamento.create` · TA,FI

Entrada `dueDate?:date, chargeIds?:id[]; ao menos um`. Resposta `InvoiceDetail`.

### EP-21-17

`POST /api/v1/admin/faturas/{id}/descartar-rascunho` · `faturamento.create` · TA,FI

Entrada `reason:str`. Resposta `InvoiceDetail`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### billing.charge

Escopo T/B/C. Campos `shipmentId?:@ops.shipment, pickupId?:@ops.pickup, sourceId:id, kind:str, amount:money, competence:date, status:pending/eligible/invoiced/reversed, previousId?:@billing.charge`.

UQ tenant e chave de origem por tipo. Ajustes preservam direção e documento correlato.

### billing.invoice

Escopo T/B/C. Campos `number?:str, period:DateRange, dueDate:date, issuedAt?:ts, status:InvoiceStatus, billedTotal:money, fileId?:@io.file_asset`.

UQ número por filial/ano. Saldos calculados a partir do livro.

### billing.invoice_item

Escopo T/B/C. Campos `invoiceId:@billing.invoice, chargeId:@billing.charge, amount:money, description:str`.

UQ encargo emitido. Lock de encargos na emissão; desfazer rascunho libera placeholders.

### billing.ledger

Escopo T/B/C. Campos `invoiceId:@billing.invoice, kind:payment/credit/debit/payment-reversal/cancel, amount:money, occurredAt:ts, method?:str, externalRef?:str, fileId?:@io.file_asset, previousId?:@billing.ledger, reason?:str, status:proposed/approved/rejected, proposerId:@iam.membership, approverId?:@iam.membership`.

Append-only para registros aprovados. Proposta muda somente para estado decidido; totais dos estornos parciais ≤ registro inicial.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Encargo pendente → elegível → faturado; pendente/elegível → revertido. Fatura rascunho → cancelada ou emitida → parcialmente quitada/quitada por saldo; emitida → cancelada após ajustes. Vencida é indicador de data/saldo. Proposta → aprovada/recusada.

## Detalhes operacionais

Fatura PDF A4 com emitente, cliente, número, competência, vencimento, itens, total e aviso de caráter operacional. Dar versão ao documento e manter PDF original. Cancelamento e estorno têm documentos de ajuste rastreáveis. Registrar baixa manual apenas, sem pagamento integrado.

Períodos de revisão são semiabertos. Encargo de aceite fica elegível imediatamente no modo accept; no modo completion, desfecho faturável parametrizado gera elegibilidade. Falta de condição, divergência de integração ou cancelamento antes de prestação deixa pendência para revisão ou compensação. Fatura emitida registra valor absoluto das baixas e tipo determina o sinal no saldo. Recebimento acima do saldo falha. Um cancelamento formal registra marcador com amount 0 após crédito integral, sem duplicar o crédito.

Partes monetárias persistidas são positivas em baixas, débitos e créditos. Em ChargeView, ajuste pode ter sinal; o total do rascunho deve ser não negativo. Registros de cobrança negativa sem fatura suficiente ficam pendentes para crédito explícito em fatura relacionada, sem criar saldo devedor negativo.
