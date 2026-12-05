# M18 · Comprovantes e evidências

Registrar evidência protegida, publicável e verificável.

Pacote PK-09. Navegação Operação › Comprovantes ou Comprovantes.

## Requisitos e aceite

### RF-18-01

Criar e validar comprovante de entrega ou devolução com conferência de evidências.

Regras [RN-18-01](#rn-18-01), [RN-18-02](#rn-18-02). Telas [TL-18-01](#tl-18-01), [TL-18-02](#tl-18-02). API [EP-18-01](#ep-18-01), [EP-18-02](#ep-18-02), [EP-18-03](#ep-18-03), [EP-18-04](#ep-18-04), [EP-18-05](#ep-18-05), [EP-18-10](#ep-18-10).

<a id="te-18-01"></a>**TE-18-01 · integração com PostgreSQL/MinIO quando aplicável** — Anexo ainda em quarentena não serve como prova. Validar formulário com nome e método exigidos disponibiliza evidência ao comando de entrega, mas não altera a posse.

### RF-18-02

Consultar, publicar e imprimir comprovantes controlados nos portais.

Regras [RN-18-02](#rn-18-02), [RN-18-03](#rn-18-03). Telas [TL-18-02](#tl-18-02), [TL-18-03](#tl-18-03). API [EP-18-06](#ep-18-06), [EP-18-07](#ep-18-07), [EP-18-08](#ep-18-08), [EP-18-09](#ep-18-09).

<a id="te-18-02"></a>**TE-18-02 · ponta a ponta** — Cliente autorizado imprime PDF após publicação. Outro cliente e comprovante invalidado respondem 404. PDF do cliente omite observações internas e identificadores de objetos.

## Regras de negócio

### RN-18-01

Evidência pode ser captura manual de recebedor e relação, imagem, assinatura digitalizada ou documento PDF, conforme serviço. Assinatura capturada é evidência operacional. Documento de identidade completo fica ausente por padrão. Hash e timestamp do arquivo são registrados.

### RN-18-02

Comprovante precisa de tipos obrigatórios do serviço e arquivos limpos. Validação antecede vínculo atômico a tentativa/comando de devolução. Prova vinculada é imutável. Substituir por nova versão e invalidar anterior com motivo ou em compensação.

### RN-18-03

Publicação exige vínculo a resultado vigente. PDF de cliente aplica projeção de dados e política de privacidade. Acessos e downloads auditados. Remoção por retenção preserva metadados mínimos e marca arquivo indisponível.

## Telas

### TL-18-01

**Comprovantes operacionais** · `/admin/operacao/comprovantes`

Tabela encomenda, tipo, data, método e status. Filtros por cliente, status, período e código.

Carregamento e acesso [EP-18-01](#ep-18-01). Ações vinculadas [EP-18-03](#ep-18-03), [EP-18-04](#ep-18-04), [EP-18-05](#ep-18-05), [EP-18-10](#ep-18-10).

### TL-18-02

**Registro e revisão de comprovante** · `/admin/operacao/comprovantes/:id`

Visualizar recebedor, vínculo, arquivos e status de segurança; /novo abre formulário com dado mínimo e upload. Validar, publicar, baixar, substituir e invalidar se elegível, com motivo.

Carregamento e acesso [EP-18-02](#ep-18-02), [EP-18-07](#ep-18-07). Ações vinculadas [EP-18-03](#ep-18-03), [EP-18-04](#ep-18-04), [EP-18-05](#ep-18-05), [EP-18-10](#ep-18-10), [EP-18-06](#ep-18-06).

### TL-18-03

**Meus comprovantes** · `/cliente/comprovantes`

Lista referência, tipo, data e resultado, com filtros e download. Mesma projeção acessível na ficha de rastreio.

Carregamento e acesso [EP-18-08](#ep-18-08), [EP-18-09](#ep-18-09). Ações vinculadas conforme comportamento descrito acima.

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-18-01

`GET /api/v1/admin/comprovantes` · `comprovantes.read` · TA,OS,OP,AU

Entrada `Q; shipmentId, clientId, status, from, to`. Resposta `Page<ProofView>`.

### EP-18-02

`GET /api/v1/admin/comprovantes/{id}` · `comprovantes.read` · TA,OS,OP,AU

Entrada `—`. Resposta `ProofView`.

### EP-18-03

`POST /api/v1/admin/comprovantes` · `comprovantes.create` · TA,OS,OP

Entrada `shipmentId:id, kind:delivery/return, receiverName:str, relation:str, method:manual/photo/signature/document, fileIds:id[], occurredAt:ts, internalNotes?:str`. Resposta `201 ProofView`.

### EP-18-04

`POST /api/v1/admin/comprovantes/{id}/validar` · `comprovantes.validate` · TA,OS,OP

Entrada `—`. Resposta `ProofView`.

### EP-18-05

`POST /api/v1/admin/comprovantes/{id}/invalidar` · `comprovantes.invalidate` · TA,OS

Entrada `reason:str`. Resposta `ProofView`.

### EP-18-06

`POST /api/v1/admin/comprovantes/{id}/publicar` · `comprovantes.publish` · TA,OS,OP

Entrada `—`. Resposta `ProofView`.

### EP-18-07

`GET /api/v1/admin/comprovantes/{id}/arquivo` · `comprovantes.download` · TA,OS,OP,AU

Entrada `—`. Resposta `arquivo PDF`.

### EP-18-08

`GET /api/v1/cliente/comprovantes` · `comprovantes.read-client` · CA,CO,CL

Entrada `Q; shipmentId, kind, from, to`. Resposta `Page<ClientProofView>`.

### EP-18-09

`GET /api/v1/cliente/comprovantes/{id}/arquivo` · `comprovantes.download-client` · CA,CO,CL

Entrada `—`. Resposta `arquivo PDF`.

### EP-18-10

`POST /api/v1/admin/comprovantes/{id}/substituir` · `comprovantes.invalidate` · TA,OS

Entrada `newProofId:id, reason:str`. Resposta `ProofView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### ops.proof

Escopo T/B/C. Campos `shipmentId:@ops.shipment, kind:delivery/return, revision:i32, receiverName:str, relation:str, method:str, occurredAt:ts, internalNotes?:str, status:ProofStatus, publishedAt?:ts, invalidationReason?:str`.

Prova ativa deve corresponder ao tipo e cliente do evento ligado. Versionar novo comprovante sem sobrescrever.

### ops.proof_file

Escopo T/B/C. Campos `proofId:@ops.proof, fileId:@io.file_asset, attachmentKind:str`.

UQ prova e arquivo. Validar propriedade e finalidade antes de vincular.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Rascunho → validado → vinculado → publicado. Rascunho/validado → invalidado se não vinculado. Vinculado/publicado → invalidado por compensação ou substituição coordenada e auditada.

## Detalhes operacionais

Prova vinculada a resultado vigente só pode ser invalidada pela compensação do resultado ou substituição coordenada, na mesma transação. Substituição cria nova prova validada, ativa o vínculo e invalida a anterior com motivo, retendo hash e revisão. Sem prova válida, o desfecho não fica publicado como comprovado.

Em substituição de prova publicada, retirar a versão anterior na mesma transação e manter a substituta em vinculada até nova publicação. No servidor, o desfecho referencia a revisão ativa conservando o vínculo original na trilha.
