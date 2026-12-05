# Tipos compartilhados

Tipos abaixo são normativos para contratos e dicionários. Sufixo `[]` é array. `a/b` é enum com esses valores literais. UUIDs alocados por cliente são aleatórios; códigos de operação são texto separado.

## Primitivos

| Tipo | Contrato |
| --- | --- |
| id, i32, i64, bool | UUID, inteiros assinados 32/64 bits e booleano. Contagens e versões não negativas. |
| str, json | Texto UTF-8 aparado (1–200 por padrão, observações e motivos até 1.000, códigos até 40), objeto JSON cadastrado quando schema fornecido. Rejeitar controles fora da formatação multiline autorizada. |
| ts, date, iana | ISO 8601 com offset, AAAA-MM-DD, fuso IANA válido. Horário local ambíguo exige offset explícito coerente. |
| dec2/3/4/6, money | Decimal em string, escala máxima indicada, BRL com duas casas. Peso em kg, dimensões em cm, cubagem em m³. |
| cep, uf | CEP com oito dígitos tratado como texto, UF brasileira em duas letras maiúsculas. |
| email, phone, docBR | E-mail com sintaxe válida ≤ 254 caracteres, telefone E.164 com validação de país, documento com tipo CPF/CNPJ e validação dos dígitos ao fornecer. Nunca usar CPF como identificador de autenticação. |
| secret, digest | Campo criptografado em repouso ou hash conforme finalidade. Digest SHA-256 quando usado em arquivo. Nunca vai para payload de leitura. |

## Objetos de entrada

| Tipo | Campos e regras |
| --- | --- |
| Address | `cep:cep, uf:uf, municipality:str, ibgeCode?:str, street:str, number:str, complement?:str, district:str, lat?:dec6, lng?:dec6`. Número aceita S/N, coordenadas em par, latitude ±90 e longitude ±180. |
| AddressEntry | `id:id, label:str, address:Address, active:bool`. ID atribuído no cliente ao adicionar uma linha. |
| ContactAddress | `name:str, phone?:phone, email?:email, address:Address`. Nome ≤ 200. |
| Window | `startAt:ts, endAt:ts`. Início menor que fim, intervalos semiabertos. |
| DateRange | `from:date, to:date`. Início incluído e fim excluído, início menor que fim. |
| VolumeInput | `ordinal:i32, weightKg:dec3, lengthCm:dec2, widthCm:dec2, heightCm:dec2`. Ordinais 1…N; peso e dimensões maiores que zero. Até 100 volumes por entrada, limitado pelo serviço. |
| PickupInput | `ref:str, origin:ContactAddress, window:Window, serviceId:id, expectedVolumes:i32, notes?:str`. Previsão positiva e sujeita a capacidade. |
| ShipmentInput | `ref:str, origin:ContactAddress, destination:ContactAddress, recipientId?:id, serviceId:id, volumes:VolumeInput[], window?:Window, notes?:str, extraCodes?:str[]`. Se houver cadastro, validar pertence ao mesmo cliente. Operador confirma o snapshot resultante. |
| CoverageException | `reason:str, dueAt:ts`. Prazo ≥ momento de aceite. Preço explícito tramita no comando de aceite correspondente. |
| TariffBand | `fromKg:dec3, toKg?:dec3, base:money, minimum:money, allowanceKg:dec3, ratePerKg:money`. Faixas contíguas, a partir de zero, valores não negativos. |
| TariffExtra | `code:str, label:str, amount:money`. Código único na versão; extras fixos por encomenda. |
| MoneyPart | `kind:str, label:str, amount:money`. |
| StopInput | `id:id, kind:pickup/delivery/return, targetId:id, volumeIds:id[], window:Window, coordinates?:{lat:dec6,lng:dec6}, travelMinutes?:i32, serviceMinutes:i32`. Paradas numeradas pela ordem do array; duração não negativa. |
| ResourceInput | `courierId:id, vehicleId:id, startDepotId:id, endDepotId:id, window:Window, breaks:Window[], returnTravelMinutes?:i32`. |
| Holder | `kind:none/depot/courier/transfer/recipient/returned/lost, id?:id, branchId?:id, locationLabel?:str`. Exigir ID quando custodiante ou movimento referenciado; nunca armazenar PII nesse valor. |
| ReconciliationResolution | `itemId?:id, volumeId?:id, decision:accept-count/keep-blocked/release/resolve-loss, evidenceId?:id, note:str`. O comando exige referência do objeto no contexto. Perda usa autorização de M19. |
| DayWindows | `weekday:i32, windows:{opensAt:str, closesAt:str}[]`. 1–7 (segunda a domingo), HH:mm, 24:00 válido apenas no encerramento. |
| SettingsInput | `allowCoverageException:bool, redeliveryRequestHours:i32, maxExtraAttempts:i32, maxBackdateHours:i32, billingTrigger:accept/completion, bulkLimit:i32, travelFactor:dec2, travelSpeedKmh:dec2, defaultStopMinutes:i32`. Padrões de desenvolvimento em [decisões](../planejamento/decisoes.md); tetos de aceitação em RNF. |
| ReportFilter | `from:date, to:date, branchId?:id, clientId?:id, serviceId?:id, status?:str, courierId?:id, dateBasis?:started/completed`, campos conforme tipo de relatório. |
| ClientReportFilter | Campos `from, to, serviceId?, status?, dateBasis?` do ReportFilter, sem parâmetros de seleção de empresa/cliente. |
| AuditFilter | `from:ts, to:ts, branchId?:id, actorId?:id, action?:str, entity?:str, correlationId?:str`. |
| FieldError | `field:str, code:str, message:str, line?:i32`. field usa JSON Pointer, incluindo índice da linha/volume. |

## Estados públicos de contrato

Os rótulos são traduzidos no React. O módulo correspondente é canônico para transições e guardas.

| Enum | Valores na API |
| --- | --- |
| PickupStatus | requested, scheduled, assigned, collected, failed, canceled |
| ShipmentStatus | requested, accepted, in-operation, delivered, closed-partially, returned, canceled |
| VolumeStatus | no-custody, at-depot, with-courier, in-transfer, delivered, returned, lost |
| ImportStatus | received, validating, ready, invalid, applying, completed, partial, failed |
| TransferStatus | prepared, in-transit, partial, received, closed-with-discrepancy, canceled |
| RouteStatus | draft, published, executing, completed, canceled |
| ManifestStatus | draft, closed, executing, finished, canceled |
| IncidentStatus | open, in-analysis, awaiting-client, resolved, reopened |
| ProofStatus | draft, validated, linked, published, invalidated |
| ReverseStatus | requested, approved, rejected, scheduled, executing, partial, completed, canceled |
| SlaStatus | active, at-risk, overdue, paused, completed, canceled; at-risk e overdue são projeções calculadas |
| InvoiceStatus | draft, issued, partially-paid, paid, canceled; vencimento aberto é marcador separado |
| CommissionStatus | pending, eligible, committed, paid, reversed |
| SettlementStatus | draft, closed, approved, paid, balance-carried, canceled |
| FileStatus | quarantined, clean, rejected, expired, removed |
| JobStatus | queued, running, completed, partial, failed, canceled, expired |
| PrivacyStatus | received, verified, in-analysis, approved, denied, executed, responded, closed |
