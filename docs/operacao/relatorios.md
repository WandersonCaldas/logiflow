# Relatórios, filtros e semântica

A API M20 recebe `type` conforme a tabela. Todas as linhas contêm `type:str,id:id` e os campos da família abaixo. IDs apontam para o recurso autorizado, jamais para tabela interna. Colunas são estáveis por v1 e na mesma ordem em UI, CSV e XLSX. Período padrão de 30 dias, máximo 366 dias por consulta ou exportação, incluindo ao menos um dia. Intervalo em data local da filial, início incluído, fim excluído. Em múltiplas filiais, comparar com o respectivo fuso. Toda exportação registra filtros, instante de geração e projeção usada. Metadados são propriedades do job, com planilha de metadados no XLSX.

| type | Critério de corte e filtros além de from/to | Colunas |
| --- | --- | --- |
| pickups | janela.startAt; serviceId/status/branchId/clientId/courierId | ref:str, windowStart:ts, windowEnd:ts, collectedAt?:ts, status:PickupStatus, volumes:i32, municipality:str, branchId:id, clientId:id, courierId?:id |
| deliveries | ocorridoEm da última tentativa no período; serviceId/status/branchId/clientId/courierId | ref:str, trackingCode:str, occurredAt:ts, status:ShipmentStatus, attemptedVolumes:i32, deliveredVolumes:i32, municipality:str, branchId:id, clientId:id, courierId?:id |
| custody | fotografia corrente com horário de geração; branchId/clientId/status | volumeCode:str, state:VolumeStatus, lastMovedAt?:ts, depotId?:id, holderKind:str, branchId:id, clientId:id |
| incidents | ocorridoEm da abertura; status/branchId/clientId/serviceId | ref:str, occurredAt:ts, reason:str, status:IncidentStatus, publicMessage?:str, severity:i32, branchId:id, clientId:id |
| sla | início do relógio; status/serviceId/branchId/clientId | ref:str, kind:pickup/delivery, startsAt:ts, originalDueAt:ts, effectiveDueAt:ts, completedAt?:ts, status:SlaStatus, onTimeOriginal?:bool, onTimeEffective?:bool, branchId:id, clientId:id |
| billing | competência inicial da fatura; status/branchId/clientId | number:str, periodFrom:date, periodTo:date, dueDate:date, billedTotal:money, balance:money, status:InvoiceStatus, branchId:id, clientId:id |
| commissions | competência do lançamento; status/branchId/courierId | competence:date, courierId:id, eventType:str, base:money, amount:money, status:CommissionStatus, settlementId?:id, branchId:id |

No cliente, tipos disponíveis `pickups,deliveries,incidents,sla,billing`. Omitir branchId, clientId, courierId, severity e motivos internos. `incidents` usa só ocorrências publicadas e rótulo público no campo reason. `billing` exige CA/CF e só faturas emitidas ou publicadas. `custody` não aceita corte passado: a API aceita datas por consistência do envelope e responde fotografia atual documentada. Demais filtros fora da família retornam 400. Segurança do CSV segue a especificação de anexos.

O gráfico de entregas do painel usa corte do desfecho integral para a taxa de prazo, e o relatório `sla` lista por início do relógio. Para drill-down de uma métrica, o endpoint do relatório correspondente aceita `dateBasis:started/completed` no SLA, usando completed para acessos pelo indicador de pontualidade. Totais de custódia são fotografia. Os contratos do dashboard incluem chave, valor, denominador e URL com filtros coerentes. Mostrar estado “Sem entregas no período” quando o denominador for zero.
