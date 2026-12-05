# M19 · Reentregas, devoluções e perdas

Resolver entregas pendentes com cadeia de custódia e autorização.

Pacote PK-09. Navegação Operação › Logística reversa ou Reentregas e devoluções.

## Requisitos e aceite

### RF-19-01

Solicitar e decidir reentrega, reagendar e vincular novo percurso, com consulta pelo cliente.

Regras [RN-19-01](#rn-19-01), [RN-19-02](#rn-19-02). Telas [TL-19-01](#tl-19-01), [TL-19-02](#tl-19-02), [TL-19-03](#tl-19-03), [TL-19-04](#tl-19-04). API [EP-19-01](#ep-19-01), [EP-19-02](#ep-19-02), [EP-19-03](#ep-19-03), [EP-19-04](#ep-19-04), [EP-19-05](#ep-19-05), [EP-19-06](#ep-19-06), [EP-19-07](#ep-19-07), [EP-19-08](#ep-19-08).

<a id="te-19-01"></a>**TE-19-01 · ponta a ponta** — Pedido solicitado após insucesso e retorno ao depósito é aprovado com nova janela. Não cria novo código de rastreio. Duas aprovações concorrentes não reservam duas reentregas.

### RF-19-02

Autorizar e receber devolução total ou parcial, registrar perda e disponibilizar acompanhamento.

Regras [RN-19-02](#rn-19-02), [RN-19-03](#rn-19-03). Telas [TL-19-02](#tl-19-02), [TL-19-04](#tl-19-04). API [EP-19-09](#ep-19-09), [EP-19-10](#ep-19-10), [EP-19-11](#ep-19-11), [EP-19-13](#ep-19-13), [EP-19-12](#ep-19-12), [EP-19-14](#ep-19-14).

<a id="te-19-02"></a>**TE-19-02 · integração com PostgreSQL/MinIO quando aplicável** — Devolução de um volume exige posse e comprovante. Segundo volume permanece pendente. Perda só encerra após evidência e aprovação por outro ator.

## Regras de negócio

### RN-19-01

Reentrega usa a mesma encomenda, apenas volumes pendentes, motivo, janela e vínculo ao evento anterior. Uma tratativa reversa ativa por volume. Cliente pode solicitar dentro de janela configurada, antes de devolução autorizada ou estado terminal.

### RN-19-02

Supervisão decide cobrança, nova janela e eventual ampliação de tentativas com motivo. Volume volta ao planejamento só sob posse elegível e sem rota em execução. SLA original preservado; nova promessa é métrica separada.

### RN-19-03

Devolução tem destino/remetente, autorização, volumes e comprovante obrigatório ao transferir posse ao recebedor. Perda/avaria irrecuperável exige evidência, aprovação por outro supervisor e evento de baixa; avaria recuperável mantém custódia. Entregas e devoluções já terminais exigem compensação auditada prévia. Concluir financeiro em M21/M22.

## Telas

### TL-19-01

**Fila de reentregas e devoluções** · `/admin/operacao/reversa`

Filtros tipo, cliente, filial, idade, motivo e fase. Tabela referência, volumes, prazo e destino. Abrir solicitação administrativa.

Carregamento e acesso [EP-19-01](#ep-19-01). Ações vinculadas [EP-19-03](#ep-19-03), [EP-19-04](#ep-19-04), [EP-19-05](#ep-19-05).

### TL-19-02

**Tratativa reversa** · `/admin/operacao/reversa/:id`

Seções de volumes, decisão, janela, cobrança e posse. Aprovar, recusar, agendar, registrar perda com evidência, confirmar devolução ou cancelar. Mostrar dependências pendentes.

Carregamento e acesso [EP-19-02](#ep-19-02). Ações vinculadas [EP-19-03](#ep-19-03), [EP-19-04](#ep-19-04), [EP-19-05](#ep-19-05), [EP-19-09](#ep-19-09), [EP-19-10](#ep-19-10), [EP-19-11](#ep-19-11), [EP-19-12](#ep-19-12), [EP-19-13](#ep-19-13), [EP-19-14](#ep-19-14).

### TL-19-03

**Minhas reentregas e devoluções** · `/cliente/reversa`

Tabela pedido, tipo, status, janela, quantidades e motivo publicado. Botão solicitar reentrega a partir de pedido elegível.

Carregamento e acesso [EP-19-06](#ep-19-06). Ações vinculadas [EP-19-08](#ep-19-08).

### TL-19-04

**Acompanhar tratativa e pedir reentrega** · `/cliente/reversa/:id`

Dados de status, eventos, nova janela, destino resumido e comprovante publicado. Formulário de solicitação fica também na ficha M10, seleciona volumes e motivo.

Carregamento e acesso [EP-19-07](#ep-19-07). Ações vinculadas [EP-19-08](#ep-19-08).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-19-01

`GET /api/v1/admin/reversa` · `reversa.read` · TA,OS,OP,PL,FI,AU

Entrada `Q; branchId, clientId, status, kind`. Resposta `Page<ReverseView>`.

### EP-19-02

`GET /api/v1/admin/reversa/{id}` · `reversa.read` · TA,OS,OP,PL,FI,AU

Entrada `—`. Resposta `ReverseDetail`.

### EP-19-03

`POST /api/v1/admin/reentregas` · `reversa.request` · TA,OS,OP

Entrada `shipmentId:id, volumeIds:id[], reason:str, window?:Window`. Resposta `201 ReverseView`.

### EP-19-04

`POST /api/v1/admin/reversa/{id}/decidir` · `reversa.decide` · TA,OS

Entrada `decision:approve/reject, reason:str, window?:Window, extraCharge?:money, attemptsGranted?:i32`. Resposta `ReverseView`.

### EP-19-05

`POST /api/v1/admin/reentregas/{id}/programar` · `reversa.schedule` · TA,OS,OP,PL

Entrada `window:Window`. Resposta `ReverseView`.

### EP-19-06

`GET /api/v1/cliente/reversa` · `reversa.read-client` · CA,CO,CL

Entrada `Q; status, kind, from, to`. Resposta `Page<ClientReverseView>`.

### EP-19-07

`GET /api/v1/cliente/reversa/{id}` · `reversa.read-client` · CA,CO,CL

Entrada `—`. Resposta `ClientReverseView`.

### EP-19-08

`POST /api/v1/cliente/reentregas` · `reversa.request-client` · CA,CO

Entrada `shipmentId:id, volumeIds:id[], reason:str, window?:Window`. Resposta `201 ClientReverseView`.

### EP-19-09

`POST /api/v1/admin/devolucoes` · `reversa.request-return` · TA,OS,OP

Entrada `shipmentId:id, volumeIds:id[], destination:ContactAddress, reason:str`. Resposta `201 ReverseView`.

### EP-19-10

`POST /api/v1/admin/devolucoes/{id}/confirmar` · `reversa.confirm-return` · TA,OS,OP

Entrada `volumeIds:id[], proofId:id, occurredAt:ts`. Resposta `ReverseView`.

### EP-19-11

`POST /api/v1/admin/reversa/{id}/registrar-perda` · `reversa.record-loss` · TA,OS

Entrada `volumeIds:id[], evidenceId:id, reason:str, stage:propose/approve`. Resposta `ReverseView`.

### EP-19-12

`POST /api/v1/admin/reversa/{id}/cancelar` · `reversa.cancel` · TA,OS

Entrada `reason:str`. Resposta `ReverseView`.

### EP-19-13

`POST /api/v1/admin/perdas` · `reversa.record-loss` · TA,OS

Entrada `shipmentId:id, volumeIds:id[], evidenceId:id, reason:str`. Resposta `201 ReverseView`.

### EP-19-14

`POST /api/v1/admin/devolucoes/{id}/compensar` · `reversa.compensate-return` · TA,OS

Entrada `volumeIds:id[], occurredAt:ts, evidenceId:id, reason:str`. Resposta `ReverseView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.reverse_case

Escopo T/B/C. Campos `shipmentId:@ops.shipment, kind:redelivery/return/loss, status:ReverseStatus, window?:Window, destination?:ContactAddress, reason:str, decisionReason?:str, decisionBy?:@iam.membership, lossProposedBy?:@iam.membership, evidenceId?:@io.file_asset, chargeId?:id, attemptsGranted?:i32`.

Cobrança e eventos transacionais com operação. Decide só solicitados.

### ops.reverse_volume

Escopo T/B/C. Campos `caseId:@ops.reverse_case, volumeId:@ops.volume, active:bool, resolvedAt?:ts, proofId?:@ops.proof, state:pending/scheduled/delivered/returned/lost/released`.

UQ parcial volume ativo. Disponibilidade para reentrega depende de guarda atual.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Solicitada → aprovada/recusada. Aprovada → programada → em execução → concluída/parcial. Solicitada/aprovada/programada → cancelada antes de movimento. Perda parte de tratativa própria ou existente compatível, registra proposta de baixa e exige outro supervisor para encerrar volumes.

## Detalhes operacionais

Pedido de devolução e perda exigem motivo de catálogo ou justificativa conforme política ativa. O estágio propose não movimenta a carga. Antes da aprovação de perda, suspender novas reservas. Aprovação de perda pode ocorrer enquanto outro fluxo bloqueado detém a carga apenas após remover suas reservas e reconciliar as pendências.

A fila M14 recebe devoluções para o endereço autorizado. Conferir volumes de retorno ao depósito antes de criar nova saída. Entrega registrada após reentrega encerra apenas os volumes da reentrega correspondentes. Caso todo terminal com mistura parcial, fechar indicando quantidade por resultado, sem considerar pendência resolvida em lote sem conferência de cada volume.

A decisão de devolução documenta destino e autorização. Ao planejar o retorno, a parada referencia o caso aprovado e os volumes partem com o portador do romaneio. A confirmação de retorno aceita subconjunto, valida tipo return do comprovante e fecha apenas o conjunto confirmado. A compensação de devolução usa pré-condição de último movimento e revogação da publicação conforme M18.

Compensação de devolução indevida exige confirmação de custódia real, desfaz desfecho por movimentos compensatórios e atualiza prova, caso, SLA e financeiro de forma coordenada, com a mesma guarda de dependência financeira de M16. Perda aprovada exige revisão por supervisão e fluxo M12 de correção para recuperar posse, com prova e cadeia documentada.
