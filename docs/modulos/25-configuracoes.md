# M25 · Configurações e calendários operacionais

Parametrizar a operação com vigência, limites e histórico.

Pacote PK-03. Navegação Administração › Configurações.

## Requisitos e aceite

### RF-25-01

Manter calendário e feriados locais, motivos de ocorrência e regras da empresa.

Regras [RN-25-01](#rn-25-01), [RN-25-02](#rn-25-02), [RN-25-03](#rn-25-03). Telas [TL-25-01](#tl-25-01), [TL-25-02](#tl-25-02), [TL-25-03](#tl-25-03). API [EP-25-01](#ep-25-01), [EP-25-02](#ep-25-02), [EP-25-03](#ep-25-03), [EP-25-04](#ep-25-04), [EP-25-05](#ep-25-05), [EP-25-06](#ep-25-06), [EP-25-07](#ep-25-07), [EP-25-08](#ep-25-08).

<a id="te-25-01"></a>**TE-25-01 · ponta a ponta** — Alterar horário cria versão e afeta novas operações. Encomendas aceitas guardam calendário antigo. Motivo inativo deixa de ser selecionável preservando ocorrências anteriores.

## Regras de negócio

### RN-25-01

Calendário versiona dias úteis, janelas locais sem sobreposição e feriados por data. Filial referencia versão. Períodos que atravessam meia-noite devem ser decompostos em dois. Configuração exige pelo menos uma janela útil na semana quando vinculada a SLA útil.

### RN-25-02

Motivo tem tipo, severidade, exigência de evidência, visibilidade e bloqueio específico, por código estável. Mudança aplica a novas ocorrências e preserva snapshot nas antigas. Configuração não concede capacidades.

### RN-25-03

Parâmetros incluem cobertura excepcional, prazos de reentrega, retroatividade operacional, limites de tentativas adicionais, condição de cobrança, limites de lote e roteirização estimada. Limites da fundação são tetos. Todas as alterações têm motivo, vigência e diff auditado.

## Telas

### TL-25-01

**Políticas da empresa** · `/admin/configuracoes`

Abas Operação, Financeiro e Roteirização. Mostrar política vigente, data e mudanças; editor valida limites e exige motivo. Segredos e credenciais pertencem à implantação.

Carregamento e acesso [EP-25-01](#ep-25-01). Ações vinculadas [EP-25-02](#ep-25-02), [EP-25-05](#ep-25-05), [EP-25-08](#ep-25-08).

### TL-25-02

**Calendários e feriados** · `/admin/configuracoes/calendarios`

Tabela nome, versão, filial e vigência. Editor semanal com intervalos, datas de feriado e prévia de dias úteis.

Carregamento e acesso [EP-25-03](#ep-25-03), [EP-25-04](#ep-25-04). Ações vinculadas [EP-25-02](#ep-25-02), [EP-25-05](#ep-25-05), [EP-25-08](#ep-25-08).

### TL-25-03

**Motivos e ocorrências** · `/admin/configuracoes/motivos`

Tabela código, tipo, severidade, visibilidade e status. Editor de exigência de anexo e bloqueio. Confirmar alteração/inativação.

Carregamento e acesso [EP-25-06](#ep-25-06), [EP-25-07](#ep-25-07). Ações vinculadas [EP-25-02](#ep-25-02), [EP-25-05](#ep-25-05), [EP-25-08](#ep-25-08).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-25-01

`GET /api/v1/admin/configuracoes/operacao` · `configuracoes.read` · TA,OS,AU

Entrada `—`. Resposta `SettingsVersion`.

### EP-25-02

`POST /api/v1/admin/configuracoes/operacao/versoes` · `configuracoes.manage` · TA

Entrada `settings:SettingsInput, effectiveAt:ts, reason:str`. Resposta `201 SettingsVersion`.

### EP-25-03

`GET /api/v1/admin/calendarios` · `configuracoes.read-calendar` · TA,OS,AU

Entrada `Q`. Resposta `Page<CalendarView>`.

### EP-25-04

`GET /api/v1/admin/calendarios/{id}` · `configuracoes.read-calendar` · TA,OS,AU

Entrada `—`. Resposta `CalendarView`.

### EP-25-05

`PUT /api/v1/admin/calendarios/{id}` · `configuracoes.manage-calendar` · TA,OS

Entrada `code:str, name:str, weekdays:DayWindows[], holidays:date[], effectiveAt:ts, reason:str`. Resposta `CalendarView`.

### EP-25-06

`GET /api/v1/admin/motivos` · `configuracoes.read-reasons` · TA,OS,OP,AU

Entrada `Q; category, active`. Resposta `Page<ReasonView>`.

### EP-25-07

`GET /api/v1/admin/motivos/{id}` · `configuracoes.read-reasons` · TA,OS,OP,AU

Entrada `—`. Resposta `ReasonView`.

### EP-25-08

`PUT /api/v1/admin/motivos/{id}` · `configuracoes.manage-reasons` · TA,OS

Entrada `code:str, category:delivery/pickup/return/sla/custody, severity:i32, label:str, publicLabel?:str, requiresEvidence:bool, blocksProgress:bool, active:bool, reason:str`. Resposta `ReasonView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### cfg.settings_version

Escopo T. Campos `version:i32, settings:SettingsInput, effectiveAt:ts, createdBy?:@iam.membership, reason:str`.

UQ tenant, versão e effectiveAt. Configuração de bootstrap tem ator de serviço.

### cfg.calendar

Escopo T. Campos `code:str, name:str, version:i32, weekdays:DayWindows[], holidays:date[], effectiveAt:ts, reason:str`.

UQ tenant, código, versão e vigência.

### cfg.reason

Escopo T. Campos `code:str, version:i32, category:str, severity:i32, label:str, publicLabel?:str, requiresEvidence:bool, blocksProgress:bool, active:bool`.

UQ tenant, code e versão. Ocorrência persiste código e snapshot resolvido.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Política e calendário previstos → vigentes → substituídos. Motivo ativo/inativo por publicação de versão.
