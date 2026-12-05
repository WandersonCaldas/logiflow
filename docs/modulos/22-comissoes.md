# M22 · Comissões e acerto de entregadores

Calcular remuneração operacional e conciliar pagamentos registrados.

Pacote PK-10. Navegação Financeiro › Comissões.

## Requisitos e aceite

### RF-22-01

Versionar política e calcular comissão por evento elegível com prévia e explicação.

Regras [RN-22-01](#rn-22-01), [RN-22-02](#rn-22-02). Telas [TL-22-01](#tl-22-01), [TL-22-02](#tl-22-02). API [EP-22-01](#ep-22-01), [EP-22-02](#ep-22-02), [EP-22-03](#ep-22-03), [EP-22-04](#ep-22-04), [EP-22-05](#ep-22-05).

<a id="te-22-01"></a>**TE-22-01 · unitário de domínio** — Política de R$ 3 por entrega ou 10% do frete líquido gera R$ 3 no primeiro modo e R$ 5 para base R$ 50 no segundo. Replay do evento não duplica a comissão.

### RF-22-02

Fechar lote, revisar, registrar pagamento e compensar reversões com histórico.

Regras [RN-22-02](#rn-22-02), [RN-22-03](#rn-22-03). Telas [TL-22-03](#tl-22-03), [TL-22-04](#tl-22-04). API [EP-22-06](#ep-22-06), [EP-22-07](#ep-22-07), [EP-22-08](#ep-22-08), [EP-22-13](#ep-22-13), [EP-22-09](#ep-22-09), [EP-22-10](#ep-22-10), [EP-22-11](#ep-22-11), [EP-22-12](#ep-22-12).

<a id="te-22-02"></a>**TE-22-02 · integração com PostgreSQL/MinIO quando aplicável** — O mesmo evento não entra em dois lotes ao fechar simultaneamente. Reversão de comissão paga gera ajuste no próximo acerto e mantém o pagamento original.

## Regras de negócio

### RN-22-01

Política por filial opcional, entregador opcional, tipo de evento e vigência. Entregador exato vence geral, depois filial exata. Sem regra vigente, lançar pendência de configuração para revisão. Regra fixa ou percentual exclusivo, BRL e arredondamento M07.

### RN-22-02

Comissão nasce no evento selecionado de coleta, entrega, tentativa ou devolução; política determina se o critério é por encomenda ou volume. Percentual usa frete líquido do snapshot sem adicionais, salvo versão explicitamente parametrizada. Registrar fórmula, base, política, evento e competência.

### RN-22-03

Fechar lote bloqueia itens, consolidando por entregador, filial e período. Aprovação por pessoa distinta de quem fechou. Total negativo vira saldo a compensar no próximo período. Registrar pagamento integral com referência única; alterações posteriores geram ajustes compensatórios.

## Telas

### TL-22-01

**Políticas de comissão** · `/admin/financeiro/politicas-comissao`

Lista recurso, evento, modo, vigência e versão. Editor valida valor, percentual, base e escopo sem sobreposição.

Carregamento e acesso [EP-22-01](#ep-22-01), [EP-22-02](#ep-22-02). Ações vinculadas [EP-22-03](#ep-22-03), [EP-22-05](#ep-22-05).

### TL-22-02

**Lançamentos de comissão** · `/admin/financeiro/comissoes`

Tabela data, entregador, evento, base, taxa, valor e lote. Filtro filial, entregador, tipo, estado. Simulação sem gravar; proposta de compensação exige motivo.

Carregamento e acesso [EP-22-04](#ep-22-04), [EP-22-05](#ep-22-05). Ações vinculadas [EP-22-03](#ep-22-03).

### TL-22-03

**Lotes de pagamento** · `/admin/financeiro/acertos`

Tabela período, entregador, itens, valor, estado e referência. Abrir lote com itens elegíveis.

Carregamento e acesso [EP-22-06](#ep-22-06). Ações vinculadas [EP-22-08](#ep-22-08), [EP-22-09](#ep-22-09), [EP-22-10](#ep-22-10), [EP-22-11](#ep-22-11), [EP-22-12](#ep-22-12), [EP-22-13](#ep-22-13).

### TL-22-04

**Acerto do entregador** · `/admin/financeiro/acertos/:id`

Itens e totais, estado e pendências. Fechar, aprovar e registrar pagamento conforme papel, com confirmação. Exportar via relatório M20.

Carregamento e acesso [EP-22-07](#ep-22-07). Ações vinculadas [EP-22-08](#ep-22-08), [EP-22-09](#ep-22-09), [EP-22-10](#ep-22-10), [EP-22-11](#ep-22-11), [EP-22-12](#ep-22-12), [EP-22-13](#ep-22-13).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-22-01

`GET /api/v1/admin/politicas-comissao` · `comissoes.read-policy` · TA,FI,AU

Entrada `Q; branchId, courierId, eventType`. Resposta `Page<CommissionPolicyView>`.

### EP-22-02

`GET /api/v1/admin/politicas-comissao/{id}` · `comissoes.read-policy` · TA,FI,AU

Entrada `—`. Resposta `CommissionPolicyView`.

### EP-22-03

`PUT /api/v1/admin/politicas-comissao/{id}` · `comissoes.manage-policy` · TA,FI

Entrada `branchId?:id, courierId?:id, eventType:str, unit:shipment/volume, mode:fixed/percentage, amount?:money, pct?:dec4, includeExtras:bool, from:ts, until?:ts`. Resposta `CommissionPolicyView`.

### EP-22-04

`GET /api/v1/admin/comissoes` · `comissoes.read` · TA,FI,AU

Entrada `Q; branchId, courierId, from, to, status`. Resposta `Page<CommissionView>`.

### EP-22-05

`POST /api/v1/admin/comissoes/simular` · `comissoes.simulate` · TA,FI

Entrada `courierId:id, branchId:id, eventType:str, occurredAt:ts, base:money, unitCount:i32`. Resposta `CommissionQuote`.

### EP-22-06

`GET /api/v1/admin/acertos` · `comissoes.read-lots` · TA,FI,AU

Entrada `Q; branchId, courierId, from, to, status`. Resposta `Page<SettlementView>`.

### EP-22-07

`GET /api/v1/admin/acertos/{id}` · `comissoes.read-lots` · TA,FI,AU

Entrada `—`. Resposta `SettlementDetail`.

### EP-22-08

`POST /api/v1/admin/acertos` · `comissoes.create` · TA,FI

Entrada `branchId:id, courierId:id, period:DateRange, commissionIds:id[]`. Resposta `201 SettlementDetail`.

### EP-22-09

`POST /api/v1/admin/acertos/{id}/fechar` · `comissoes.close` · TA,FI

Entrada `—`. Resposta `SettlementDetail`.

### EP-22-10

`POST /api/v1/admin/acertos/{id}/aprovar` · `comissoes.approve` · TA,FI

Entrada `reason:str`. Resposta `SettlementDetail`.

### EP-22-11

`POST /api/v1/admin/acertos/{id}/pagar` · `comissoes.pay` · TA,FI

Entrada `paidAt:ts, method:str, externalRef:str, fileId?:id`. Resposta `SettlementDetail`.

### EP-22-12

`POST /api/v1/admin/comissoes/{id}/compensar` · `comissoes.reverse` · TA,FI

Entrada `amount:money, reason:str`. Resposta `CommissionView`.

### EP-22-13

`POST /api/v1/admin/acertos/{id}/descartar-rascunho` · `comissoes.create` · TA,FI

Entrada `reason:str`. Resposta `SettlementDetail`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### billing.commission_policy

Escopo T/B?. Campos `branchId?:@org.branch, courierId?:@org.courier, eventType:str, unit:shipment/volume, mode:fixed/percentage, amount?:money, pct?:dec4, includeExtras:bool, from:ts, until?:ts, version:i32`.

UQ chave/versionamento. Vetar sobreposição na mesma chave.

### billing.commission

Escopo T/B/C quando associado à encomenda. Campos `courierId:@org.courier, policyId?:@billing.commission_policy, sourceId:id, eventType:str, sourceUnitId:id, base:money, amount:money, competence:date, status:CommissionStatus, previousId?:@billing.commission, reason?:str`.

UQ tenant, evento, unidade e tipo. Pendência sem política não é pagável.

### billing.settlement

Escopo T/B. Campos `courierId:@org.courier, period:DateRange, status:SettlementStatus, total:money, closedBy?:@iam.membership, approvedBy?:@iam.membership, paidAt?:ts, paymentMethod?:str, externalRef?:str, fileId?:@io.file_asset`.

UQ referência de pagamento por tenant. Vedar mesma pessoa fechar e aprovar.

### billing.settlement_item

Escopo T/B. Campos `settlementId:@billing.settlement, commissionId:@billing.commission, amount:money`.

UQ comissão em lote fechado ou pago; lock por item.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Comissão pendente → elegível → comprometida → liquidada; compensação cria lançamento separado. Acerto rascunho → cancelado ou fechado → aprovado → pago ou saldo transportado.

## Detalhes operacionais

Percentual usa proporção de 0 a 100. No modo volume, ratear frete entre os volumes da encomenda proporcionalmente ao peso faturável individual, aplicando centavos restantes por maior resto e desempate por ordinal. No modo encomenda, o evento elegível da encomenda é único; a política define qual categoria de desfecho o emite. Acerto de zero fecha sem movimentação de pagamento. Após compensar entrada elegível, impedir compensações cumulativas além do valor de origem.
