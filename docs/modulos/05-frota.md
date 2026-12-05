# M05 · Entregadores, veículos e disponibilidade

Manter recursos elegíveis ao planejamento, expedição e comissões.

Pacote PK-03. Navegação Cadastros › Entregadores e Veículos.

## Requisitos e aceite

### RF-05-01

Gerenciar entregadores, janelas de disponibilidade e bloqueios operacionais.

Regras [RN-05-01](#rn-05-01), [RN-05-02](#rn-05-02). Telas [TL-05-01](#tl-05-01), [TL-05-02](#tl-05-02). API [EP-05-01](#ep-05-01), [EP-05-02](#ep-05-02), [EP-05-03](#ep-05-03), [EP-05-04](#ep-05-04), [EP-05-05](#ep-05-05).

<a id="te-05-01"></a>**TE-05-01 · integração com PostgreSQL/MinIO quando aplicável** — Entregador bloqueado em uma janela não pode ser alocado. Bloqueio que colide com rota publicada informa a rota para replanejamento.

### RF-05-02

Gerenciar veículos e as capacidades utilizadas nas rotas.

Regras [RN-05-02](#rn-05-02), [RN-05-03](#rn-05-03). Telas [TL-05-03](#tl-05-03). API [EP-05-06](#ep-05-06), [EP-05-07](#ep-05-07), [EP-05-08](#ep-05-08).

<a id="te-05-02"></a>**TE-05-02 · unitário de domínio** — Veículo com peso ou cubagem insuficiente é rejeitado mesmo que tenha vagas em quantidade.

## Regras de negócio

### RN-05-01

Entregadores são pessoas cadastradas sem credenciais de entrega. Nome, contato operacional, código e filiais habilitadas são obrigatórios. Ativo sem janela cadastrada está indisponível para atribuição.

### RN-05-02

Indisponibilidade tem início, fim e motivo. Bloqueio prevalece sobre disponibilidade. Sobreposição com rota ativa exige replanejamento antes de confirmar a mudança. Atribuição reserva entregador e veículo pelo intervalo do plano.

### RN-05-03

Código único por tenant. Placa normalizada e única quando aplicável. Bicicleta e entrega a pé podem usar recurso sem placa. Cada recurso declara limites positivos de kg, m³ e volumes.

## Telas

### TL-05-01

**Entregadores** · `/admin/cadastros/entregadores`

Tabela código, nome, filiais e status. Editor com contato, filiais e vigência. Atalho de disponibilidade e confirmação ao inativar.

Carregamento e acesso [EP-05-01](#ep-05-01), [EP-05-02](#ep-05-02). Ações vinculadas [EP-05-03](#ep-05-03), [EP-05-05](#ep-05-05).

### TL-05-02

**Agenda de recursos** · `/admin/cadastros/disponibilidade`

Lista semanal e tabela alternativa com datas, recurso, tipo da janela e motivo. Formulário de intervalo com fuso da filial.

Carregamento e acesso [EP-05-04](#ep-05-04). Ações vinculadas [EP-05-03](#ep-05-03), [EP-05-05](#ep-05-05).

### TL-05-03

**Veículos** · `/admin/cadastros/veiculos`

Tabela código, categoria, placa, filial e capacidades. Filtrar ativo e categoria. Editor valida capacidades e placa.

Carregamento e acesso [EP-05-06](#ep-05-06), [EP-05-07](#ep-05-07). Ações vinculadas [EP-05-08](#ep-05-08).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-05-01

`GET /api/v1/admin/entregadores` · `frota.read` · TA,OS,OP,PL,FI,AU

Entrada `Q; branchId, active`. Resposta `Page<CourierView>`.

### EP-05-02

`GET /api/v1/admin/entregadores/{id}` · `frota.read` · TA,OS,OP,PL,FI,AU

Entrada `—`. Resposta `CourierView`.

### EP-05-03

`PUT /api/v1/admin/entregadores/{id}` · `frota.manage` · TA,OS

Entrada `code:str, name:str, phone:phone, branchIds:id[], active:bool, reason?:str`. Resposta `CourierView`.

### EP-05-04

`GET /api/v1/admin/disponibilidades` · `frota.read-availability` · TA,OS,PL,AU

Entrada `Q; branchId, from, to, resourceId`. Resposta `Page<AvailabilityView>`.

### EP-05-05

`PUT /api/v1/admin/disponibilidades/{id}` · `frota.manage-availability` · TA,OS,PL

Entrada `courierId?:id, vehicleId?:id, branchId:id, startAt:ts, endAt:ts, kind:available/blocked, reason?:str, active:bool`. Resposta `AvailabilityView`.

### EP-05-06

`GET /api/v1/admin/veiculos` · `frota.read-vehicles` · TA,OS,OP,PL,AU

Entrada `Q; branchId, kind, active`. Resposta `Page<VehicleView>`.

### EP-05-07

`GET /api/v1/admin/veiculos/{id}` · `frota.read-vehicles` · TA,OS,OP,PL,AU

Entrada `—`. Resposta `VehicleView`.

### EP-05-08

`PUT /api/v1/admin/veiculos/{id}` · `frota.manage-vehicles` · TA,OS

Entrada `branchId:id, code:str, kind:str, plate?:str, kg:dec3, cubicM:dec6, packages:i32, active:bool, reason?:str`. Resposta `VehicleView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### org.courier

Escopo T/B por vínculo. Campos `code:str, name:str, phone:phone, branchIds:id[], active:bool`.

Filiais via vínculo relacional com FK composta. UQ tenant e code.

### org.vehicle

Escopo T/B. Campos `branchId:@org.branch, code:str, kind:str, plate?:str, kg:dec3, cubicM:dec6, packages:i32, active:bool`.

UQ por tenant para código e placa normalizada quando presente.

### org.availability

Escopo T/B. Campos `branchId:@org.branch, courierId?:@org.courier, vehicleId?:@org.vehicle, startAt:ts, endAt:ts, kind:available/blocked, reason?:str, active:bool`.

Exatamente uma referência de recurso. Exigir intervalo positivo. Indexar por recurso e início.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Recurso ativo ↔ inativo. Janela vigente → desativada ou expirada.
