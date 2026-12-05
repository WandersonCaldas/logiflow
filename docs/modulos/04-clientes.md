# M04 · Clientes, destinatários e endereços

Representar contratantes e uma agenda isolada por cliente.

Pacote PK-03. Navegação Cadastros › Clientes, Destinatários ou Endereços.

## Requisitos e aceite

### RF-04-01

Manter clientes, suas filiais autorizadas, referência e dados de cobrança.

Regras [RN-04-01](#rn-04-01). Telas [TL-04-01](#tl-04-01). API [EP-04-01](#ep-04-01), [EP-04-02](#ep-04-02), [EP-04-03](#ep-04-03).

<a id="te-04-01"></a>**TE-04-01 · integração com PostgreSQL/MinIO quando aplicável** — Dois clientes podem ter a mesma referência local de destinatário. A inativação impede nova encomenda e preserva histórico.

### RF-04-02

Gerenciar destinatários, contatos e endereços em ambos os portais se autorizado.

Regras [RN-04-02](#rn-04-02), [RN-04-03](#rn-04-03). Telas [TL-04-02](#tl-04-02), [TL-04-03](#tl-04-03). API [EP-04-04](#ep-04-04), [EP-04-05](#ep-04-05), [EP-04-06](#ep-04-06), [EP-04-07](#ep-04-07), [EP-04-08](#ep-04-08), [EP-04-09](#ep-04-09).

<a id="te-04-02"></a>**TE-04-02 · ponta a ponta** — Modificar um endereço após emitir encomenda mantém o snapshot anterior. CEP inválido é rejeitado por campo. Usuário de outro cliente não encontra destinatário em busca nem por ID.

## Regras de negócio

### RN-04-01

Cliente pertence a um tenant e possui condição de cobrança opcional que prevalece sobre a da empresa, habilitação explícita de portal, filiais permitidas, uma filial padrão dentre elas e contato de cobrança. Inativo continua visível para rastreamento e baixa financeira autorizada, veda novos pedidos.

### RN-04-02

Destinatário pertence a um cliente. Nome e endereço são obrigatórios para envio, telefone/e-mail opcionais salvo regra do serviço ativa. Documento do destinatário fica ausente por padrão. Endereço deve permitir preenchimento manual integral.

### RN-04-03

Cadastros mutáveis alimentam snapshots no pedido. CEP tem 8 dígitos, UF é unidade federativa brasileira e município requer nome e, quando disponível no catálogo local, código IBGE coerente com UF. Validação offline não afirma que o número existe. Correção de encomenda segue M17.

## Telas

### TL-04-01

**Clientes** · `/admin/cadastros/clientes`

Tabela código, nome, filial padrão, contato e ativo. Filtrar filial e ativo. Editor com nome, documento opcional, endereço de cobrança, e-mail, filiais, acesso ao portal e status.

Carregamento e acesso [EP-04-01](#ep-04-01), [EP-04-02](#ep-04-02). Ações vinculadas [EP-04-03](#ep-04-03).

### TL-04-02

**Destinatários** · `/admin/cadastros/destinatarios`

Selecionar cliente antes de pesquisar. Lista nome, município, CEP e ativo. Editor inclui contato e endereços com um marcado padrão.

Carregamento e acesso [EP-04-04](#ep-04-04), [EP-04-05](#ep-04-05). Ações vinculadas [EP-04-06](#ep-04-06).

### TL-04-03

**Agenda de destinatários** · `/cliente/destinatarios`

Lista nome, cidade e endereço padrão. Pesquisar nome ou referência. Editor inline para adicionar, inativar e selecionar endereços em solicitações.

Carregamento e acesso [EP-04-07](#ep-04-07), [EP-04-08](#ep-04-08). Ações vinculadas [EP-04-09](#ep-04-09).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-04-01

`GET /api/v1/admin/clientes` · `clientes.read` · TA,OS,OP,FI,AU

Entrada `Q; branchId, active`. Resposta `Page<ClientView>`.

### EP-04-02

`GET /api/v1/admin/clientes/{id}` · `clientes.read` · TA,OS,OP,FI,AU

Entrada `—`. Resposta `ClientView`.

### EP-04-03

`PUT /api/v1/admin/clientes/{id}` · `clientes.manage` · TA,OS

Entrada `code:str, name:str, taxId?:docBR, billingEmail?:email, billingAddress:Address, branchIds:id[], defaultBranchId:id, active:bool, billingTrigger?:accept/completion, portalEnabled:bool, reason?:str`. Resposta `ClientView`.

### EP-04-04

`GET /api/v1/admin/destinatarios` · `clientes.read-recipients` · TA,OS,OP,AU

Entrada `Q; clientId obrigatório, active`. Resposta `Page<RecipientView>`.

### EP-04-05

`GET /api/v1/admin/destinatarios/{id}` · `clientes.read-recipients` · TA,OS,OP,AU

Entrada `—`. Resposta `RecipientView`.

### EP-04-06

`PUT /api/v1/admin/destinatarios/{id}` · `clientes.manage-recipients` · TA,OS,OP

Entrada `clientId:id, name:str, externalRef?:str, phone?:phone, email?:email, addresses:AddressEntry[], defaultAddressId:id, active:bool`. Resposta `RecipientView`.

### EP-04-07

`GET /api/v1/cliente/destinatarios` · `clientes.read-book` · CA,CO,CL

Entrada `Q; active`. Resposta `Page<RecipientView>`.

### EP-04-08

`GET /api/v1/cliente/destinatarios/{id}` · `clientes.read-book` · CA,CO,CL

Entrada `—`. Resposta `RecipientView`.

### EP-04-09

`PUT /api/v1/cliente/destinatarios/{id}` · `clientes.manage-book` · CA,CO

Entrada `name:str, externalRef?:str, phone?:phone, email?:email, addresses:AddressEntry[], defaultAddressId:id, active:bool`. Resposta `RecipientView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### org.client

Escopo T/C próprio, B por vínculo. Campos `code:str, name:str, taxId?:docBR, billingEmail?:email, billingAddress:Address, defaultBranchId:@org.branch, billingTrigger?:accept/completion, portalEnabled:bool, active:bool`.

UQ tenantId e code. Validar filial padrão via vínculo na mesma transação.

### org.client_branch

Escopo T/B/C. Campos `clientId:@org.client, branchId:@org.branch`.

UQ tenantId, clientId e branchId. Retirada de associação preserva histórico e exige tratar operações abertas.

### org.recipient

Escopo T/C. Campos `clientId:@org.client, name:str, externalRef?:str, phone?:phone, email?:email, defaultAddressId:id, active:bool`.

UQ tenant, cliente, referência quando presente. FK de endereço padrão por cliente e destinatário, diferível.

### org.recipient_address

Escopo T/C. Campos `clientId:@org.client, recipientId:@org.recipient, label:str, address:Address, active:bool`.

Desativar endereço em vez de excluir se referenciado.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Cliente e destinatário ativo ↔ inativo. Cadastro de endereço ativo → inativo quando substituído ou desativado.

## Detalhes operacionais

Desabilitar portal ou inativar cliente revoga as sessões cliente e suspende sua escrita, sem revogar leitura histórica pelos papéis administrativos autorizados. Habilitar portal abre o fluxo único de convite inicial de M02.
