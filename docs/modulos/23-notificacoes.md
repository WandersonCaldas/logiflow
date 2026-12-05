# M23 · Notificações, tarefas assíncronas e arquivos

Entregar resultados, alertas e anexos por canal autorizado.

Pacote PK-01. Navegação Cabeçalho › Notificações e Processamentos.

## Requisitos e aceite

### RF-23-01

Exibir notificações transacionais, preferências e histórico nos dois portais.

Regras [RN-23-01](#rn-23-01), [RN-23-02](#rn-23-02). Telas [TL-23-01](#tl-23-01), [TL-23-02](#tl-23-02). API [EP-23-01](#ep-23-01), [EP-23-02](#ep-23-02), [EP-23-03](#ep-23-03), [EP-23-04](#ep-23-04), [EP-23-05](#ep-23-05), [EP-23-06](#ep-23-06).

<a id="te-23-01"></a>**TE-23-01 · ponta a ponta** — Evento publicado cria uma notificação por usuário elegível. Replay não duplica. Desabilitar e-mail mantém o aviso interno obrigatório.

### RF-23-02

Acompanhar jobs e resultados e realizar upload/download escopado de arquivos.

Regras [RN-23-02](#rn-23-02), [RN-23-03](#rn-23-03). Telas [TL-23-03](#tl-23-03), [TL-23-04](#tl-23-04), [TL-23-05](#tl-23-05). API [EP-23-07](#ep-23-07), [EP-23-08](#ep-23-08), [EP-23-09](#ep-23-09), [EP-23-10](#ep-23-10), [EP-23-11](#ep-23-11), [EP-23-12](#ep-23-12), [EP-23-13](#ep-23-13), [EP-23-14](#ep-23-14), [EP-23-15](#ep-23-15).

<a id="te-23-02"></a>**TE-23-02 · integração com PostgreSQL/MinIO quando aplicável** — Arquivo limpo fica disponível só no propósito/escopo correto. Quarentena bloqueia download. Revogar vínculo após gerar job impede baixar o resultado.

### RF-23-03

Salvar preferências próprias de canal em ambos os portais.

Regras [RN-23-01](#rn-23-01). Telas [TL-23-01](#tl-23-01), [TL-23-02](#tl-23-02). API [EP-23-16](#ep-23-16), [EP-23-17](#ep-23-17).

<a id="te-23-03"></a>**TE-23-03 · integração com PostgreSQL/MinIO quando aplicável** — Preferência de membro A não modifica configuração do B. Canal interno obrigatório é preservado.

## Regras de negócio

### RN-23-01

Canal interno é padrão e inclui ocorrência publicada, coleta aceita, eventos de entrega/devolução, risco de SLA, fatura emitida e jobs concluídos. SMTP opcional com opt-in por evento e destinatário permitido. Mensagem externa usa link autenticado sem dados pessoais de terceiros.

### RN-23-02

Outbox transacional, consumo com lease e registro único por evento/canal/destinatário. Retentativas com 1, 5, 15, 60 e 180 min; erro final vai para fila de revisão. Para SMTP com confirmação ambígua, marcar entrega indeterminada e não reenvio automático. Jobs com progresso, falhas por item e TTL conforme finalidade.

### RN-23-03

Uploads usam finalidade, tamanho, assinatura, hash e pipeline de quarentena. Worker só vincula arquivos limpos. Downloads são por streaming autenticado e autorização do recurso dono, sem caminho direto público do MinIO.

## Telas

### TL-23-01

**Notificações administrativas** · `/admin/notificacoes`

Lista data, assunto, recurso, leitura e filtro de não lidas. Marcar uma ou todas, abrir contexto autorizado e definir preferências.

Carregamento e acesso [EP-23-01](#ep-23-01), [EP-23-03](#ep-23-03). Ações vinculadas [EP-23-02](#ep-23-02), [EP-23-16](#ep-23-16).

### TL-23-02

**Notificações do cliente** · `/cliente/notificacoes`

Lista alertas publicados do próprio contexto. Filtro não lidas, abrir recurso e preferências.

Carregamento e acesso [EP-23-04](#ep-23-04), [EP-23-06](#ep-23-06). Ações vinculadas [EP-23-05](#ep-23-05), [EP-23-17](#ep-23-17).

### TL-23-03

**Processamentos administrativos** · `/admin/processamentos`

Tabela tipo, progresso, situação, data e resultado. Abrir painel com itens e erros, baixar se permitido. Links retornam ao módulo de origem.

Carregamento e acesso [EP-23-07](#ep-23-07), [EP-23-08](#ep-23-08), [EP-23-09](#ep-23-09). Ações vinculadas [EP-23-13](#ep-23-13).

### TL-23-04

**Meus processamentos** · `/cliente/processamentos`

Lista status, linhas validadas/processadas, links autorizados e indicação de expiração. Sem erros técnicos internos.

Carregamento e acesso [EP-23-10](#ep-23-10), [EP-23-11](#ep-23-11), [EP-23-12](#ep-23-12). Ações vinculadas conforme comportamento descrito acima.

### TL-23-05

**Componente de anexos** · `—`

Integrado nos formulários de prova, ocorrência, baixa e importação. Exibir tipo, tamanho, porcentagem e quarentena. Permitir remover vínculo antes de salvar ou selecionar novo arquivo.

Carregamento e acesso [EP-23-14](#ep-23-14), [EP-23-15](#ep-23-15). Ações vinculadas [EP-23-13](#ep-23-13).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-23-01

`GET /api/v1/admin/notificacoes` · `notificacoes.read` · TA,OS,OP,PL,FI,AU,PP

Entrada `Q; unread, category`. Resposta `Page<NotificationView>`.

### EP-23-02

`POST /api/v1/admin/notificacoes/ler` · `notificacoes.mark` · TA,OS,OP,PL,FI,AU,PP

Entrada `ids?:id[], all?:bool`. Resposta `204`.

### EP-23-03

`GET /api/v1/admin/notificacoes/preferencias` · `notificacoes.preferences` · TA,OS,OP,PL,FI,AU,PP

Entrada `—`. Resposta `PreferencesView`.

### EP-23-04

`GET /api/v1/cliente/notificacoes` · `notificacoes.read-client` · CA,CO,CF,CL

Entrada `Q; unread, category`. Resposta `Page<NotificationView>`.

### EP-23-05

`POST /api/v1/cliente/notificacoes/ler` · `notificacoes.mark-client` · CA,CO,CF,CL

Entrada `ids?:id[], all?:bool`. Resposta `204`.

### EP-23-06

`GET /api/v1/cliente/notificacoes/preferencias` · `notificacoes.preferences-client` · CA,CO,CF,CL

Entrada `—`. Resposta `PreferencesView`.

### EP-23-07

`GET /api/v1/admin/processamentos` · `notificacoes.read-jobs` · TA,OS,OP,PL,FI,AU,PP

Entrada `Q; kind, status`. Resposta `Page<JobView>`.

### EP-23-08

`GET /api/v1/admin/processamentos/{id}` · `notificacoes.read-jobs` · TA,OS,OP,PL,FI,AU,PP

Entrada `Q para itens`. Resposta `JobDetail`.

### EP-23-09

`GET /api/v1/admin/processamentos/{id}/resultado` · `notificacoes.download-jobs` · TA,OS,OP,PL,FI,AU,PP

Entrada `—`. Resposta `arquivo`.

### EP-23-10

`GET /api/v1/cliente/processamentos` · `notificacoes.read-client-jobs` · CA,CO,CF,CL

Entrada `Q; kind, status`. Resposta `Page<ClientJobView>`.

### EP-23-11

`GET /api/v1/cliente/processamentos/{id}` · `notificacoes.read-client-jobs` · CA,CO,CF,CL

Entrada `Q para itens`. Resposta `ClientJobDetail`.

### EP-23-12

`GET /api/v1/cliente/processamentos/{id}/resultado` · `notificacoes.download-client-jobs` · CA,CO,CF,CL

Entrada `—`. Resposta `arquivo`.

### EP-23-13

`POST /api/v1/admin/arquivos` · `notificacoes.upload` · TA,OS,OP,FI,PP

Entrada `multipart file, purpose:str, branchId?:id, clientId?:id, ownerType?:str, ownerId?:id`. Resposta `202 FileView`.

### EP-23-14

`GET /api/v1/admin/arquivos/{id}` · `notificacoes.read-file` · TA,OS,OP,FI,AU,PP

Entrada `—`. Resposta `FileView`.

### EP-23-15

`GET /api/v1/admin/arquivos/{id}/conteudo` · `notificacoes.read-file` · TA,OS,OP,FI,AU,PP

Entrada `—`. Resposta `arquivo`.

### EP-23-16

`PUT /api/v1/admin/notificacoes/preferencias` · `notificacoes.preferences` · TA,OS,OP,PL,FI,AU,PP

Entrada `emailEvents:str[]`. Resposta `PreferencesView`.

### EP-23-17

`PUT /api/v1/cliente/notificacoes/preferencias` · `notificacoes.preferences-client` · CA,CO,CF,CL

Entrada `emailEvents:str[]`. Resposta `PreferencesView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### io.file_asset

Escopo T/B?/C?. Campos `uploaderId:@iam.membership, purpose:str, ownerType?:str, ownerId?:id, objectKey:str, sha256:digest, sizeBytes:i64, mime:str, safeName:str, state:FileStatus, expiresAt?:ts`.

UQ objectKey. Arquivos vinculados usam FKs escopadas nas relações de finalidade.

### sys.outbox

Escopo T/B?/C?. Campos `eventType:str, aggregateType:str, aggregateId:id, payload:json, occurredAt:ts, state:str, retries:i32, availableAt:ts, leaseUntil?:ts`.

Eventos com snapshot mínimo. Indexar estado e data disponível.

### sys.job

Escopo T/B?/C?. Campos `requesterId:@iam.membership, kind:str, scopeSnapshot:json, payload:json, status:JobStatus, progress:i32, total:i32, attempts:i32, leaseUntil?:ts, availableAt:ts, resultFileId?:@io.file_asset, expiresAt?:ts, sourceId?:id`.

Jobs presos recuperam lease; conferir grants novamente no consumo, retomada e download.

### sys.job_item

Escopo T/B?/C?. Campos `jobId:@sys.job, itemKey:str, state:str, result?:json, failedCode?:str`.

UQ job e itemKey. Resultado e efeito transacional no mesmo commit para mutações.

### sys.notification

Escopo T/B?/C?. Campos `memberId:@iam.membership, eventId:id, category:str, title:str, body:str, resourceType?:str, resourceId?:id, deliveredAt:ts, readAt?:ts`.

UQ membro e evento. Destinatário obrigatório para acesso.

### sys.notification_preference

Escopo T/C conforme vínculo. Campos `memberId:@iam.membership, emailEvents:str[]`.

UQ membro. Canal interno transacional não é desativável.

### sys.notification_delivery

Escopo T/B?/C?. Campos `eventId:id, recipientKey:str, channel:internal/smtp, state:str, attemptCount:i32, retryAt?:ts`.

UQ tenant, evento, canal e destinatário. Chave opaca.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Job enfileirado → em execução → concluído/parcial/falhou/cancelado → expirado. Arquivo em quarentena → limpo/rejeitado/expirado → removido. Notificação não lida → lida. Entrega externa pendente → enviada/indeterminada/falha.

## Detalhes operacionais

GET de preferências e PUT de substituição usam o mesmo recurso com ETag. IDs de notificações ou all se excluem. Progresso e paginação por membro; supervisão ampla de jobs só por grant adicional do próprio tenant com autorizações específicas por finalidade, sem acesso automático aos arquivos.

Processamentos concluídos de documentos e otimização trazem resultResourceId do módulo de destino. Um job que a interface cliente conhece apenas pela importação revela o estado e itens aprovados naquela projeção. Links e destinos não são fornecidos pelo usuário e são resolvidos por tipo conhecido.

Propósito de upload no administrativo é proof, incident, custody, privacy ou finance. Importação tem upload dedicado no M08. Id de dono é obrigatório quando a entidade existe e o fluxo deve conferir versão e titularidade em cada vinculação. Antes de criar o dono, upload é temporário e restrito ao autor e contexto. Tipos servidos dependem da finalidade.
