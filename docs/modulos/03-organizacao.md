# M03 · Empresas, filiais e depósitos

Provisionar tenants isolados e configurar pontos operacionais.

Pacote PK-01. Navegação Administração › Estrutura.

## Requisitos e aceite

### RF-03-01

Provisionar tenant e primeiro administrador por rotina restrita. Consultar dados da empresa logada.

Regras [RN-03-01](#rn-03-01). Telas [TL-03-01](#tl-03-01). API [EP-03-01](#ep-03-01).

<a id="te-03-01"></a>**TE-03-01 · integração com PostgreSQL/MinIO quando aplicável** — Dois tenants com a mesma sigla local de filial coexistem. Provisionamento parcialmente falho é revertido e repetição com mesma chave devolve o mesmo tenant.

### RF-03-02

Cadastrar, editar e inativar filiais e depósitos com validação de capacidade operacional.

Regras [RN-03-02](#rn-03-02), [RN-03-03](#rn-03-03). Telas [TL-03-02](#tl-03-02), [TL-03-03](#tl-03-03). API [EP-03-02](#ep-03-02), [EP-03-03](#ep-03-03), [EP-03-04](#ep-03-04), [EP-03-05](#ep-03-05), [EP-03-06](#ep-03-06), [EP-03-07](#ep-03-07).

<a id="te-03-02"></a>**TE-03-02 · integração com PostgreSQL/MinIO quando aplicável** — Inativar depósito com volume sob guarda falha e preserva a custódia. Tentativa de editar filial de outro tenant retorna 404.

## Regras de negócio

### RN-03-01

Onboarding por comando de administração executado no container, com segredo de bootstrap em arquivo e convite de uso único. A operação cria empresa ativa, perfis-base, primeira filial, depósito padrão e vínculo pendente em uma transação. Suspensão é rotina restrita e revoga sessões e bloqueia jobs de escrita.

### RN-03-02

Filial tem código único no tenant, município, fuso IANA e calendário. Depósito pertence a uma filial, tem área de triagem e código único na filial. Só filiais e depósitos ativos podem receber novas operações.

### RN-03-03

Inativação com carga, rota aberta, transferência ou coleta pendente retorna DEPENDENCIA_ATIVA. Manter dados históricos consultáveis. Transferência de depósito entre filiais é proibida após uso.

## Telas

### TL-03-01

**Minha empresa** · `/admin/estrutura/empresa`

Exibir razão, nome, identificador, status e idioma. Configuração operacional fica em M25.

Carregamento e acesso [EP-03-01](#ep-03-01). Ações vinculadas conforme comportamento descrito acima.

### TL-03-02

**Filiais** · `/admin/estrutura/filiais`

Tabela código, nome, cidade, fuso e estado. Filtros por UF/ativo. Formulário de código, nome, fuso, endereço e calendário. Confirmar inativação.

Carregamento e acesso [EP-03-02](#ep-03-02), [EP-03-03](#ep-03-03). Ações vinculadas [EP-03-04](#ep-03-04), [EP-03-07](#ep-03-07).

### TL-03-03

**Depósitos** · `/admin/estrutura/depositos`

Tabela código, filial, nome e estado. Filtrar filial/ativo. Formulário com endereço e área de triagem. Exibir dependências ao falhar inativação.

Carregamento e acesso [EP-03-05](#ep-03-05), [EP-03-06](#ep-03-06). Ações vinculadas [EP-03-04](#ep-03-04), [EP-03-07](#ep-03-07).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-03-01

`GET /api/v1/admin/empresa` · `organizacao.read` · TA,OS,AU

Entrada `—`. Resposta `TenantView`.

### EP-03-02

`GET /api/v1/admin/filiais` · `organizacao.read-branches` · TA,OS,OP,PL,FI,AU

Entrada `Q; uf, active`. Resposta `Page<BranchView>`.

### EP-03-03

`GET /api/v1/admin/filiais/{id}` · `organizacao.read-branches` · TA,OS,OP,PL,FI,AU

Entrada `—`. Resposta `BranchView`.

### EP-03-04

`PUT /api/v1/admin/filiais/{id}` · `organizacao.manage-branches` · TA

Entrada `code:str, name:str, timezone:iana, address:Address, calendarId:id, active:bool; reason?:str`. Resposta `BranchView`.

### EP-03-05

`GET /api/v1/admin/depositos` · `organizacao.read-depots` · TA,OS,OP,PL,FI,AU

Entrada `Q; branchId, active`. Resposta `Page<DepotView>`.

### EP-03-06

`GET /api/v1/admin/depositos/{id}` · `organizacao.read-depots` · TA,OS,OP,PL,FI,AU

Entrada `—`. Resposta `DepotView`.

### EP-03-07

`PUT /api/v1/admin/depositos/{id}` · `organizacao.manage-depots` · TA

Entrada `branchId:id, code:str, name:str, address:Address, sortingLabel:str, active:bool; reason?:str`. Resposta `DepotView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### org.tenant

Escopo registro global restrito. Campos `slug:str, legalName:str, displayName:str, taxId?:docBR, active:bool`.

UQ slug. Leitura administrativa só do tenant ativo resolvido no contexto.

### org.branch

Escopo T/B próprio. Campos `code:str, name:str, timezone:iana, address:Address, calendarId:@cfg.calendar, active:bool`.

UQ tenantId e code.

### org.depot

Escopo T/B. Campos `branchId:@org.branch, code:str, name:str, address:Address, sortingLabel:str, active:bool`.

UQ tenantId, branchId e code.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Tenant ativo ↔ suspenso por rotina restrita. Filial e depósito ativos ↔ inativos mediante validação.

## Detalhes operacionais

Provisionamento de tenant usa defaults de M25 no mesmo PK-01. Ao executar novamente, resolve o slug sob lock, valida o hash do pedido idempotente e devolve somente a referência do tenant e do vínculo, sem reexibir convite consumido. Ativação de administrador ocorre ao aceitar o convite. Suspender não elimina dados.
