# M10 · Encomendas, volumes e rastreamento

Controlar o pedido e seus volumes do aceite à baixa.

Pacote PK-04. Navegação Operação › Encomendas ou Entregas e rastreamento.

## Requisitos e aceite

### RF-10-01

Cadastrar encomendas, validar e aceitar pedidos individuais ou em lote, com cancelamento controlado.

Regras [RN-10-01](#rn-10-01), [RN-10-02](#rn-10-02). Telas [TL-10-01](#tl-10-01), [TL-10-02](#tl-10-02), [TL-10-03](#tl-10-03), [TL-10-04](#tl-10-04). API [EP-10-01](#ep-10-01), [EP-10-02](#ep-10-02), [EP-10-03](#ep-10-03), [EP-10-04](#ep-10-04), [EP-10-05](#ep-10-05), [EP-10-06](#ep-10-06), [EP-10-07](#ep-10-07), [EP-10-09](#ep-10-09), [EP-10-10](#ep-10-10).

<a id="te-10-01"></a>**TE-10-01 · ponta a ponta** — Cliente cria pedido de dois volumes. Operador aceita com serviço, área e tarifa válidos. Um segundo aceite não cria novo preço ou código e a alteração direta pós-aceite é recusada.

### RF-10-02

Rastrear encomenda e volumes por código, referência e cronologia, com projeção exclusiva do cliente.

Regras [RN-10-03](#rn-10-03). Telas [TL-10-02](#tl-10-02), [TL-10-03](#tl-10-03), [TL-10-05](#tl-10-05). API [EP-10-08](#ep-10-08), [EP-10-09](#ep-10-09), [EP-10-11](#ep-10-11), [EP-10-12](#ep-10-12), [EP-10-13](#ep-10-13).

<a id="te-10-02"></a>**TE-10-02 · integração com PostgreSQL/MinIO quando aplicável** — Consultar referência alheia retorna 404 item a item e exclui resultados de contagem. Cliente acompanha tentativas e devolução em linha do tempo sem notas internas ou histórico de outros clientes.

### RF-10-03

Selecionar volumes transferidos na fila de destino com projeção restrita e manter o rastreio comercial original.

Regras [RN-10-04](#rn-10-04). Telas [TL-10-01](#tl-10-01), [TL-10-02](#tl-10-02), [TL-10-05](#tl-10-05). API [EP-10-01](#ep-10-01), [EP-10-02](#ep-10-02), [EP-10-11](#ep-10-11).

<a id="te-10-03"></a>**TE-10-03 · integração com PostgreSQL/MinIO quando aplicável** — Após transferência parcial, filial destino consulta e processa o volume recebido sem ver dados de custódia de terceiro depósito. Preço e relógio permanecem vinculados à encomenda original.

## Regras de negócio

### RN-10-01

Referência externa é única por cliente inclusive após cancelamento. Um pedido possui um ou mais volumes numerados, origem, destino, serviço, filial e janela opcional. Peso e dimensões positivos. Dados de endereço/contato são snapshots. Código de rastreio e código do volume são opacos, imutáveis e sem PII.

### RN-10-02

Aceite valida cobertura, tarifação e janela, congela snapshots, calcula SLA e habilita minuta/etiqueta. Alterar antes do aceite exige versão. Cancelamento pré-posse exige motivo, libera planejamento e invalida documentos; com posse, tratar via M19 ou registrar correção em M17. Nenhuma etapa implícita declara posse ou entrega.

### RN-10-03

Estado da encomenda é composto dos volumes e casos ativos conforme M12/M16/M19. Exibir total previsto, entregue, devolvido e pendente. Ordenar eventos por occurredAt e desempatar por sequência monotônica do pedido. Projeção do cliente traduz motivo publicado, fase, data, cidade e ação disponível. Navegação usa portal autenticado.

### RN-10-04

Filial comercial e cliente originais são imutáveis. Uma transferência recebida concede processamento apenas dos volumes efetivamente sob guarda da filial destino ou que ela própria expediu. A filial original conserva o vínculo comercial e histórico, mas não expede volume remoto.

## Telas

### TL-10-01

**Fila de encomendas** · `/admin/operacao/encomendas`

Tabela código, referência, cliente, etapa, destino, volumes e SLA. Filtrar filial, cliente, serviço, etapa e período. Seleção para aceitar, cancelar, gerar documentos ou planejar; ações delegadas aos respectivos módulos.

Carregamento e acesso [EP-10-01](#ep-10-01). Ações vinculadas [EP-10-03](#ep-10-03), [EP-10-04](#ep-10-04), [EP-10-05](#ep-10-05), [EP-10-06](#ep-10-06), [EP-10-07](#ep-10-07).

### TL-10-02

**Ficha e formulário de encomenda** · `/admin/operacao/encomendas/:id`

Campos origem, destino, janela, serviço, volumes, referência, observação e extras. Rota /novo é modo de criação. Abas Eventos, Volumes, Documentos, Ocorrências e Preço com permissões independentes.

Carregamento e acesso [EP-10-02](#ep-10-02), [EP-10-08](#ep-10-08). Ações vinculadas [EP-10-03](#ep-10-03), [EP-10-04](#ep-10-04), [EP-10-05](#ep-10-05), [EP-10-06](#ep-10-06), [EP-10-07](#ep-10-07).

### TL-10-03

**Minhas encomendas** · `/cliente/encomendas`

Tabela referência, código, status, cidade, data prevista e quantidade. Busca por referência/código, filtros por data/etapa. Ações solicitar entrega, importar e abrir rastreamento.

Carregamento e acesso [EP-10-09](#ep-10-09). Ações vinculadas [EP-10-10](#ep-10-10), [EP-10-13](#ep-10-13).

### TL-10-04

**Solicitar entrega** · `/cliente/encomendas/nova`

Formulário em seções origem, destinatário, serviço e volumes. Prévia de cobertura M06. Preencher contato manual ou agenda M04. Erro no volume indica número do volume e campo.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas [EP-10-10](#ep-10-10).

### TL-10-05

**Rastreamento da encomenda** · `/cliente/encomendas/:id`

Cabeçalho código e fase. Linha do tempo, resumo do destino, previsão, contagem por volume, casos e comprovantes publicados. Ações para solicitar correção ou reentrega nos módulos correspondentes.

Carregamento e acesso [EP-10-11](#ep-10-11), [EP-10-12](#ep-10-12). Ações vinculadas [EP-10-13](#ep-10-13).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-10-01

`GET /api/v1/admin/encomendas` · `encomendas.read` · TA,OS,OP,PL,FI,AU

Entrada `Q; branchId, clientId, serviceId, status, from, to`. Resposta `Page<ShipmentView>`.

### EP-10-02

`GET /api/v1/admin/encomendas/{id}` · `encomendas.read` · TA,OS,OP,PL,FI,AU

Entrada `—`. Resposta `ShipmentDetail`.

### EP-10-03

`POST /api/v1/admin/encomendas` · `encomendas.create` · TA,OS,OP

Entrada `ShipmentInput + clientId:id, branchId:id`. Resposta `201 ShipmentView`.

### EP-10-04

`PATCH /api/v1/admin/encomendas/{id}` · `encomendas.edit` · TA,OS,OP

Entrada `ShipmentInput parcial, ao menos um campo`. Resposta `ShipmentDetail`.

### EP-10-05

`POST /api/v1/admin/encomendas/{id}/aceitar` · `encomendas.accept` · TA,OS,OP

Entrada `quoteId?:id, explicitPrice?:money, exception?:CoverageException, reason?:str`. Resposta `ShipmentDetail`.

### EP-10-06

`POST /api/v1/admin/encomendas/{id}/cancelar` · `encomendas.cancel` · TA,OS,OP

Entrada `reason:str`. Resposta `ShipmentView`.

### EP-10-07

`POST /api/v1/admin/encomendas/lotes` · `encomendas.batch` · TA,OS,OP

Entrada `Bulk<acao:aceitar/cancelar, payload do comando correspondente>`. Resposta `202 JobRef`.

### EP-10-08

`GET /api/v1/admin/encomendas/{id}/eventos` · `encomendas.read` · TA,OS,OP,PL,AU

Entrada `Q`. Resposta `Page<EventView>`.

### EP-10-09

`GET /api/v1/cliente/encomendas` · `encomendas.read-client` · CA,CO,CF,CL

Entrada `Q; status, from, to`. Resposta `Page<ClientShipmentView>`.

### EP-10-10

`POST /api/v1/cliente/encomendas` · `encomendas.create-client` · CA,CO

Entrada `ShipmentInput`. Resposta `201 ClientShipmentView`.

### EP-10-11

`GET /api/v1/cliente/encomendas/{id}` · `encomendas.read-client` · CA,CO,CF,CL

Entrada `—`. Resposta `ClientShipmentDetail`.

### EP-10-12

`GET /api/v1/cliente/encomendas/{id}/eventos` · `encomendas.read-client` · CA,CO,CF,CL

Entrada `Q`. Resposta `Page<ClientEventView>`.

### EP-10-13

`POST /api/v1/cliente/encomendas/{id}/cancelar` · `encomendas.cancel-client` · CA,CO

Entrada `reason:str`. Resposta `ClientShipmentView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.shipment

Escopo T/B/C. Campos `branchId:@org.branch, clientId:@org.client, ref:str, trackingCode:str, serviceId:@org.service_version, origin:ContactAddress, destination:ContactAddress, recipientId?:@org.recipient, window?:Window, notes?:str, extraCodes:str[], areaId?:@org.area, acceptedAt?:ts, dueAt?:ts, trackingState:ShipmentStatus, eventSequence:i64`.

UQ tenant, cliente e ref normalizada; trackingCode global aleatório. Índices por filial/fase e cliente/data. Código de rastreamento só resolvido com autorização.

### ops.volume

Escopo T/B/C. Campos `shipmentId:@ops.shipment, ordinal:i32, code:str, weightKg:dec3, lengthCm:dec2, widthCm:dec2, heightCm:dec2, state:VolumeStatus, currentMovementId?:id`.

UQ encomenda e ordinal e UQ code opaco. currentMovementId usa FK composta ao movimento do próprio volume.

### ops.shipment_event

Escopo T/B/C. Campos `shipmentId:@ops.shipment, sequence:i64, eventType:str, occurredAt:ts, recordedAt:ts, actorId?:@iam.membership, payload:json, publicPayload?:ClientEventData, sourceId?:id`.

UQ tenant, encomenda e sequence. Append-only. Correção referencia evento original.

### ops.volume_branch_access

Escopo T/B/C. Campos `volumeId:@ops.volume, shipmentId:@ops.shipment, branchId:@org.branch, activeHandling:bool, firstAt:ts, lastAt:ts`.

UQ volume e filial. Só a transação de movimento ativa/desativa autorização de manejo. A projeção separa informações de histórico e ação.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Solicitada → aceita → em operação → entregue/parcialmente concluída/devolvida por projeção. Solicitada ou aceita sem posse → cancelada. Cliente cancela somente solicitada. Exceção ativa gera indicador em paralelo ao estado de custódia.

## Detalhes operacionais

Projeção em ordem de precedência: cancelada por comando; entregue se todos os volumes entregues; devolvida se todos devolvidos; parcialmente concluída se todos terminais de naturezas diferentes ou encerramento parcial explícito previsto no M19; em operação com qualquer movimento após aceite; aceita se aceita e sem movimento; solicitada nos demais casos. Atrasada e com ocorrência são marcadores independentes.

A regra de roteamento estático dá precedência a /nova e /novo sobre :id. Escopo/filial do cliente vem da filial padrão ativa vinculada e inferida no servidor. Serviço pode ser listado pelo contrato de M06. Registrada exceção de cobertura, o aceite exige prazo explícito consistente e preço explícito autorizado.

A filial de execução valida presença física ou atribuição portadora pela origem do romaneio em curso. Conceder detalhamento limitado de encomenda e endereço operacional apenas se houver volume alcançável. Filial comercial controla preço, SLA e faturamento. Reatribuição de cliente/filial comercial requer novo pedido, sob regra de cancelamento pré-posse.
