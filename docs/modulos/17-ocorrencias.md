# M17 · Ocorrências e correções de endereço

Tratar exceções com fila, responsabilidade e transparência seletiva.

Pacote PK-09. Navegação Operação › Ocorrências ou Acompanhamento.

## Requisitos e aceite

### RF-17-01

Abrir, atribuir, publicar e resolver ocorrências, com vista controlada do cliente.

Regras [RN-17-01](#rn-17-01), [RN-17-02](#rn-17-02). Telas [TL-17-01](#tl-17-01), [TL-17-02](#tl-17-02), [TL-17-03](#tl-17-03), [TL-17-04](#tl-17-04). API [EP-17-01](#ep-17-01), [EP-17-02](#ep-17-02), [EP-17-03](#ep-17-03), [EP-17-04](#ep-17-04), [EP-17-05](#ep-17-05), [EP-17-06](#ep-17-06), [EP-17-10](#ep-17-10).

<a id="te-17-01"></a>**TE-17-01 · ponta a ponta** — Publicar versão sanitizada exibe motivo e próximo passo ao cliente sem notas internas. Resolução exige código/motivo e preserva eventos.

### RF-17-02

Solicitar, revisar, aprovar ou recusar correção de endereço sem perder versões anteriores.

Regras [RN-17-02](#rn-17-02), [RN-17-03](#rn-17-03). Telas [TL-17-02](#tl-17-02), [TL-17-04](#tl-17-04), [TL-17-05](#tl-17-05). API [EP-17-07](#ep-17-07), [EP-17-08](#ep-17-08), [EP-17-09](#ep-17-09).

<a id="te-17-02"></a>**TE-17-02 · integração com PostgreSQL/MinIO quando aplicável** — Correção com carga já em rota não é aplicada enquanto volume não retornar ou a parada não estiver liberada. Aprovação em condição válida cria snapshot, recalcula elegibilidade e invalida etiqueta aplicável.

### RF-17-03

Acompanhar o estado das próprias propostas de endereço no rastreamento.

Regras [RN-17-02](#rn-17-02), [RN-17-03](#rn-17-03). Telas [TL-17-05](#tl-17-05), [TL-17-04](#tl-17-04). API [EP-17-11](#ep-17-11).

<a id="te-17-03"></a>**TE-17-03 · integração com PostgreSQL/MinIO quando aplicável** — Cliente vê apenas propostas da sua encomenda e o desfecho publicado, sem identificadores do aprovador.

## Regras de negócio

### RN-17-01

Motivos têm código, tipo, visibilidade, evidência obrigatória e indicador de bloqueio definidos no M25. Exceções típicas: ausente, endereço incorreto, recusa, avaria, extravio, atraso, divergência e restrição de acesso. Uma ocorrência ativa por causa lógica e conjunto de volumes.

### RN-17-02

Cliente vê apenas campos aprovados para publicação. Notas internas e PII excedente ficam em projeção interna. Ator e motivo exigidos para resolução/reabertura. Pendência do cliente não pausa SLA automaticamente.

### RN-17-03

Correção congela anterior/proposta com rastreabilidade. Antes do embarque, revalidar cobertura, impacto de SLA, tarifa e rota, exigir aprovação e republicação de documentos afetados. Durante rota, aguardar retorno ao controle administrativo. Estado terminal exige antes compensação aplicável ou novo pedido.

## Telas

### TL-17-01

**Ocorrências operacionais** · `/admin/operacao/ocorrencias`

Fila severidade, idade, motivo, responsável, SLA e estado. Filtrar filial, cliente, categoria e pendências. Abrir manualmente com seleção de volumes e selecionar itens para atribuir ou resolver em lote.

Carregamento e acesso [EP-17-01](#ep-17-01). Ações vinculadas [EP-17-03](#ep-17-03), [EP-17-04](#ep-17-04), [EP-17-10](#ep-17-10).

### TL-17-02

**Tratativa da ocorrência** · `/admin/operacao/ocorrencias/:id`

Resumo, responsável, evidências e eventos. Editores separados para nota interna e publicação ao cliente. Ações resolver, reabrir, solicitar correção e decidir proposta.

Carregamento e acesso [EP-17-02](#ep-17-02). Ações vinculadas [EP-17-03](#ep-17-03), [EP-17-04](#ep-17-04), [EP-17-10](#ep-17-10), [EP-17-07](#ep-17-07), [EP-17-09](#ep-17-09).

### TL-17-03

**Minhas ocorrências** · `/cliente/ocorrencias`

Tabela pedido, motivo público, data, pendência e status. Filtro por ação requerida e período. Abrir detalhes autorizados.

Carregamento e acesso [EP-17-05](#ep-17-05). Ações vinculadas conforme comportamento descrito acima.

### TL-17-04

**Acompanhamento da ocorrência** · `/cliente/ocorrencias/:id`

Mostrar histórico público e orientação. Link para rastreamento e solicitação de correção quando elegível.

Carregamento e acesso [EP-17-06](#ep-17-06). Ações vinculadas [EP-17-08](#ep-17-08).

### TL-17-05

**Corrigir endereço** · `—`

Painel na ficha da encomenda ou ocorrência. Adicionar endereço proposto e motivo. Comparar antes/depois; supervisor vê cobertura, etiqueta, SLA e diferença de preço antes de decidir.

Carregamento e acesso conteúdo estático ou acesso definido no texto da tela. Ações vinculadas [EP-17-07](#ep-17-07), [EP-17-08](#ep-17-08), [EP-17-09](#ep-17-09).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-17-01

`GET /api/v1/admin/ocorrencias` · `ocorrencias.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, clientId, status, reasonCode, assigneeId`. Resposta `Page<IncidentView>`.

### EP-17-02

`GET /api/v1/admin/ocorrencias/{id}` · `ocorrencias.read` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `IncidentDetail`.

### EP-17-03

`POST /api/v1/admin/ocorrencias` · `ocorrencias.open` · TA,OS,OP

Entrada `shipmentId:id, volumeIds:id[], reasonCode:str, occurredAt:ts, notes?:str, evidenceIds?:id[]`. Resposta `201 IncidentView`.

### EP-17-04

`POST /api/v1/admin/ocorrencias/{id}/acoes` · `ocorrencias.manage` · TA,OS,OP

Entrada `action:assign/publish/resolve/reopen/await-client, assigneeId?:id, publicMessage?:str, note?:str, resolution?:str, reason?:str`. Resposta `IncidentDetail`.

### EP-17-05

`GET /api/v1/cliente/ocorrencias` · `ocorrencias.read-client` · CA,CO,CL

Entrada `Q; status, from, to, needsAction`. Resposta `Page<ClientIncidentView>`.

### EP-17-06

`GET /api/v1/cliente/ocorrencias/{id}` · `ocorrencias.read-client` · CA,CO,CL

Entrada `—`. Resposta `ClientIncidentView`.

### EP-17-07

`POST /api/v1/admin/encomendas/{id}/correcoes-de-endereco` · `ocorrencias.request` · TA,OS,OP

Entrada `address:Address, reason:str`. Resposta `201 CorrectionView`.

### EP-17-08

`POST /api/v1/cliente/encomendas/{id}/correcoes-de-endereco` · `ocorrencias.request-client` · CA,CO

Entrada `address:Address, reason:str`. Resposta `201 ClientCorrectionView`.

### EP-17-09

`POST /api/v1/admin/correcoes-de-endereco/{id}/decidir` · `ocorrencias.decide` · TA,OS

Entrada `decision:approve/reject, reason:str, repriceAcknowledged?:bool, exception?:CoverageException`. Resposta `CorrectionView`.

### EP-17-10

`POST /api/v1/admin/ocorrencias/lotes` · `ocorrencias.manage` · TA,OS,OP

Entrada `Bulk<acao:assign/resolve, payload correspondente>`. Resposta `202 JobRef`.

### EP-17-11

`GET /api/v1/cliente/encomendas/{id}/correcoes-de-endereco` · `ocorrencias.read-corrections` · CA,CO,CL

Entrada `Q`. Resposta `Page<ClientCorrectionView>`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.incident

Escopo T/B/C. Campos `shipmentId:@ops.shipment, reasonCode:str, volumeIds:id[], assigneeId?:@iam.membership, occurredAt:ts, severity:i32, status:IncidentStatus, publicMessage?:str, notes?:str, evidenceIds?:id[], resolution?:str`.

UQ ativa por causa lógica e conjunto canonical de volumes. Eventos sucessivos preservados na encomenda.

### ops.address_correction

Escopo T/B/C. Campos `shipmentId:@ops.shipment, incidentId:@ops.incident, oldAddress:Address, proposedAddress:Address, status:pending/approved/rejected, requesterId:@iam.membership, approverId?:@iam.membership, reason:str, decisionReason?:str, decidedAt?:ts`.

Uma pendente por encomenda. Preservar versões de decisão. Ajuste financeiro em documento próprio.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Aberta → em análise ↔ aguardando cliente → resolvida. Resolvida → reaberta com motivo. Correção pendente → aprovada ou recusada. Publicação ao cliente é marca independente da fase.
