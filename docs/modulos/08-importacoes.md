# M08 · Importação, validação e lotes

Receber encomendas e coletas em CSV/XLSX nos dois portais com pré-validação e resultado por linha.

Pacote PK-06. Navegação Operação › Importações ou Importar.

## Requisitos e aceite

### RF-08-01

Baixar modelo, enviar arquivo, validar e revisar prévia e erros antes de aplicar.

Regras [RN-08-01](#rn-08-01), [RN-08-02](#rn-08-02). Telas [TL-08-01](#tl-08-01), [TL-08-02](#tl-08-02), [TL-08-03](#tl-08-03), [TL-08-04](#tl-08-04). API [EP-08-01](#ep-08-01), [EP-08-02](#ep-08-02), [EP-08-03](#ep-08-03), [EP-08-04](#ep-08-04), [EP-08-05](#ep-08-05), [EP-08-08](#ep-08-08), [EP-08-09](#ep-08-09), [EP-08-10](#ep-08-10), [EP-08-11](#ep-08-11), [EP-08-12](#ep-08-12).

<a id="te-08-01"></a>**TE-08-01 · ponta a ponta** — Arquivo com uma linha válida, uma inválida e dois volumes do mesmo pedido agrupa corretamente. A prévia indica erros com coluna e linha e cria zero pedidos.

### RF-08-02

Confirmar lote, aplicar linhas válidas e reprocessar falhas transitórias sem duplicar.

Regras [RN-08-02](#rn-08-02), [RN-08-03](#rn-08-03). Telas [TL-08-02](#tl-08-02), [TL-08-04](#tl-08-04). API [EP-08-06](#ep-08-06), [EP-08-13](#ep-08-13), [EP-08-07](#ep-08-07), [EP-08-14](#ep-08-14).

<a id="te-08-02"></a>**TE-08-02 · integração com PostgreSQL/MinIO quando aplicável** — Interromper worker após gravar uma encomenda e antes do próximo grupo. Retomar até concluir produz exatamente uma encomenda por referência e preserva mapa de resultados.

## Regras de negócio

### RN-08-01

CSV UTF-8 com BOM opcional e delimitador ponto e vírgula, RFC de aspas e escape duplo. XLSX primeira planilha Encomendas ou Coletas, sem macros, células mescladas, fórmulas ou links externos. Cabeçalho exato e ordem livre. Receber até 10 MiB, 10 mil linhas e 100 MiB descompactados.

### RN-08-02

Encomenda agrupa linhas pela referência externa dentro do cliente, volumes distintos pelo índice. Divergência em dados comuns invalida o grupo inteiro. Prévia não grava objetos operacionais. Confirmação congela o artefato e revalida cada grupo.

### RN-08-03

Aplicação opcionalmente aceita somente grupos válidos por seleção explícita. Cada grupo é transacional e idempotente. Referência já existente é duplicata, salvo replay do mesmo job/linha. Novos registros ficam como solicitados e seguem aceite do M09/M10.

## Telas

### TL-08-01

**Importações da empresa** · `/admin/operacao/importacoes`

Tabela data, cliente, filial, autor, modelo, estado e válidos/erros. Botões baixar modelo e enviar após selecionar cliente, filial e tipo.

Carregamento e acesso [EP-08-01](#ep-08-01), [EP-08-03](#ep-08-03). Ações vinculadas [EP-08-04](#ep-08-04).

### TL-08-02

**Validação de importação** · `/admin/operacao/importacoes/:id`

Tabela linha, referência, volume, campo, valor seguro e mensagem. Filtros por resultado. Exibir resumo, baixar erros, aplicar válidos ou tudo válido, e retentar falhas transitórias.

Carregamento e acesso [EP-08-02](#ep-08-02), [EP-08-05](#ep-08-05). Ações vinculadas [EP-08-04](#ep-08-04), [EP-08-06](#ep-08-06), [EP-08-07](#ep-08-07).

### TL-08-03

**Importar planilha** · `/cliente/importacoes`

Histórico do cliente e assistente baixar modelo, selecionar arquivo e validar. Filtrar data, status e tipo.

Carregamento e acesso [EP-08-08](#ep-08-08), [EP-08-10](#ep-08-10). Ações vinculadas [EP-08-11](#ep-08-11).

### TL-08-04

**Resultado da planilha** · `/cliente/importacoes/:id`

Prévia e resultado após aplicar. Exibir IDs operacionais vinculados, erros por campo e ações de confirmação e retentativa.

Carregamento e acesso [EP-08-09](#ep-08-09), [EP-08-12](#ep-08-12). Ações vinculadas [EP-08-11](#ep-08-11), [EP-08-13](#ep-08-13), [EP-08-14](#ep-08-14).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-08-01

`GET /api/v1/admin/importacoes` · `importacoes.read` · TA,OS,OP,AU

Entrada `Q; branchId, clientId, kind, status`. Resposta `Page<ImportView>`.

### EP-08-02

`GET /api/v1/admin/importacoes/{id}` · `importacoes.read` · TA,OS,OP,AU

Entrada `Q aplicado às linhas; result`. Resposta `ImportDetail`.

### EP-08-03

`GET /api/v1/admin/importacoes/modelo` · `importacoes.download-model` · TA,OS,OP,AU

Entrada `kind:shipments/pickups, format:csv/xlsx`. Resposta `arquivo`.

### EP-08-04

`POST /api/v1/admin/importacoes` · `importacoes.start` · TA,OS,OP

Entrada `multipart file, kind:shipments/pickups, clientId:id, branchId:id`. Resposta `202 JobRef`.

### EP-08-05

`GET /api/v1/admin/importacoes/{id}/erros` · `importacoes.read` · TA,OS,OP,AU

Entrada `—`. Resposta `arquivo CSV`.

### EP-08-06

`POST /api/v1/admin/importacoes/{id}/confirmar` · `importacoes.apply` · TA,OS,OP

Entrada `mode:all-valid/only-valid`. Resposta `202 JobRef`.

### EP-08-07

`POST /api/v1/admin/importacoes/{id}/retentar` · `importacoes.apply` · TA,OS,OP

Entrada `—`. Resposta `202 JobRef`.

### EP-08-08

`GET /api/v1/cliente/importacoes` · `importacoes.read-client` · CA,CO,CL

Entrada `Q; kind, status`. Resposta `Page<ImportView>`.

### EP-08-09

`GET /api/v1/cliente/importacoes/{id}` · `importacoes.read-client` · CA,CO,CL

Entrada `Q aplicado às linhas; result`. Resposta `ImportDetail`.

### EP-08-10

`GET /api/v1/cliente/importacoes/modelo` · `importacoes.download-client-model` · CA,CO

Entrada `kind:shipments/pickups, format:csv/xlsx`. Resposta `arquivo`.

### EP-08-11

`POST /api/v1/cliente/importacoes` · `importacoes.start-client` · CA,CO

Entrada `multipart file, kind:shipments/pickups`. Resposta `202 JobRef`.

### EP-08-12

`GET /api/v1/cliente/importacoes/{id}/erros` · `importacoes.read-client` · CA,CO,CL

Entrada `—`. Resposta `arquivo CSV`.

### EP-08-13

`POST /api/v1/cliente/importacoes/{id}/confirmar` · `importacoes.apply-client` · CA,CO

Entrada `mode:all-valid/only-valid`. Resposta `202 JobRef`.

### EP-08-14

`POST /api/v1/cliente/importacoes/{id}/retentar` · `importacoes.apply-client` · CA,CO

Entrada `—`. Resposta `202 JobRef`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### io.import_batch

Escopo T/B/C. Campos `branchId:@org.branch, clientId:@org.client, actorId:@iam.membership, fileId:@io.file_asset, kind:shipments/pickups, status:ImportStatus, mode?:str, total:i32, valid:i32, applied:i32, failed:i32, failureCode?:str`.

Indexar por tenant, cliente e criação. Armazenar arquivo e prévia sob a política de retenção.

### io.import_row

Escopo T/B/C herdados materializados. Campos `batchId:@io.import_batch, line:i32, groupKey:str, normalized?:json, errors:FieldError[], result:valid/invalid/applied/skipped/failed, createdId?:id`.

UQ arquivo e número da linha. Deduplicação operacional por grupo e referência.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Recebido → validando → pronto ou inválido/falhou. Pronto → aplicando → concluído, parcial ou falhou. Falhou/parcial → fila em retentativa apenas para falha transitória; erro de dados exige nova importação.

## Detalhes operacionais

Colunas de encomendas: referencia, servico, destinatario, cep, uf, municipio, logradouro, numero, complemento, bairro, email, telefone, janela_inicio, janela_fim, volume_indice, peso_kg, altura_cm, largura_cm, comprimento_cm. Coletas: referencia, servico, remetente, cep, uf, municipio, logradouro, numero, complemento, bairro, email, telefone, janela_inicio, janela_fim, volumes_previstos, observacao. Datas ISO 8601 com offset, CEP/referência como texto, decimais CSV com vírgula ou ponto sem separador de milhar, índices contíguos a partir de 1. Campos opcionais seguem M09/M10. Cabeçalhos versionados por template entregue, com quebra de versão tratada em documentação e erro MODELO_INVALIDO.

Importação do cliente infere filial padrão ativa. Finalizar a aplicação com resultado parcial quando houver grupos rejeitados, inclusive por mudança de configuração entre prévia e confirmação. A desduplicação persiste no domínio; TTL do arquivo não apaga as referências operacionais.

Cabeçalhos de encomenda exigem dados de origem complementares aos do destino: origem_nome, origem_cep, origem_uf, origem_municipio, origem_logradouro, origem_numero, origem_bairro, origem_complemento, origem_email e origem_telefone. Os oito primeiros campos, exceto complemento, formam o endereço conforme Address; e-mail/telefone conforme serviço. Nas coletas, remetente e endereço indicam o ponto de coleta. Campos sem valor opcional permanecem vazios. O template gerado inclui comentário instrutivo no XLSX e guia lateral no portal, sem linha de instrução misturada aos dados CSV.
