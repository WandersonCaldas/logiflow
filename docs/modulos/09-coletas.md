# M09 · Solicitação e execução de coletas

Agendar, atribuir e registrar coleta manualmente no administrativo.

Pacote PK-04. Navegação Operação › Coletas ou Minhas coletas.

## Requisitos e aceite

### RF-09-01

Registrar, acompanhar, aceitar, reagendar e cancelar solicitações individuais de coleta nos portais.

Regras [RN-09-01](#rn-09-01), [RN-09-02](#rn-09-02). Telas [TL-09-01](#tl-09-01), [TL-09-02](#tl-09-02), [TL-09-03](#tl-09-03), [TL-09-04](#tl-09-04). API [EP-09-01](#ep-09-01), [EP-09-02](#ep-09-02), [EP-09-03](#ep-09-03), [EP-09-04](#ep-09-04), [EP-09-05](#ep-09-05), [EP-09-06](#ep-09-06), [EP-09-11](#ep-09-11), [EP-09-12](#ep-09-12), [EP-09-13](#ep-09-13), [EP-09-14](#ep-09-14).

<a id="te-09-01"></a>**TE-09-01 · ponta a ponta** — Cliente solicita coleta com janela válida. Administrador agenda. Cliente acompanha e só pode cancelar antes de agendada. Reagendamento preserva janela anterior no histórico.

### RF-09-02

Atribuir coleta, registrar insucesso ou recolhimento com volumes identificados, individual e em lote.

Regras [RN-09-02](#rn-09-02), [RN-09-03](#rn-09-03). Telas [TL-09-02](#tl-09-02). API [EP-09-07](#ep-09-07), [EP-09-08](#ep-09-08), [EP-09-09](#ep-09-09), [EP-09-10](#ep-09-10).

<a id="te-09-02"></a>**TE-09-02 · integração com PostgreSQL/MinIO quando aplicável** — Recolher dois volumes vinculados grava posse para cada volume. Competir com a mesma coleta impede um segundo recolhimento. Um item inválido no lote não desfaz item válido.

## Regras de negócio

### RN-09-01

Uma coleta vincula cliente, filial, nome/contato de origem, endereço, janela, serviço e contagem prevista. Pode relacionar várias encomendas do mesmo cliente e filial; uma encomenda tem no máximo uma coleta ativa. Sem encomendas, pode ser encerrada sem carga somente em insucesso. Antes de concluir com carga, criar/vincular encomendas e etiquetar os volumes correspondentes.

### RN-09-02

Aceite exige cobertura, serviço e janela futura. Atribuição pode ocorrer pelo plano M14 ou manualmente com entregador disponível e referência operacional. Após recolhimento, ajustes usam correção auditada e movimentação compensatória. Cancelamento administrativo pré-recolhimento libera reserva.

### RN-09-03

Registrar resultado com occurredAt, ator, motivo em insucesso e quantidade real na coleta. Divergência justificada é ocorrência e coleta parcial pode completar desde que volumes faltantes permaneçam sem custódia. Sincronizar rota/ocorrência e emissão do evento com M12.

## Telas

### TL-09-01

**Fila de coletas** · `/admin/operacao/coletas`

Tabela protocolo, cliente, janela, área, estado, entregador e quantidade. Filtros por período, estado, filial, cliente e entregador. Criar individual, selecionar lote para atribuir/cancelar e navegar à agenda.

Carregamento e acesso [EP-09-01](#ep-09-01). Ações vinculadas [EP-09-03](#ep-09-03), [EP-09-04](#ep-09-04), [EP-09-05](#ep-09-05), [EP-09-06](#ep-09-06).

### TL-09-02

**Formulário e ficha de coleta** · `/admin/operacao/coletas/:id`

Campos de origem, serviço, janela, referência e contagem. Seções de encomendas, execução e histórico. Ocorrência exige motivo. Recolhimento solicita IDs e quantidade, com divergência destacada. Rota /novo usa o mesmo componente no modo de cadastro.

Carregamento e acesso [EP-09-02](#ep-09-02). Ações vinculadas [EP-09-03](#ep-09-03), [EP-09-04](#ep-09-04), [EP-09-05](#ep-09-05), [EP-09-06](#ep-09-06), [EP-09-07](#ep-09-07), [EP-09-08](#ep-09-08), [EP-09-09](#ep-09-09), [EP-09-10](#ep-09-10).

### TL-09-03

**Minhas coletas** · `/cliente/coletas`

Tabela protocolo, janela, endereço resumido e estado; filtrar janela e situação. Botões solicitar e abrir.

Carregamento e acesso [EP-09-11](#ep-09-11). Ações vinculadas [EP-09-13](#ep-09-13), [EP-09-14](#ep-09-14).

### TL-09-04

**Solicitação e rastreio de coleta** · `/cliente/coletas/:id`

Origem, contato, serviço, janela, total e observação. Rota /novo inicia formulário. Ficha mostra eventos publicados e cancelar quando solicitada.

Carregamento e acesso [EP-09-12](#ep-09-12). Ações vinculadas [EP-09-13](#ep-09-13), [EP-09-14](#ep-09-14).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-09-01

`GET /api/v1/admin/coletas` · `coletas.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, clientId, status, from, to, courierId`. Resposta `Page<PickupView>`.

### EP-09-02

`GET /api/v1/admin/coletas/{id}` · `coletas.read` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `PickupDetail`.

### EP-09-03

`POST /api/v1/admin/coletas` · `coletas.create` · TA,OS,OP

Entrada `PickupInput + clientId:id, branchId:id`. Resposta `201 PickupView`.

### EP-09-04

`POST /api/v1/admin/coletas/{id}/aceitar` · `coletas.schedule` · TA,OS,OP

Entrada `window:Window, exception?:CoverageException, explicitPrice?:money`. Resposta `PickupView`.

### EP-09-05

`POST /api/v1/admin/coletas/{id}/reagendar` · `coletas.schedule` · TA,OS,OP

Entrada `window:Window, reason:str`. Resposta `PickupView`.

### EP-09-06

`POST /api/v1/admin/coletas/{id}/cancelar` · `coletas.cancel` · TA,OS,OP

Entrada `reason:str`. Resposta `PickupView`.

### EP-09-07

`POST /api/v1/admin/coletas/{id}/atribuir` · `coletas.execute` · TA,OS,OP,PL

Entrada `courierId:id, vehicleId:id, window:Window`. Resposta `PickupView`.

### EP-09-08

`POST /api/v1/admin/coletas/{id}/recolher` · `coletas.execute` · TA,OS,OP

Entrada `shipmentIds:id[], volumeIds:id[], occurredAt:ts, discrepancyReason?:str`. Resposta `PickupDetail`.

### EP-09-09

`POST /api/v1/admin/coletas/{id}/insucesso` · `coletas.execute` · TA,OS,OP

Entrada `reasonCode:str, occurredAt:ts, notes?:str`. Resposta `PickupDetail`.

### EP-09-10

`POST /api/v1/admin/coletas/lotes` · `coletas.batch` · TA,OS,OP

Entrada `Bulk<acao:atribuir/cancelar/recolher/insucesso, payload do comando correspondente>`. Resposta `202 JobRef`.

### EP-09-11

`GET /api/v1/cliente/coletas` · `coletas.read-client` · CA,CO,CL

Entrada `Q; from, to, status`. Resposta `Page<ClientPickupView>`.

### EP-09-12

`GET /api/v1/cliente/coletas/{id}` · `coletas.read-client` · CA,CO,CL

Entrada `—`. Resposta `ClientPickupDetail`.

### EP-09-13

`POST /api/v1/cliente/coletas` · `coletas.create-client` · CA,CO

Entrada `PickupInput`. Resposta `201 ClientPickupView`.

### EP-09-14

`POST /api/v1/cliente/coletas/{id}/cancelar` · `coletas.cancel-client` · CA,CO

Entrada `reason:str`. Resposta `ClientPickupView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.pickup

Escopo T/B/C. Campos `branchId:@org.branch, clientId:@org.client, ref:str, serviceId:@org.service_version, origin:ContactAddress, window:Window, expectedVolumes:i32, notes?:str, courierId?:@org.courier, vehicleId?:@org.vehicle, status:PickupStatus, exception?:CoverageException, collectedAt?:ts, chargeSnapshot?:MoneyPart[]`.

UQ tenant, cliente e ref normalizada. Índice de fila por filial, status e janela.

### ops.pickup_shipment

Escopo T/B/C. Campos `pickupId:@ops.pickup, shipmentId:@ops.shipment, active:bool`.

UQ parcial por encomenda ativa. Encerrar vínculo anterior antes de reagendar em outra coleta.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Solicitada → agendada → atribuída → recolhida/insucesso. Agendada ou atribuída → agendada por reagendamento; insucesso → agendada por decisão administrativa. Solicitada/agendada/atribuída/insucesso → cancelada conforme ator e antes de posse. Recolhida é terminal.

## Detalhes operacionais

Atribuição manual reserva frota via o mesmo índice de M14 (fonte coleta em vez de routeId) e libera no fim/cancelamento/insucesso. Fluxo individual usa os mesmos critérios de janela e capacidade aplicáveis ao plano. Posse após coleta fica com o entregador até recebimento em depósito.

SLA da coleta termina no primeiro recolhimento confirmado com posse, inclusive parcial com ocorrência de divergência; cancelamento termina como cancelado. Coleta com insucesso fica aberta ao prazo até reagendamento com mesmo relógio ou cancelamento. Encargo de coleta avulsa usa adicional fixo do serviço/tabela configurado para a coleta e evento de recolhimento, sem somar novamente quando o contrato incluir coleta no frete.

A exceção de cobertura de coleta requer supervisor, prazo e valor explícito de coleta quando avulsa. Valor de coleta incluída no frete é zero. Registrar versão da política e origem do preço no aceite. Persiste o snapshot somente em operação com cobrança própria.
