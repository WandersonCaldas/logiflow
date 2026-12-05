# M14 · Roteirização manual e automatizada

Construir rotas factíveis dentro da VPS e permitir controle humano.

Pacote PK-08. Navegação Operação › Planejamento.

## Requisitos e aceite

### RF-14-01

Montar, editar, validar, reservar e publicar plano manual com paradas e recursos.

Regras [RN-14-01](#rn-14-01), [RN-14-02](#rn-14-02). Telas [TL-14-01](#tl-14-01), [TL-14-02](#tl-14-02). API [EP-14-01](#ep-14-01), [EP-14-02](#ep-14-02), [EP-14-03](#ep-14-03), [EP-14-04](#ep-14-04), [EP-14-05](#ep-14-05), [EP-14-06](#ep-14-06), [EP-14-10](#ep-14-10).

<a id="te-14-01"></a>**TE-14-01 · ponta a ponta** — Planejador move parada com teclado, publica rota viável e recebe conflito ao tentar reutilizar recurso na mesma janela. Rota pode ser criada com endereço sem coordenadas e estimativa manual por trecho.

### RF-14-02

Gerar proposta automatizada local, explicar não alocados, editar e aprovar.

Regras [RN-14-02](#rn-14-02), [RN-14-03](#rn-14-03). Telas [TL-14-01](#tl-14-01), [TL-14-02](#tl-14-02), [TL-14-03](#tl-14-03). API [EP-14-07](#ep-14-07), [EP-14-08](#ep-14-08), [EP-14-09](#ep-14-09).

<a id="te-14-02"></a>**TE-14-02 · unitário de domínio** — Com mesmos inputs, política e versão de motor, a ordem e recusas são iguais. Inclui demanda acima de capacidade, coordenada ausente e janela inviável. Aplicação com dados alterados falha com conflito.

## Regras de negócio

### RN-14-01

Plano pertence a filial/data e depósito de início e término. Tipos de parada: coleta, entrega, retorno. Rascunho editável; publicação reserva volumes/coletas e recursos. Mudança publicada pré-saída implica despublicação controlada e regeneração do romaneio. Após saída, remanescentes seguem M15/M16.

### RN-14-02

Capacidade cumulativa varia por parada: entregas saem carregadas, coleta adiciona e retorno descarrega. Verificar kg, m³, quantidade, jornada/pausas, deslocamento, tempo de serviço, janela e precedência. Recurso deve estar ativo e disponível. Sobreposição em publicação bloqueia.

### RN-14-03

Motor determinístico usa coordenadas informadas manualmente ou catálogo local autorizado. Distância geodésica × fator viário configurável e velocidade típica geram estimativa, ambas identificadas na interface. Sem coordenadas, proposta deixa parada não alocada, mas manual permite duração explícita. Nenhum provedor externo obrigatório.

## Telas

### TL-14-01

**Planejamento de rotas** · `/admin/operacao/rotas`

Painel mestre-detalhe: fila de serviços, rotas do dia, recursos livres, carga e conflitos. Filtros filial, data, região, serviço e tipo. Ações criar, propor, publicar e abrir romaneio.

Carregamento e acesso [EP-14-01](#ep-14-01). Ações vinculadas [EP-14-03](#ep-14-03), [EP-14-04](#ep-14-04), [EP-14-05](#ep-14-05), [EP-14-06](#ep-14-06), [EP-14-10](#ep-14-10), [EP-14-07](#ep-14-07), [EP-14-09](#ep-14-09).

### TL-14-02

**Editor de rota** · `/admin/operacao/rotas/:id`

Cabeçalho depósito, data, entregador, veículo e jornada. Lista de paradas com ordem, janela, peso, estimativa e duração. Botões mover/subir/descer, validar, publicar despublicar e arquivar com confirmação. /nova usa formulário vazio.

Carregamento e acesso [EP-14-02](#ep-14-02), [EP-14-04](#ep-14-04). Ações vinculadas [EP-14-03](#ep-14-03), [EP-14-05](#ep-14-05), [EP-14-06](#ep-14-06), [EP-14-10](#ep-14-10), [EP-14-07](#ep-14-07), [EP-14-09](#ep-14-09).

### TL-14-03

**Resultado da roteirização automática** · `/admin/operacao/roteirizacao/:id`

Resultado com rotas propostas, carga, tempo, itens não alocados e causas. Alternativa textual ao mapa opcional local. Selecionar rotas, revisar e aplicar como rascunho.

Carregamento e acesso [EP-14-08](#ep-14-08). Ações vinculadas [EP-14-07](#ep-14-07), [EP-14-09](#ep-14-09).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-14-01

`GET /api/v1/admin/rotas` · `roteirizacao.read` · TA,OS,OP,PL,AU

Entrada `Q; branchId, date, status, courierId`. Resposta `Page<RouteView>`.

### EP-14-02

`GET /api/v1/admin/rotas/{id}` · `roteirizacao.read` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `RouteDetail`.

### EP-14-03

`PUT /api/v1/admin/rotas/{id}` · `roteirizacao.edit` · TA,OS,PL

Entrada `branchId:id, startDepotId:id, endDepotId:id, courierId:id, vehicleId:id, window:Window, breaks:Window[], returnTravelMinutes?:i32, stops:StopInput[]`. Resposta `RouteDetail`.

### EP-14-04

`POST /api/v1/admin/rotas/{id}/validar` · `roteirizacao.validate` · TA,OS,PL

Entrada `—`. Resposta `RouteValidation`.

### EP-14-05

`POST /api/v1/admin/rotas/{id}/publicar` · `roteirizacao.publish` · TA,OS,PL

Entrada `—`. Resposta `RouteDetail`.

### EP-14-06

`POST /api/v1/admin/rotas/{id}/despublicar` · `roteirizacao.unpublish` · TA,OS,PL

Entrada `reason:str`. Resposta `RouteDetail`.

### EP-14-07

`POST /api/v1/admin/roteirizacoes` · `roteirizacao.optimize` · TA,OS,PL

Entrada `branchId:id, date:date, candidateStops:StopInput[], resources:ResourceInput[]`. Resposta `202 JobRef`.

### EP-14-08

`GET /api/v1/admin/roteirizacoes/{id}` · `roteirizacao.read-proposals` · TA,OS,PL,AU

Entrada `—`. Resposta `OptimizationView`.

### EP-14-09

`POST /api/v1/admin/roteirizacoes/{id}/aplicar` · `roteirizacao.edit` · TA,OS,PL

Entrada `proposalRouteIds:id[]`. Resposta `201 RouteView[]`.

### EP-14-10

`POST /api/v1/admin/rotas/{id}/arquivar` · `roteirizacao.unpublish` · TA,OS,PL

Entrada `reason:str`. Resposta `RouteDetail`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.route

Escopo T/B. Campos `branchId:@org.branch, startDepotId:@org.depot, endDepotId:@org.depot, courierId:@org.courier, vehicleId:@org.vehicle, window:Window, breaks:Window[], status:RouteStatus, returnTravelMinutes:i32, publishedAt?:ts, engineVersion?:str`.

Publicação cria reserva de intervalo que exclui sobreposição por recurso.

### ops.stop

Escopo T/B com itens C. Campos `routeId:@ops.route, ordinal:i32, kind:pickup/delivery/return, targetId:id, volumeIds:id[], window:Window, kmEstimate?:dec3, travelMinutes:i32, serviceMinutes:i32, eta:ts, status:planned/executed/failed`.

UQ rota e ordinal. targetId materializado com FK composta conforme kind. Vínculos de volumes em relação por cliente.

### ops.route_reservation

Escopo T/B, C para volume/coleta. Campos `routeId?:@ops.route, pickupId?:@ops.pickup, resourceKind:courier/vehicle/volume/pickup, resourceId:id, reservationRange:Window, active:bool`.

Exclusion constraint por tenant e recurso para intervalos de frota e UQ parcial para volume/coleta ativa. Referências materializadas e exatamente um originador rota/coleta.

### ops.optimization

Escopo T/B. Campos `branchId:@org.branch, requestedAt:ts, input:json, policyVersion:str, engineVersion:str, state:JobStatus, proposal?:json`.

Snapshot de entrada versionado. Propostas não bloqueiam recursos até publicação.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Rascunho → publicada → em rota → concluída. Publicada → rascunho via despublicação sob guardas M15. Cancelar rascunho por rotina de arquivamento administrativo autorizada, preservando versão.

## Detalhes operacionais

Ordenar demanda por final de janela, SLA e ID. Para cada parada testar posições em cada rota corrente e escolher menor aumento de minutos factível, desempate por ID de recurso e posição. Permitir até duas passagens determinísticas de troca de vizinhos se melhora sem violar restrição. Motivos: SEM_COORDENADA, SEM_RECURSO, CAPACIDADE, JANELA, PRECEDENCIA e LIMITE_PROCESSAMENTO. Limite inicial 300 paradas e 30 recursos por job, 60 s para prévia no perfil de referência RNF-08. Atraso por estimativa é explícito, jamais substitui janela real.

Para retirada prioritária de um volume ou parada após partida, registrar insucesso/caso operacional e retornar fisicamente a carga antes de reprogramar. Arquivar só rascunho sem reserva. Essa operação leva ao estado cancelada.

Para um trecho de duração manual, exigir minutos para cada deslocamento, incluindo saída e volta ao depósito quando não estimáveis. Espera por janela ocupa a jornada; pausas não podem coincidir com serviço nem deslocamento. Retorno de rota respeita depósito destino, salvo desvio autorizado registrado via ocorrência antes de fechar o romaneio.
