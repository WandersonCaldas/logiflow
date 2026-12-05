# M24 · Auditoria e solicitações de privacidade

Prover trilha verificável e ferramentas para o controlador.

Pacote PK-12. Navegação Administração › Auditoria e Privacidade.

## Requisitos e aceite

### RF-24-01

Registrar e consultar trilhas críticas com exportação restrita e correlação.

Regras [RN-24-01](#rn-24-01), [RN-24-02](#rn-24-02). Telas [TL-24-01](#tl-24-01). API [EP-24-01](#ep-24-01), [EP-24-02](#ep-24-02), [EP-24-03](#ep-24-03).

<a id="te-24-01"></a>**TE-24-01 · integração com PostgreSQL/MinIO quando aplicável** — Alterar perfil, emitir fatura e baixar comprovante geram trilhas correlacionadas. Papel de runtime não edita entradas. Exportação não inclui segredos nem cruzamento de tenants.

### RF-24-02

Tratar solicitações de titular, legal hold e anonimização controlada.

Regras [RN-24-02](#rn-24-02), [RN-24-03](#rn-24-03). Telas [TL-24-02](#tl-24-02), [TL-24-03](#tl-24-03). API [EP-24-04](#ep-24-04), [EP-24-05](#ep-24-05), [EP-24-06](#ep-24-06), [EP-24-07](#ep-24-07).

<a id="te-24-02"></a>**TE-24-02 · integração com PostgreSQL/MinIO quando aplicável** — Solicitação validada bloqueada por legal hold não apaga dados. Ao autorizar anonimização, retirar contato dos índices e snapshots aplicáveis, manter chaves de integridade e registrar decisão.

## Regras de negócio

### RN-24-01

Auditoria inclui quem, quando, escopo, recurso, ação, resultado, razão e IDs de correlação. Alterações sensíveis guardam diff com campos mascarados. Auditoria é distinta de evento logístico e anexada na transação de mudança relevante.

### RN-24-02

Leitura restrita pelo contexto, por filial quando aplicável, e por capacidades específicas. Exportar trilha é ato auditado. Logs normais não recebem anexos, credenciais ou PII desnecessária.

### RN-24-03

Controlador verifica identidade e base legal fora do cadastro e registra referência do atendimento. Pode deferir acesso, correção, portabilidade, bloqueio ou eliminação conforme política. Legal hold impede descarte. Dupla validação para anonimização irreversível; sob retenção legal, restringir acesso e documentar.

## Telas

### TL-24-01

**Trilha de auditoria** · `/admin/administracao/auditoria`

Tabela horário, tipo, ator pseudonimizado quando necessário, origem, ação, alvo e resultado. Filtrar intervalo, filial, recurso e correlação. Detalhe com diff mascarado e exportação.

Carregamento e acesso [EP-24-01](#ep-24-01), [EP-24-02](#ep-24-02). Ações vinculadas [EP-24-03](#ep-24-03).

### TL-24-02

**Solicitações de titulares** · `/admin/administracao/privacidade`

Tabela protocolo, tipo, prazo registrado, responsável e status. Filtrar período, cliente, pendência e impedimento. Registrar casos recebidos nos canais do controlador.

Carregamento e acesso [EP-24-04](#ep-24-04). Ações vinculadas [EP-24-06](#ep-24-06), [EP-24-07](#ep-24-07).

### TL-24-03

**Tratativa de privacidade** · `/admin/administracao/privacidade/:id`

Mostrar evidência de verificação sem documento cru, escopo, prazo, legal hold, decisões e ações. Distinguir execução, dupla decisão e resposta ao solicitante.

Carregamento e acesso [EP-24-05](#ep-24-05). Ações vinculadas [EP-24-06](#ep-24-06), [EP-24-07](#ep-24-07).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-24-01

`GET /api/v1/admin/auditoria` · `auditoria.read` · TA,AU

Entrada `Q; branchId, actorId, action, entity, from, to, correlationId`. Resposta `Page<AuditView>`.

### EP-24-02

`GET /api/v1/admin/auditoria/{id}` · `auditoria.read` · TA,AU

Entrada `—`. Resposta `AuditView`.

### EP-24-03

`POST /api/v1/admin/auditoria/exportacoes` · `auditoria.export` · TA,AU

Entrada `filters:AuditFilter`. Resposta `202 JobRef`.

### EP-24-04

`GET /api/v1/admin/privacidade/solicitacoes` · `auditoria.read-privacy` · PP

Entrada `Q; clientId, type, status, from, to`. Resposta `Page<PrivacyView>`.

### EP-24-05

`GET /api/v1/admin/privacidade/solicitacoes/{id}` · `auditoria.read-privacy` · PP

Entrada `—`. Resposta `PrivacyDetail`.

### EP-24-06

`POST /api/v1/admin/privacidade/solicitacoes` · `auditoria.create-privacy` · PP

Entrada `type:str, clientId?:id, subjectRef:str, channel:str, dueDate:date, reason:str`. Resposta `201 PrivacyView`.

### EP-24-07

`POST /api/v1/admin/privacidade/solicitacoes/{id}/acoes` · `auditoria.act-privacy` · PP

Entrada `action:verify/hold/release-hold/propose/approve/reject/execute/respond, reason:str, evidenceRef?:str, resolution?:str`. Resposta `PrivacyView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### audit.entry

Escopo T/B?/C?. Campos `actorId?:@iam.membership, serviceActor?:str, resourceType:str, resourceId?:id, action:str, outcome:str, occurredAt:ts, correlationId:str, requestId:str, diff?:json, reason?:str`.

Append-only com grants. Ações sem sessão ficam em trilha restrita de segurança sem dados privados. Índices por tenant, data, ação e recurso.

### audit.privacy_case

Escopo T/C?. Campos `clientId?:@org.client, subjectRef:secret, caseType:str, receivedAt:ts, dueDate:date, status:PrivacyStatus, legalHold:bool, reviewerId?:@iam.membership, approverId?:@iam.membership, protectedNotes?:secret`.

Executar apenas com decisão vigente e sem impedimento. Log sem referência bruta do titular.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Recebida → verificada → em análise → deferida/recusada → executada/respondida → encerrada. Retenção legal é marca independente.
