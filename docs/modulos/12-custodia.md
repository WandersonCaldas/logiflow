# M12 · Custódia, triagem e conciliação física

Onde está cada volume, com quem e desde quando.

Pacote PK-07. Navegação Operação › Custódia.

## Requisitos e aceite

### RF-12-01

Registrar recebimento, triagem, divergência e conferência por código, manual ou em lote.

Regras [RN-12-01](#rn-12-01), [RN-12-02](#rn-12-02). Telas [TL-12-01](#tl-12-01), [TL-12-02](#tl-12-02). API [EP-12-01](#ep-12-01), [EP-12-02](#ep-12-02), [EP-12-03](#ep-12-03), [EP-12-04](#ep-12-04), [EP-12-05](#ep-12-05).

<a id="te-12-01"></a>**TE-12-01 · integração com PostgreSQL/MinIO quando aplicável** — Receber volume previsto no depósito correto atualiza custódia e evento. Leitura duplicada de mesma operação não duplica movimento. Volume inesperado gera pendência e não entra em expedição automaticamente.

### RF-12-02

Consultar histórico e corrigir custódia com lançamento compensatório auditado.

Regras [RN-12-02](#rn-12-02), [RN-12-03](#rn-12-03). Telas [TL-12-03](#tl-12-03), [TL-12-04](#tl-12-04). API [EP-12-06](#ep-12-06), [EP-12-07](#ep-12-07), [EP-12-08](#ep-12-08), [EP-12-09](#ep-12-09).

<a id="te-12-02"></a>**TE-12-02 · integração com PostgreSQL/MinIO quando aplicável** — Estornar movimento já sucedido é rejeitado. Com posse atual compatível, estorno preserva evento original, gera novo movimento e atualiza saldo.

## Regras de negócio

### RN-12-01

Posse é por volume. Hoje pode estar sem posse do operador, com entregador, em depósito, em transferência, entregue, devolvido ou baixado por perda aprovada. Recebimento de carga valida filial, encomenda aceita, origem esperada e identidade do volume.

### RN-12-02

Acionar uma transação por transferência lógica de posse, com lock por volume, estado anterior e destino. Gravar movimento, projeção, histórico e outbox juntos. Uma conferência compara esperado e lido, detecta ausente, excedente, duplicado e avariado. Bloquear volume em disputa até tratar.

### RN-12-03

Correção exige supervisor, evidência e motivo, com expectativa de último movimento. Sem reversão cega quando houver efeitos downstream. Tratar reversões dependentes primeiro, sob regras dos módulos respectivos. Auditoria preserva original.

## Telas

### TL-12-01

**Posição de custódia** · `/admin/operacao/custodia`

Tabela código, cliente, encomenda, local, portador e tempo desde movimento. Filtros por filial, depósito, portador e estado. Contadores por tipo de posse.

Carregamento e acesso [EP-12-01](#ep-12-01). Ações vinculadas [EP-12-02](#ep-12-02), [EP-12-03](#ep-12-03), [EP-12-04](#ep-12-04), [EP-12-05](#ep-12-05).

### TL-12-02

**Estação de recebimento e triagem** · `/admin/operacao/custodia/estacao`

Selecionar depósito, operação e lista esperada. Leitura contínua e entrada manual com feedback por código, resultado de lote e resumo de faltantes.

Carregamento e acesso [EP-12-01](#ep-12-01). Ações vinculadas [EP-12-02](#ep-12-02), [EP-12-03](#ep-12-03), [EP-12-04](#ep-12-04), [EP-12-05](#ep-12-05).

### TL-12-03

**Extrato de movimentações** · `/admin/operacao/custodia/volumes/:id`

Linha do tempo com origem/destino, horário ocorrido/gravado, ator e documento de origem. Acionar compensação autorizada informando motivo e evidência.

Carregamento e acesso [EP-12-06](#ep-12-06). Ações vinculadas [EP-12-08](#ep-12-08), [EP-12-09](#ep-12-09).

### TL-12-04

**Conciliação física** · `/admin/operacao/custodia/conciliacoes`

Lista de sessões por depósito e status com esperados, lidos e divergências. Abertura via estação; detalhe confronta cada código e permite tratativa.

Carregamento e acesso [EP-12-07](#ep-12-07). Ações vinculadas [EP-12-08](#ep-12-08), [EP-12-09](#ep-12-09).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-12-01

`GET /api/v1/admin/custodia/volumes` · `custodia.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, depotId, holderId, state, clientId`. Resposta `Page<CustodyView>`.

### EP-12-02

`POST /api/v1/admin/custodia/volumes/{id}/receber` · `custodia.receive` · TA,OS,OP

Entrada `depotId:id, sourceMovementId?:id, occurredAt:ts, condition:ok/damaged`. Resposta `MovementView`.

### EP-12-03

`POST /api/v1/admin/custodia/volumes/{id}/triar` · `custodia.receive` · TA,OS,OP

Entrada `depotId:id, sortingLabel:str, occurredAt:ts`. Resposta `MovementView`.

### EP-12-04

`POST /api/v1/admin/custodia/lotes` · `custodia.batch` · TA,OS,OP

Entrada `Bulk<acao:receber/triar, payload do comando correspondente>`. Resposta `202 JobRef`.

### EP-12-05

`POST /api/v1/admin/custodia/conciliacoes` · `custodia.reconcile` · TA,OS,OP

Entrada `depotId:id, expectedVolumeIds:id[], scannedCodes:str[], occurredAt:ts`. Resposta `201 ReconciliationView`.

### EP-12-06

`GET /api/v1/admin/custodia/volumes/{id}/movimentos` · `custodia.read` · TA,OS,OP,PL,AU

Entrada `Q`. Resposta `Page<MovementView>`.

### EP-12-07

`GET /api/v1/admin/custodia/conciliacoes` · `custodia.read` · TA,OS,OP,AU

Entrada `Q; depotId, status`. Resposta `Page<ReconciliationView>`.

### EP-12-08

`POST /api/v1/admin/custodia/conciliacoes/{id}/resolver` · `custodia.resolve` · TA,OS

Entrada `items:ReconciliationResolution[], reason:str`. Resposta `ReconciliationView`.

### EP-12-09

`POST /api/v1/admin/custodia/volumes/{id}/compensar` · `custodia.reverse` · TA,OS

Entrada `movementId:id, occurredAt:ts, evidenceId:id, reason:str`. Resposta `MovementView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.movement

Escopo T/B/C. Campos `volumeId:@ops.volume, fromHolder:Holder, toHolder:Holder, action:str, occurredAt:ts, recordedAt:ts, actorId?:@iam.membership, sequence:i64, sourceType:str, sourceId?:id, reversesId?:@ops.movement, reason?:str, evidenceId?:@io.file_asset`.

UQ volume e sequência e UQ reversesId quando presente. Holder é união validada com referências materializadas e escopo composto.

### ops.reconciliation

Escopo T/B. Campos `depotId:@org.depot, status:open/resolved, occurredAt:ts, actorId:@iam.membership, reason?:str`.

Índice por depósito e status.

### ops.reconciliation_item

Escopo T/B/C quando resolvido. Campos `reconciliationId:@ops.reconciliation, volumeId?:@ops.volume, scannedCode?:str, result:ok/missing/unexpected/duplicate/damaged, resolution?:str, evidenceId?:@io.file_asset`.

Não expor códigos desconhecidos em logs. Cada linha mantém resolução.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Sem posse → com entregador ou depósito. Com entregador → depósito, entregue ou devolvido confirmado. Depósito → com entregador ou em transferência. Em transferência → depósito destino após recebimento. Triagem altera posição interna, preserva depósito. Perda exige M19; compensação obedece RN-12-03.

## Detalhes operacionais

A estação diferencia recebimento inicial de origem autorizada, retorno do entregador, transferência e triagem. Recebimento com condição damaged abre ocorrência e bloqueio na mesma transação. Comparar ocorridoEm com último evento físico daquele volume, exceto compensações, e aplicar tolerância de retroatividade por política. Registrar referência ao evento original em correções de horário.
