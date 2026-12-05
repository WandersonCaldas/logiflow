# M11 · Minutas, etiquetas e impressão operacional

Identificar encomendas e volumes com documentos internos imprimíveis.

Pacote PK-04. Navegação Operação › Documentos.

## Requisitos e aceite

### RF-11-01

Emitir, visualizar e reimprimir minuta operacional versionada, individual ou em lote.

Regras [RN-11-01](#rn-11-01), [RN-11-03](#rn-11-03). Telas [TL-11-01](#tl-11-01), [TL-11-02](#tl-11-02). API [EP-11-01](#ep-11-01), [EP-11-02](#ep-11-02), [EP-11-03](#ep-11-03), [EP-11-04](#ep-11-04).

<a id="te-11-01"></a>**TE-11-01 · integração com PostgreSQL/MinIO quando aplicável** — Minuta A4 representa os volumes aceitos, versão e número. Reimprimir mantém número e conteúdo. Gerar revisão preserva anterior e identifica a via substituída.

### RF-11-02

Gerar etiqueta por volume com Code 128 e QR Code e permitir localizar volume via leitura.

Regras [RN-11-02](#rn-11-02), [RN-11-03](#rn-11-03). Telas [TL-11-01](#tl-11-01), [TL-11-03](#tl-11-03), [TL-11-02](#tl-11-02). API [EP-11-01](#ep-11-01), [EP-11-02](#ep-11-02), [EP-11-03](#ep-11-03), [EP-11-04](#ep-11-04), [EP-11-05](#ep-11-05).

<a id="te-11-02"></a>**TE-11-02 · ponta a ponta** — Leitor de teclado e leitor de QR retornam mesmo volume autorizado. PDF 100×150 mm e A4 são verificáveis. Etiqueta de outro tenant retorna 404.

## Regras de negócio

### RN-11-01

Minuta é documento operacional sem valor fiscal, com identificador sequencial por filial/ano e revisão, vinculado à encomenda aceita. Contém remetente, destinatário, referência, quantidade, pesos, serviço, janela e orientações de manuseio.

### RN-11-02

Code 128 e QR carregam o mesmo código textual opaco do volume, sem nome, endereço ou link público. Texto humano inclui código, sequência volume/total, filial e resumo de roteamento. Nome e endereço de entrega seguem perfil de impressão e minimização; telefone omitido.

### RN-11-03

Etiqueta só muda apresentação por revisão de documento. O código permanece. Edições de endereço aprovadas exigem revisão se o documento carrega endereço. Cancelamento sem posse invalida documentos ativos e a estação de leitura exibe o status.

## Telas

### TL-11-01

**Documentos da encomenda** · `—`

Aba da ficha M10. Mostrar número/revisão, data, autor e status. Emitir, baixar e reimprimir PDF autorizado; seleção de volumes para etiquetas.

Carregamento e acesso [EP-11-01](#ep-11-01), [EP-11-03](#ep-11-03). Ações vinculadas [EP-11-02](#ep-11-02), [EP-11-04](#ep-11-04).

### TL-11-02

**Fila de impressão** · `/admin/operacao/impressao`

Exibir job, tipo, quantidade, lotes falhos e link PDF. Seleção PDF A4 ou 100×150 mm. Vínculo com seleção de encomendas M10 e com downloads M15/M18.

Carregamento e acesso [EP-11-01](#ep-11-01), [EP-11-03](#ep-11-03). Ações vinculadas [EP-11-02](#ep-11-02), [EP-11-04](#ep-11-04).

### TL-11-03

**Leitura de etiqueta** · `/admin/operacao/leitura`

Campo em foco, compatível com teclado scanner. Enter consulta, mantém foco e anuncia resultado. Mostrar código, custódia e estado. A leitura isolada não movimenta carga.

Carregamento e acesso [EP-11-05](#ep-11-05). Ações vinculadas [EP-11-02](#ep-11-02), [EP-11-04](#ep-11-04).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-11-01

`GET /api/v1/admin/documentos` · `minutas-etiquetas.read` · TA,OS,OP,AU

Entrada `Q; shipmentId, kind, status`. Resposta `Page<DocumentView>`.

### EP-11-02

`POST /api/v1/admin/encomendas/{id}/documentos` · `minutas-etiquetas.issue` · TA,OS,OP

Entrada `kind:waybill/label, format:a4/label100x150, volumeIds?:id[], reason?:str`. Resposta `202 JobRef`.

### EP-11-03

`GET /api/v1/admin/documentos/{id}/arquivo` · `minutas-etiquetas.download` · TA,OS,OP,AU

Entrada `—`. Resposta `arquivo PDF`.

### EP-11-04

`POST /api/v1/admin/documentos/lotes` · `minutas-etiquetas.batch` · TA,OS,OP

Entrada `Bulk<acao:emitir, kind, format, volumeIds?>`. Resposta `202 JobRef`.

### EP-11-05

`GET /api/v1/admin/volumes/por-codigo/{code}` · `minutas-etiquetas.scan` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `VolumeView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### io.operational_document

Escopo T/B/C. Campos `shipmentId:@ops.shipment, fileId?:@io.file_asset, volumeId?:@ops.volume, kind:waybill/label, format:a4/label100x150, number:str, revision:i32, status:pending/active/superseded/canceled/failed, templateVersion:str, reason?:str`.

UQ documento lógico, formato e revisão; somente uma revisão ativa por formato. PDF imutável com hash.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Pendente → ativo/falhou. Ativo → substituído ou cancelado. Falha → novo job da mesma intenção idempotente.

## Detalhes operacionais

Minuta e documentos de impressão usam fontes incorporadas, data/hora local, área segura de impressão de 3 mm, código com zona silenciosa e escala real. PDF histórico recebe sinalização de estado na tela sem alterar o binário. Registrar geração e download na trilha.
