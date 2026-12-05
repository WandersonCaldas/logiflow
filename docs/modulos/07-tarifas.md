# M07 · Tabelas de preços e simulação

Calcular frete operacional reproduzível e preservar a contratação.

Pacote PK-05. Navegação Financeiro › Tarifas.

## Requisitos e aceite

### RF-07-01

Manter, simular e publicar versões de tarifas com faixas e extras.

Regras [RN-07-01](#rn-07-01), [RN-07-02](#rn-07-02). Telas [TL-07-01](#tl-07-01), [TL-07-02](#tl-07-02). API [EP-07-01](#ep-07-01), [EP-07-02](#ep-07-02), [EP-07-03](#ep-07-03), [EP-07-04](#ep-07-04), [EP-07-05](#ep-07-05).

<a id="te-07-01"></a>**TE-07-01 · unitário de domínio** — Para 1,5 kg reais, 0,01 m³, fator 300, base 12, excedente de 2/kg após 2 kg e adicional 1, totaliza R$ 15,00. Tabela expirada não é aplicada.

### RF-07-02

Capturar valor na aceitação e permitir ajuste justificado e rastreável.

Regras [RN-07-03](#rn-07-03). Telas [TL-07-02](#tl-07-02). API [EP-07-06](#ep-07-06).

<a id="te-07-02"></a>**TE-07-02 · integração com PostgreSQL/MinIO quando aplicável** — Alterar tabela após aceite conserva R$ 15,00. Aplicar ajuste de R$ 2,00 gera item separado com ator e motivo. Repetição idempotente não duplica encargo.

## Regras de negócio

### RN-07-01

Selecionar versão publicada na data do aceite por código estável de serviço e filial. Prioridade lexicográfica cliente exato antes de geral, filial exata antes de geral e área exata antes de geral. Vetar vigências sobrepostas na mesma chave e faixas conflitantes. Falta de tarifa bloqueia aceite salvo preço explícito autorizado.

### RN-07-02

Peso faturável = maior entre peso total informado e soma de m³ × fator kg/m³. Faixa [início,fim), última aberta. Frete = max(mínimo, base + max(0,peso faturável−franquia)×taxaKg) + soma dos extras configurados. Arredondar cada componente ao centavo, médio afastando de zero. Veda total negativo.

### RN-07-03

Snapshot guarda versão, entradas, componentes e total BRL. Ajuste exige supervisor autorizado e motivo. Se já faturado, gera ajuste/estorno em M21. Cotação expira em 15 min e aceitação revalida contra regras vigentes antes de confirmar divergência.

## Telas

### TL-07-01

**Tabelas de preços** · `/admin/financeiro/tarifas`

Tabela serviço, cliente, filial, versão, situação e vigência. Editor com faixas e extras, erros de sobreposição e confirmação de publicação.

Carregamento e acesso [EP-07-01](#ep-07-01), [EP-07-02](#ep-07-02). Ações vinculadas [EP-07-03](#ep-07-03), [EP-07-04](#ep-07-04), [EP-07-05](#ep-07-05).

### TL-07-02

**Simulador e ajustes** · `/admin/financeiro/simulador`

Campos serviço, cliente, filial, área, pesos e extras. Resultado detalha composição, faixa e vigência. Entrada por encomenda permite informar ajuste e motivo mediante permissão.

Carregamento e acesso [EP-07-05](#ep-07-05). Ações vinculadas [EP-07-03](#ep-07-03), [EP-07-04](#ep-07-04), [EP-07-06](#ep-07-06).

## Contratos do módulo

Aplicam-se a [convenção de tipos, status e erros](../fundacao/api.md) e a [matriz de acesso](../fundacao/permissoes.md).

### EP-07-01

`GET /api/v1/admin/tarifas` · `tarifas.read` · TA,OS,FI,AU

Entrada `Q; serviceId, clientId, branchId, status`. Resposta `Page<TariffView>`.

### EP-07-02

`GET /api/v1/admin/tarifas/{id}` · `tarifas.read` · TA,OS,FI,AU

Entrada `—`. Resposta `TariffView`.

### EP-07-03

`PUT /api/v1/admin/tarifas/{id}` · `tarifas.edit` · TA,FI

Entrada `name:str, serviceId:id, branchId?:id, clientId?:id, areaId?:id, from:ts, until?:ts, volumetricFactor:dec3, bands:TariffBand[], extras:TariffExtra[]`. Resposta `TariffView`.

### EP-07-04

`POST /api/v1/admin/tarifas/{id}/publicar` · `tarifas.publish` · TA,FI

Entrada `reason:str`. Resposta `TariffView`.

### EP-07-05

`POST /api/v1/admin/cotacoes` · `tarifas.quote` · TA,OS,OP,FI

Entrada `serviceId:id, clientId:id, branchId:id, areaId?:id, volumes:VolumeInput[], extraCodes:str[]`. Resposta `QuoteView`.

### EP-07-06

`POST /api/v1/admin/encomendas/{id}/ajustes-de-preco` · `tarifas.adjust` · TA,OS,FI

Entrada `delta:money, reason:str`. Resposta `ChargeView`.

## Dicionário de dados

Tipos, metadados e restrições comuns no [modelo de dados](../fundacao/dados.md).

### billing.tariff

Escopo T/B?/C?. Campos `name:str, serviceId:@org.service_version, serviceCode:str, branchId?:@org.branch, clientId?:@org.client, areaId?:@org.area, from:ts, until?:ts, volumetricFactor:dec3, bands:TariffBand[], extras:TariffExtra[], version:i32, status:draft/published`.

Faixas/extras pertencem à versão. Validar área da filial e bloquear publicação sobreposta, com lock na chave.

### billing.quote_snapshot

Escopo T/B/C. Campos `shipmentId:@ops.shipment, tariffId?:@billing.tariff, input:json, parts:MoneyPart[], total:money, acceptedAt:ts`.

UQ tenant e shipment. Sem update financeiro ordinário. Versão refinada de política por identificador.

### billing.quote

Escopo T/B/C. Campos `clientId:@org.client, branchId:@org.branch, serviceId:@org.service_version, tariffId:@billing.tariff, requestHash:digest, parts:MoneyPart[], actualKg:dec3, billableKg:dec3, cubicM:dec6, total:money, expiresAt:ts`.

A cotação administrativa dá transparência e não reserva preço. Aceitação recalcula e compara com cotação quando informada. Expurgar após TTL operacional.

## Estados e transições

Cada seta representa um comando do módulo, com os efeitos descritos nas regras. Estado inicial à esquerda quando aplicável.

- Rascunho → publicado; publicado previsto → vigente → expirado por data. Snapshot aceito → preservado.

## Detalhes operacionais

Para divergência de valor entre cotação fornecida e cálculo vigente, devolver 409 com a composição atual autorizada; novo aceite com nova versão/cotação. Se não houver cotação prévia, calcular no aceite, com confirmação na tela se o valor divergir da prévia. Preço explícito só para TA/OS e conforme regra vigente.
