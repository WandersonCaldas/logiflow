# M15 · Romaneios e fechamento de rota

Congelar lista de carga, imprimir e conciliar retorno operacional.

Pacote PK-08. Navegação Operação › Romaneios.

## Requisitos e aceite

### RF-15-01

Emitir, fechar e imprimir romaneio da rota, com revisões antes da partida.

Regras [RN-15-01](#rn-15-01). Telas [TL-15-01](#tl-15-01), [TL-15-02](#tl-15-02). API [EP-15-01](#ep-15-01), [EP-15-02](#ep-15-02), [EP-15-03](#ep-15-03), [EP-15-04](#ep-15-04), [EP-15-05](#ep-15-05), [EP-15-06](#ep-15-06), [EP-15-07](#ep-15-07).

<a id="te-15-01"></a>**TE-15-01 · ponta a ponta** — PDF mostra sequência, volumes e totais. Reabrir antes de liberar invalida a revisão anterior. Após a liberação, reabertura ordinária é recusada.

### RF-15-02

Encerrar romaneio com resultados e devolução física de remanescentes.

Regras [RN-15-02](#rn-15-02), [RN-15-03](#rn-15-03). Telas [TL-15-02](#tl-15-02). API [EP-15-08](#ep-15-08).

<a id="te-15-02"></a>**TE-15-02 · integração com PostgreSQL/MinIO quando aplicável** — Fechamento com um volume ainda em posse do entregador retorna conflito. Após entrega comprovada ou retorno ao depósito para todos, rota encerra e libera reserva.

## Regras de negócio

### RN-15-01

Um romaneio ativo por rota publicada. Número por filial/ano, revisão imutável fechada, snapshot de recursos e paradas, sem valores financeiros. Reabrir exige motivo, invalida expedições abertas e preserva versão anterior.

### RN-15-02

Romaneio fechado é autorizador da conferência. M13 o ativa na saída. Encerramento exige cada parada com desfecho e cada volume entregue, devolvido, perdido com aprovação ou recebido de volta em depósito.

### RN-15-03

Carga remanescente volta ao depósito com leitura e vínculo ao romaneio. Reentrega abre novo plano após conciliação. O encerramento libera reservas, fixa totais e emite evento para relatórios e comissão.

## Telas

### TL-15-01

**Romaneios** · `/admin/operacao/romaneios`

Tabela número, revisão, rota, veículo, entregador, quantidades e estado. Filtro filial, dia, status. Seleção para imprimir PDFs do lote.

Carregamento e acesso [EP-15-01](#ep-15-01). Ações vinculadas [EP-15-03](#ep-15-03), [EP-15-04](#ep-15-04), [EP-15-06](#ep-15-06), [EP-15-07](#ep-15-07).

### TL-15-02

**Ficha de romaneio** · `/admin/operacao/romaneios/:id`

Sequência de paradas, volumes, janela, recursos e totais. Abas Conferência e Retorno. Gerar, fechar, baixar, reabrir ou encerrar conforme estado. Volta para estação de custódia com filtro aplicado.

Carregamento e acesso [EP-15-02](#ep-15-02), [EP-15-05](#ep-15-05). Ações vinculadas [EP-15-03](#ep-15-03), [EP-15-04](#ep-15-04), [EP-15-06](#ep-15-06), [EP-15-07](#ep-15-07), [EP-15-08](#ep-15-08).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-15-01

`GET /api/v1/admin/romaneios` · `romaneios.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, status, from, to`. Resposta `Page<ManifestView>`.

### EP-15-02

`GET /api/v1/admin/romaneios/{id}` · `romaneios.read` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `ManifestDetail`.

### EP-15-03

`POST /api/v1/admin/romaneios` · `romaneios.create` · TA,OS,OP,PL

Entrada `routeId:id`. Resposta `201 ManifestView`.

### EP-15-04

`POST /api/v1/admin/romaneios/{id}/fechar` · `romaneios.close` · TA,OS,OP

Entrada `—`. Resposta `ManifestDetail`.

### EP-15-05

`GET /api/v1/admin/romaneios/{id}/arquivo` · `romaneios.download` · TA,OS,OP,PL,AU

Entrada `revision?:i32`. Resposta `arquivo PDF`.

### EP-15-06

`POST /api/v1/admin/romaneios/{id}/reabrir` · `romaneios.reopen` · TA,OS

Entrada `reason:str`. Resposta `ManifestDetail`.

### EP-15-07

`POST /api/v1/admin/romaneios/impressao` · `romaneios.download-batch` · TA,OS,OP,PL

Entrada `Bulk<acao:imprimir, revision?>`. Resposta `202 JobRef`.

### EP-15-08

`POST /api/v1/admin/romaneios/{id}/encerrar` · `romaneios.finish` · TA,OS,OP

Entrada `occurredAt:ts, notes?:str`. Resposta `ManifestDetail`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.manifest

Escopo T/B. Campos `routeId:@ops.route, number:str, currentRevision:i32, status:ManifestStatus, closedAt?:ts, finishedAt?:ts`.

UQ filial e número; UQ ativo por rota; preservar romaneios históricos.

### ops.manifest_revision

Escopo T/B. Campos `manifestId:@ops.manifest, revision:i32, snapshot:json, fileId?:@io.file_asset, closedAt:ts, supersededAt?:ts, reason?:str`.

UQ romaneio e revisão. Snapshot inclui referências escopadas e conteúdo de impressão.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Rascunho → fechado → em execução → encerrado. Fechado → rascunho via reabertura. Fechado ou rascunho → cancelado pela despublicação em M14.

## Detalhes operacionais

PDF é renderizado após fechamento com objeto privado; enquanto não disponível, estado pendente. Romaneio de rota só com coletas gera expedição de carga inicial zero validada, inicia rota e prevê depósito de retorno. O procedimento de retorno recebe todos os volumes recolhidos no percurso antes de encerrar.
