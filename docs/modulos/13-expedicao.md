# M13 · Expedição e transferências entre depósitos

Conferir carga e mover volumes entre bases ou para a entrega.

Pacote PK-07. Navegação Operação › Expedição e Transferências.

## Requisitos e aceite

### RF-13-01

Preparar, conferir, liberar e tratar divergências de carga para romaneio.

Regras [RN-13-01](#rn-13-01), [RN-13-02](#rn-13-02). Telas [TL-13-01](#tl-13-01), [TL-13-02](#tl-13-02). API [EP-13-01](#ep-13-01), [EP-13-02](#ep-13-02), [EP-13-03](#ep-13-03), [EP-13-04](#ep-13-04), [EP-13-05](#ep-13-05), [EP-13-06](#ep-13-06), [EP-13-07](#ep-13-07).

<a id="te-13-01"></a>**TE-13-01 · integração com PostgreSQL/MinIO quando aplicável** — Romaneio com um volume faltante não libera. Liberação válida marca depósito → entregador no mesmo commit em todos os volumes; falha injetada mantém todos no depósito.

### RF-13-02

Conferir, embarcar e receber transferência entre filiais com acompanhamento parcial.

Regras [RN-13-02](#rn-13-02), [RN-13-03](#rn-13-03). Telas [TL-13-03](#tl-13-03), [TL-13-04](#tl-13-04). API [EP-13-08](#ep-13-08), [EP-13-09](#ep-13-09), [EP-13-10](#ep-13-10), [EP-13-11](#ep-13-11), [EP-13-12](#ep-13-12), [EP-13-13](#ep-13-13), [EP-13-14](#ep-13-14).

<a id="te-13-02"></a>**TE-13-02 · ponta a ponta** — Liberar transferência A→B, receber um de dois volumes e manter o outro em trânsito. Operador apenas de B recebe mas não embarca nem enxerga carga fora do seu acesso.

## Regras de negócio

### RN-13-01

Expedição de entrega exige romaneio fechado, conferência exata e elegibilidade dos volumes. A liberação muda posse, ativa romaneio e rota numa única transação. Impedir segunda expedição aberta por romaneio.

### RN-13-02

Conferência admite leitura e digitação do código. Ausente, excedente, avariado e duplicado aparecem separados. Excedente não entra automaticamente. Resolver via reabertura controlada do romaneio ou conciliação física.

### RN-13-03

Transferência tem depósito expedidor e destino distintos, responsável, relação de volumes e eventos de saída e chegada. Embarque exige origem e retira reservas operacionais. Recebimento parcial é válido; conclusão quando todos recebidos ou tratados via divergência com aprovação, sem baixa física implícita. Cancelar apenas antes da saída.

## Telas

### TL-13-01

**Fila de expedição** · `/admin/operacao/expedicao`

Tabela romaneio, depósito, veículo, entregador, contagem e status. Filtrar filial, depósito, status e data. Abrir em lote por romaneio elegível.

Carregamento e acesso [EP-13-01](#ep-13-01). Ações vinculadas [EP-13-03](#ep-13-03), [EP-13-04](#ep-13-04), [EP-13-05](#ep-13-05), [EP-13-06](#ep-13-06), [EP-13-07](#ep-13-07).

### TL-13-02

**Conferência de expedição** · `/admin/operacao/expedicao/:id`

Estação de leitura e tabela volumes esperados/lidos com divergências. Confirmação mostra total e entregador. Liberar ou cancelar abertura com motivo.

Carregamento e acesso [EP-13-02](#ep-13-02). Ações vinculadas [EP-13-03](#ep-13-03), [EP-13-04](#ep-13-04), [EP-13-05](#ep-13-05), [EP-13-06](#ep-13-06), [EP-13-07](#ep-13-07).

### TL-13-03

**Transferências** · `/admin/operacao/transferencias`

Lista protocolo, origem, destino, expedidos, recebidos e estado. Filtrar filial em qualquer ponta e período.

Carregamento e acesso [EP-13-08](#ep-13-08). Ações vinculadas [EP-13-10](#ep-13-10), [EP-13-11](#ep-13-11), [EP-13-12](#ep-13-12), [EP-13-13](#ep-13-13).

### TL-13-04

**Detalhe de transferência** · `/admin/operacao/transferencias/:id`

Em /novo selecionar depósitos, responsável e volumes. Na ficha, ler códigos no embarque e chegada, ver divergências, imprimir relação e cancelar antes da saída.

Carregamento e acesso [EP-13-09](#ep-13-09), [EP-13-14](#ep-13-14). Ações vinculadas [EP-13-10](#ep-13-10), [EP-13-11](#ep-13-11), [EP-13-12](#ep-13-12), [EP-13-13](#ep-13-13).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-13-01

`GET /api/v1/admin/expedicoes` · `expedicao.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, depotId, status, from, to`. Resposta `Page<DispatchView>`.

### EP-13-02

`GET /api/v1/admin/expedicoes/{id}` · `expedicao.read` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `DispatchDetail`.

### EP-13-03

`POST /api/v1/admin/expedicoes` · `expedicao.open` · TA,OS,OP

Entrada `manifestId:id, depotId:id`. Resposta `201 DispatchView`.

### EP-13-04

`POST /api/v1/admin/expedicoes/{id}/conferir` · `expedicao.check` · TA,OS,OP

Entrada `scannedCodes:str[], damagedCodes?:str[]`. Resposta `DispatchDetail`.

### EP-13-05

`POST /api/v1/admin/expedicoes/{id}/liberar` · `expedicao.release` · TA,OS,OP

Entrada `occurredAt:ts`. Resposta `DispatchDetail`.

### EP-13-06

`POST /api/v1/admin/expedicoes/lotes` · `expedicao.batch` · TA,OS,OP

Entrada `Bulk<acao:abrir ou liberar, payload correspondente>`. Resposta `202 JobRef`.

### EP-13-07

`POST /api/v1/admin/expedicoes/{id}/cancelar` · `expedicao.cancel` · TA,OS,OP

Entrada `reason:str`. Resposta `DispatchView`.

### EP-13-08

`GET /api/v1/admin/transferencias` · `expedicao.read-transfer` · TA,OS,OP,PL,AU

Entrada `Q; branchId, status, from, to`. Resposta `Page<TransferView>`.

### EP-13-09

`GET /api/v1/admin/transferencias/{id}` · `expedicao.read-transfer` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `TransferDetail`.

### EP-13-10

`POST /api/v1/admin/transferencias` · `expedicao.create-transfer` · TA,OS,OP

Entrada `fromDepotId:id, toDepotId:id, responsibleId:id, volumeIds:id[]`. Resposta `201 TransferDetail`.

### EP-13-11

`POST /api/v1/admin/transferencias/{id}/embarcar` · `expedicao.ship-transfer` · TA,OS,OP

Entrada `scannedCodes:str[], occurredAt:ts`. Resposta `TransferDetail`.

### EP-13-12

`POST /api/v1/admin/transferencias/{id}/receber` · `expedicao.receive-transfer` · TA,OS,OP

Entrada `scannedCodes:str[], occurredAt:ts, discrepancies?:ReconciliationResolution[]`. Resposta `TransferDetail`.

### EP-13-13

`POST /api/v1/admin/transferencias/{id}/cancelar` · `expedicao.cancel-transfer` · TA,OS,OP

Entrada `reason:str`. Resposta `TransferDetail`.

### EP-13-14

`GET /api/v1/admin/transferencias/{id}/arquivo` · `expedicao.download-transfer` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `arquivo PDF`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.dispatch

Escopo T/B. Campos `manifestId:@ops.manifest, depotId:@org.depot, status:open/checked/released/canceled, scannedVolumeIds:id[], discrepancy:json, releasedAt?:ts, reason?:str`.

UQ parcial manifestId para estados não cancelados; scans só retêm códigos reconhecidos e contagens de desconhecidos.

### ops.transfer

Escopo T/B bilateral. Campos `fromBranchId:@org.branch, toBranchId:@org.branch, fromDepotId:@org.depot, toDepotId:@org.depot, responsibleId:@iam.membership, status:TransferStatus, sentAt?:ts, closedAt?:ts, reason?:str, number:str, fileId?:@io.file_asset`.

Resolver e autorizar origem para criar/embarcar e destino para receber. Visão por ponta filtra projeção.

### ops.transfer_volume

Escopo T/B bilateral/C. Campos `transferId:@ops.transfer, volumeId:@ops.volume, clientId:@org.client, status:planned/in-transit/received/resolved, receivedAt?:ts, resolution?:str`.

UQ transferência e volume. Garantir reserva exclusiva e histórico de posse.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Expedição aberta ↔ conferida → liberada; aberta/conferida → cancelada. Transferência preparada → em trânsito → parcial ou recebida/encerrada com divergência; preparada → cancelada.

## Detalhes operacionais

Para transferência embarcada, emitir uma relação A4 numerada com origem, destino, responsável, hora real, códigos e totais. A via de saída se ancora ao snapshot de embarque. A tela mostra recebimentos posteriores. Um volume só troca filial de execução quando recebido. Persiste titularidade comercial original (M10).

Filial destino pode receber por digitação ou leitura, com um resultado por volume. Carga excedente não ganha posse só por leitura fora da relação. Volume faltante permanece em trânsito até chegada ou tratativa M12/M19. Cancelamento pré-saída libera reserva, mantém trilha e não move posse.
