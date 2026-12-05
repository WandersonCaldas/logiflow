# M16 · Entregas e tentativas manuais

Encerrar paradas e registrar resultados reconciliados com a custódia.

Pacote PK-09. Navegação Operação › Entregas.

## Requisitos e aceite

### RF-16-01

Registrar entrega total ou parcial com evidência, manualmente e em lote.

Regras [RN-16-01](#rn-16-01), [RN-16-02](#rn-16-02). Telas [TL-16-01](#tl-16-01), [TL-16-02](#tl-16-02). API [EP-16-01](#ep-16-01), [EP-16-02](#ep-16-02), [EP-16-03](#ep-16-03), [EP-16-04](#ep-16-04).

<a id="te-16-01"></a>**TE-16-01 · ponta a ponta** — Operador baixa um de dois volumes com evidência limpa. Só o volume informado passa a entregue. Sem comprovante exigido ou posse do mesmo portador, nenhum efeito é persistido.

### RF-16-02

Registrar tentativas malsucedidas, consultar histórico e compensar baixa errada.

Regras [RN-16-02](#rn-16-02), [RN-16-03](#rn-16-03). Telas [TL-16-02](#tl-16-02), [TL-16-03](#tl-16-03). API [EP-16-05](#ep-16-05), [EP-16-06](#ep-16-06), [EP-16-07](#ep-16-07).

<a id="te-16-02"></a>**TE-16-02 · integração com PostgreSQL/MinIO quando aplicável** — Duas tentativas com a mesma idempotency key geram um evento. Ao atingir limite, nova tentativa falha até decisão autorizada. Compensação bloqueia se existe fatura ou ocorrência incompatível sem ajuste prévio.

## Regras de negócio

### RN-16-01

Entrega exige volume sob posse do entregador selecionado, encomenda ativa, parada/romaneio em execução ou retirada/entrega direta com autorização e cadeia de custódia explícita. Comprovante válido segue M18. Entrega parcial afeta só IDs declarados.

### RN-16-02

Tentativa é por encomenda e janela efetivamente tentada, com IDs exatos de volumes, entregador, ocorridoEm, motivo e resultado. Insucesso não altera posse e abre ou atualiza ocorrência. Não duplicar a mesma execução. Recolhimento pelo depósito no retorno segue M12.

### RN-16-03

Correção de sucesso exige supervisor, motivo e evidência. Reabre volumes somente por compensação do M12, invalida vínculo do comprovante com evento corrigido e notifica cliente quando já publicado. Encargos e comissões usam estorno/reclassificação. Efeitos reconciliados já baixados exigem fluxo do M21/M22 antes.

## Telas

### TL-16-01

**Fila de entregas** · `/admin/operacao/entregas`

Tabela código, romaneio, situação, destinatário resumido, paradas, SLA e tentativas. Filtrar entregador, data, cliente e estado. Ações de lote conforme autorização.

Carregamento e acesso [EP-16-01](#ep-16-01). Ações vinculadas [EP-16-03](#ep-16-03), [EP-16-04](#ep-16-04).

### TL-16-02

**Registro de resultado de entrega** · `/admin/operacao/entregas/:id`

Painel de posse, volumes elegíveis, ocorridoEm e resultado. Sucesso pede recebedor e comprovante conforme serviço. Insucesso pede motivo, notas e anexos quando exigidos. Conflito mantém edição e permite recarregar.

Carregamento e acesso [EP-16-02](#ep-16-02). Ações vinculadas [EP-16-03](#ep-16-03), [EP-16-04](#ep-16-04), [EP-16-05](#ep-16-05), [EP-16-07](#ep-16-07).

### TL-16-03

**Histórico de tentativas** · `—`

Aba na ficha de entrega. Exibir data, volumes, resultado, ator, justificativa, comprovante e vínculos. Acionar compensação com confirmação e motivo quando permitido.

Carregamento e acesso [EP-16-06](#ep-16-06). Ações vinculadas [EP-16-05](#ep-16-05), [EP-16-07](#ep-16-07).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-16-01

`GET /api/v1/admin/entregas` · `entregas.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, clientId, from, to, courierId, status`. Resposta `Page<DeliveryView>`.

### EP-16-02

`GET /api/v1/admin/entregas/{id}` · `entregas.read` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `DeliveryDetail`.

### EP-16-03

`POST /api/v1/admin/entregas/{id}/concluir` · `entregas.finish` · TA,OS,OP

Entrada `volumeIds:id[], courierId:id, stopId?:id, occurredAt:ts, proofId:id, directReason?:str, directDepotId?:id`. Resposta `DeliveryDetail`.

### EP-16-04

`POST /api/v1/admin/entregas/lotes` · `entregas.batch` · TA,OS,OP

Entrada `Bulk<acao:concluir/insucesso, payload do comando correspondente>`. Resposta `202 JobRef`.

### EP-16-05

`POST /api/v1/admin/entregas/{id}/tentativas` · `entregas.fail` · TA,OS,OP

Entrada `volumeIds:id[], courierId:id, stopId?:id, occurredAt:ts, reasonCode:str, evidenceIds?:id[], notes?:str`. Resposta `201 AttemptView`.

### EP-16-06

`GET /api/v1/admin/entregas/{id}/tentativas` · `entregas.read` · TA,OS,OP,PL,AU

Entrada `Q`. Resposta `Page<AttemptView>`.

### EP-16-07

`POST /api/v1/admin/entregas/{id}/tentativas/{attemptId}/compensar` · `entregas.reverse` · TA,OS

Entrada `volumeIds:id[], occurredAt:ts, evidenceId:id, reason:str`. Resposta `AttemptView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.delivery_attempt

Escopo T/B/C. Campos `shipmentId:@ops.shipment, stopId?:@ops.stop, courierId:@org.courier, clientId:@org.client, attemptNo:i32, occurredAt:ts, outcome:success/failure/reversal, reasonCode?:str, notes?:str, proofId?:@ops.proof, evidenceIds?:id[], reversesId?:@ops.delivery_attempt`.

UQ shipment e attemptNo; evidências vinculadas via relação escopada. Referências a parada/romaneio no mesmo alcance.

### ops.attempt_volume

Escopo T/B/C. Campos `attemptId:@ops.delivery_attempt, volumeId:@ops.volume, movementId?:@ops.movement, reversesAttemptVolumeId?:id`.

UQ attempt e volume. Compensação única por resultado e volume.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Volume elegível → entregue após sucesso. Tentativa falhou preserva posse. Compensação válida gera tentativa de reversão e restaura custódia conforme M12. Parada encerra quando todos os volumes designados tiverem resultado, inclusive insucesso, ou remanejamento aprovado e identificado.

## Detalhes operacionais

Encerrar SLA da encomenda na última entrega integral. Em retorno integral, perda ou desfecho misto terminal, encerrar com resultado fora do denominador de pontualidade de entrega e classificar o motivo. Na compensação que reabre volume, conservar prazo original, reabrir relógio e refazer projeções. Uma entrega direta é permitida apenas a supervisor autorizado, com portador/depósito e transferência registrada no mesmo comando.
