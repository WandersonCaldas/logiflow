# M06 · Cobertura, serviços e elegibilidade

Determinar atendimento antes da aceitação e informar o solicitante.

Pacote PK-03. Navegação Cadastros › Cobertura e Serviços.

## Requisitos e aceite

### RF-06-01

Publicar áreas por filial, município e faixas de CEP. Consultar elegibilidade num formulário operacional.

Regras [RN-06-01](#rn-06-01), [RN-06-02](#rn-06-02). Telas [TL-06-01](#tl-06-01), [TL-06-03](#tl-06-03). API [EP-06-01](#ep-06-01), [EP-06-02](#ep-06-02), [EP-06-03](#ep-06-03), [EP-06-04](#ep-06-04), [EP-06-05](#ep-06-05), [EP-06-09](#ep-06-09).

<a id="te-06-01"></a>**TE-06-01 · unitário de domínio** — Com faixa específica e faixa geral, a menor faixa aplicável vence. Empate de publicação retorna conflito. CEP fora da cobertura retorna motivo em ambos os portais.

### RF-06-02

Configurar serviços, capacidades, janelas, extras e política de SLA versionada.

Regras [RN-06-03](#rn-06-03). Telas [TL-06-02](#tl-06-02). API [EP-06-06](#ep-06-06), [EP-06-07](#ep-06-07), [EP-06-08](#ep-06-08), [EP-06-09](#ep-06-09).

<a id="te-06-02"></a>**TE-06-02 · integração com PostgreSQL/MinIO quando aplicável** — Uma versão nova altera ensaio de elegibilidade futuro. Encomenda aceita mantém a política e o serviço capturados anteriormente.

## Regras de negócio

### RN-06-01

Chave de área é filial, município/UF e intervalo CEP inclusivo. Para CEP válido vence o intervalo mais curto dentre os ativos. Empate de escopo e faixa concorrente é rejeitado na gravação. Atendimento só em cliente associado à filial e serviço compatível.

### RN-06-02

Resultado informa área, alternativas e causa estruturada. Supervisor pode aceitar exceção de cobertura após registrar motivo, prazo e tarifa explícitos, se a configuração permitir. Operações seguem restrições legais e físicas.

### RN-06-03

Serviço declara limites por volume e encomenda, formatos de comprovante, exigência de contato, janelas, tentativas máximas e política de SLA. Serviço publicado muda por nova versão efetiva. Desativação impede novas aceitações.

## Telas

### TL-06-01

**Áreas de atendimento** · `/admin/cadastros/areas`

Lista filial, município, faixa inicial/final e status. Editor de faixa com prévia de sobreposição e erros na linha.

Carregamento e acesso [EP-06-01](#ep-06-01), [EP-06-02](#ep-06-02). Ações vinculadas [EP-06-03](#ep-06-03), [EP-06-04](#ep-06-04).

### TL-06-02

**Serviços** · `/admin/cadastros/servicos`

Lista código, versão, tipo, vigência e ativo. Editor em abas Elegibilidade, Restrições, Prazos e Evidências. Exibir versões anteriores.

Carregamento e acesso [EP-06-06](#ep-06-06), [EP-06-07](#ep-06-07). Ações vinculadas [EP-06-08](#ep-06-08).

### TL-06-03

**Consulta de cobertura** · `—`

Seção nas telas de solicitação M09/M10. Informar endereço, serviço, pesos, volumes e janela. Mostrar opções e motivo por campo. Administrador autorizado vê motivo de exceção.

Carregamento e acesso [EP-06-09](#ep-06-09), [EP-06-04](#ep-06-04), [EP-06-05](#ep-06-05). Ações vinculadas [EP-06-03](#ep-06-03).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-06-01

`GET /api/v1/admin/areas` · `servicos.read-areas` · TA,OS,OP,PL,AU

Entrada `Q; branchId, uf, municipality, active`. Resposta `Page<AreaView>`.

### EP-06-02

`GET /api/v1/admin/areas/{id}` · `servicos.read-areas` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `AreaView`.

### EP-06-03

`PUT /api/v1/admin/areas/{id}` · `servicos.manage-areas` · TA,OS

Entrada `branchId:id, uf:uf, municipality:str, firstCep:cep, lastCep:cep, active:bool`. Resposta `AreaView`.

### EP-06-04

`POST /api/v1/admin/elegibilidade` · `servicos.check` · TA,OS,OP,PL

Entrada `clientId:id, branchId:id, address:Address, serviceId:id, volumes?:VolumeInput[], expectedVolumes?:i32, operation:pickup/delivery, window?:Window`. Resposta `EligibilityView`.

### EP-06-05

`POST /api/v1/cliente/elegibilidade` · `servicos.check-client` · CA,CO

Entrada `address:Address, serviceId:id, volumes?:VolumeInput[], expectedVolumes?:i32, operation:pickup/delivery, window?:Window`. Resposta `EligibilityView`.

### EP-06-06

`GET /api/v1/admin/servicos` · `servicos.read` · TA,OS,OP,PL,FI,AU

Entrada `Q; active, kind`. Resposta `Page<ServiceView>`.

### EP-06-07

`GET /api/v1/admin/servicos/{id}` · `servicos.read` · TA,OS,OP,PL,FI,AU

Entrada `—`. Resposta `ServiceView`.

### EP-06-08

`PUT /api/v1/admin/servicos/{id}` · `servicos.manage` · TA,OS

Entrada `code:str, name:str, kind:pickup/delivery/both, maxVolumeKg:dec3, maxShipmentKg:dec3, maxCubicM:dec6, maxVolumes:i32, contactRequired:bool, proofKinds:str[], maxAttempts:i32, slaPolicyId:id, effectiveAt:ts, active:bool`. Resposta `ServiceView`.

### EP-06-09

`GET /api/v1/cliente/servicos` · `servicos.read-client` · CA,CO

Entrada `Q; kind`. Resposta `Page<ClientServiceView>`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### org.area

Escopo T/B. Campos `branchId:@org.branch, uf:uf, municipality:str, firstCep:cep, lastCep:cep, active:bool`.

firstCep ≤ lastCep. Concorrência de alterações protegida por chave de escopo e transação.

### org.service_version

Escopo T. Campos `code:str, name:str, version:i32, kind:pickup/delivery/both, maxVolumeKg:dec3, maxShipmentKg:dec3, maxCubicM:dec6, maxVolumes:i32, contactRequired:bool, proofKinds:str[], maxAttempts:i32, slaPolicyId:@sla.policy, effectiveAt:ts, active:bool`.

UQ tenant, code e versão; vigência ordenada por effectiveAt e sem empate.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Área ativa ↔ inativa. Serviço previsto → vigente → substituído ou encerrado, computado por vigência.

## Detalhes operacionais

Ao aceitar, resolver versão vigente de serviço por código, avisar sobre mudanças desde a criação e pedir confirmação caso afetem tarifa, SLA, evidência ou cobertura. Coletas usam janela e contagem prevista nesta checagem; limites de peso/dimensão são validados quando encomendas e volumes forem conhecidos.
