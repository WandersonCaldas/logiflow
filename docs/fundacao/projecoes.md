# Projeções da API

Os nomes abaixo definem as respostas dos módulos. Cada tipo é uma lista positiva de campos. `A + campos` incorpora A no mesmo objeto. Em `Entidade{a,b}`, selecione somente a e b do dicionário com tipos equivalentes, convertendo FKs a UUIDs e datas/decimais conforme API. `V` significa `id:id, version:i64, createdAt:ts, updatedAt:ts`. `I` significa `id:id`. `B` agrega `branchId:id` e `C` agrega `clientId:id` no administrativo. Omitir os campos opcionais ausentes. Itens publicáveis são produzidos por mapeamentos explícitos e testados por lista de campos.

## Conta, estrutura e catálogo

| Nome | Campos |
| --- | --- |
| AuthResult | `stage:mfa-required/mfa-enroll/context-required/ready, accessToken?:str, tokenType?:Bearer, expiresIn?:i32, context?:Context`; refresh somente cookie. |
| Context | `membershipId:id, tenantId:id, tenantName:str, portal:admin/client, clientId?:id, clientName?:str, selectedBranchId?:id, branches:{id:id,name:str}[], allBranches:bool`. |
| SessionView | `context?:Context, user:{id:id,name:str,email:email}, stage:str, permissions:str[], mfaEnabled:bool, sessions:{id:id,lastSeenAt:ts,expiresAt:ts,current:bool}[]`. |
| MembershipView | V + `accountId:id, name:str, email:email, roleId:id, roleName:str, branchIds?:id[], active:bool`; omitir filial no portal do cliente. |
| RoleView | V + `role{name,realm,permissions,active,builtIn}`. |
| InvitationView | I + `email:email, roleId:id, status:pending/accepted/revoked/expired, expiresAt:ts, manualCode?:str`; código só em criação manual inédita. |
| TenantView | I + `tenant{slug,legalName,displayName,active}`. |
| BranchView | V + `branch{code,name,timezone,address,calendarId,active}`. |
| DepotView | V + B + `depot{code,name,address,sortingLabel,active}`. |
| ClientView | V + `client{code,name,taxId,billingEmail,billingAddress,defaultBranchId,billingTrigger,portalEnabled,active}` + `branchIds:id[]`. |
| RecipientView | V + `recipient{name,externalRef,phone,email,defaultAddressId,active}` + `addresses:AddressEntry[]`; C só internamente. |
| CourierView | V + `courier{code,name,phone,branchIds,active}`; telefone apenas com acesso operacional ao entregador. |
| VehicleView | V + B + `vehicle{code,kind,plate,kg,cubicM,packages,active}`. |
| AvailabilityView | V + B + `availability{courierId,vehicleId,startAt,endAt,kind,reason,active}`. |
| AreaView | V + B + `area{uf,municipality,firstCep,lastCep,active}`. |
| ServiceView | V + `service_version{code,name,kind,maxVolumeKg,maxShipmentKg,maxCubicM,maxVolumes,contactRequired,proofKinds,maxAttempts,slaPolicyId,effectiveAt,active}`. |
| ClientServiceView | I + `service_version{code,name,kind,maxVolumeKg,maxShipmentKg,maxCubicM,maxVolumes,contactRequired,proofKinds}`. |
| EligibilityView | `eligible:bool, areaId?:id, code?:str, fields:FieldError[], alternatives:{id:id,name:str}[]`; no cliente omitir área interna e privilégios de exceção. |
| TariffView | V + `tariff{name,serviceId,branchId,clientId,areaId,from,until,volumetricFactor,bands,extras,status}`. |
| QuoteView | `id:id, tariffId:id, parts:MoneyPart[], actualKg:dec3, billableKg:dec3, cubicM:dec6, total:money, expiresAt:ts`. |
| CalendarView | V + `calendar{code,name,weekdays,holidays,effectiveAt,reason}`. |
| ReasonView | V + `reason{code,category,severity,label,publicLabel,requiresEvidence,blocksProgress,active}`. |
| SettingsVersion | V + `settings_version{settings,effectiveAt,reason}`. |
| SlaPolicyView | V + `policy{code,calendarId,minutes,mode,alertMinutes,pauseCodes,effectiveAt}`. |

## Operação

| Nome | Campos |
| --- | --- |
| ImportView | V + `import_batch{kind,status,mode,total,valid,applied,failed,failureCode}`; B e C no administrativo. |
| ImportDetail | ImportView + `rows:Page<{line:i32,groupKey:str,errors:FieldError[],result:str,createdId?:id}>`. No cliente, usar códigos sanitizados. |
| PickupView | V + B + C + `pickup{ref,serviceId,window,expectedVolumes,courierId,status,collectedAt}` + `originCity:str`. |
| PickupDetail | PickupView + `pickup{origin,notes,vehicleId,exception}` + `shipmentIds:id[], timeline:EventView[]`. |
| ClientPickupView | V + `pickup{ref,serviceId,window,expectedVolumes,status,collectedAt}` + `originCity:str`. |
| ClientPickupDetail | ClientPickupView + `origin:ContactAddress, notes?:str, timeline:ClientEventView[]`; notes é a própria observação enviada pelo cliente. |
| ShipmentView | V + B + C + `shipment{ref,trackingCode,serviceId,window,acceptedAt,dueAt,trackingState}` + `destinationCity:str, counts:VolumeCounts, flags:str[]`. |
| ShipmentDetail | ShipmentView + `shipment{origin,destination,recipientId,notes,extraCodes,areaId}` + `volumes:VolumeView[]`. Preço/exceções em contratos separados. |
| ClientShipmentView | V + `shipment{ref,trackingCode,serviceId,window,acceptedAt,dueAt,trackingState}` + `destinationCity:str, counts:VolumeCounts, flags:str[]`. |
| ClientShipmentDetail | ClientShipmentView + `destination:{municipality:str,uf:uf,cep:cep,street:str,number:str,district:str,complement?:str}, volumes:{ordinal:i32,state:VolumeStatus}[], eligibleActions:str[]`. Sem telefone ou e-mail do destinatário. Provas, tratativas e eventos via contratos próprios. |
| VolumeCounts | `expected:i32, delivered:i32, returned:i32, lost:i32, pending:i32`. |
| VolumeView | V + B + C + `volume{shipmentId,ordinal,code,weightKg,lengthCm,widthCm,heightCm,state}` + `holder:Holder`. |
| EventView | I + `shipment_event{sequence,eventType,occurredAt,recordedAt,actorId,sourceId}` + `summary:str, changes?:FieldChange[]`; evento de coleta usa a mesma forma sem campos de encomenda. |
| ClientEventView / ClientEventData | `eventType:str, occurredAt:ts, municipality?:str, label:str, detail?:str, action?:str`; usar somente projeção publicada. |
| FieldChange | `field:str, before?:str, after?:str`; conteúdo sensível mascarado e sem estrutura livre retornada à UI. |
| DocumentView | V + `operational_document{shipmentId,volumeId,kind,format,number,revision,status,templateVersion}`. |
| CustodyView | VolumeView + `lastMovementAt?:ts, blocked:bool, depotId?:id, sortingLabel?:str`. |
| MovementView | I + `movement{volumeId,fromHolder,toHolder,action,occurredAt,recordedAt,actorId,sequence,sourceType,sourceId,reversesId,reason,evidenceId}`. |
| ReconciliationView | V + B + `reconciliation{depotId,status,occurredAt,actorId,reason}` + `items:{id:id,volumeId?:id,scannedCode?:str,result:str,resolution?:str}[]`. |
| DispatchView | V + B + `dispatch{manifestId,depotId,status,releasedAt}` + `expected:i32, checked:i32`. |
| DispatchDetail | DispatchView + `items:{volumeId:id,code:str,status:str}[], discrepancies:{code?:str,reason:str,count:i32}[]`. |
| TransferView | V + `transfer{fromBranchId,toBranchId,fromDepotId,toDepotId,status,sentAt,closedAt,number}` + `expected:i32,sent:i32,received:i32`. |
| TransferDetail | TransferView + `transfer{responsibleId,reason}` + `items:{volumeId:id,code:str,status:str,receivedAt?:ts,resolution?:str}[]`. |
| RouteView | V + B + `route{startDepotId,endDepotId,courierId,vehicleId,window,status}` + `stopsCount:i32,volumeCount:i32,totalMinutes:i32`. |
| RouteDetail | RouteView + `route{breaks,returnTravelMinutes,publishedAt,engineVersion}` + `stops:{id:id,ordinal:i32,kind:str,targetId:id,volumeIds:id[],window:Window,travelMinutes:i32,serviceMinutes:i32,eta:ts,status:str}[]`. |
| RouteValidation | `valid:bool, errors:FieldError[], estimatedMinutes:i32, peakKg:dec3, peakCubicM:dec6, peakVolumes:i32`. |
| OptimizationView | V + B + `optimization{requestedAt,policyVersion,engineVersion,state}` + `routes:{id:id,resource:ResourceInput,stops:StopInput[],validation:RouteValidation}[], unassigned:{stopId:id,code:str,detail:str}[]`. |
| ManifestView | V + B + `manifest{routeId,number,currentRevision,status,closedAt,finishedAt}` + `courierId:id,vehicleId:id,stopsCount:i32,volumeCount:i32`. |
| ManifestDetail | ManifestView + `stops:{ordinal:i32,kind:str,targetId:id,status:str,window:Window,volumeIds:id[]}[], revisions:{revision:i32,closedAt:ts,supersededAt?:ts,fileReady:bool}[], remainingVolumeIds:id[]`. |
| DeliveryView | ShipmentView + `attempts:i32, manifestId?:id, courierId?:id, stopId?:id`. O id do recurso de entrega é o da encomenda. |
| DeliveryDetail | DeliveryView + `volumes:VolumeView[], requiredProofKinds:str[], directAllowed:bool`. |
| AttemptView | I + `delivery_attempt{shipmentId,stopId,courierId,attemptNo,occurredAt,outcome,reasonCode,notes,proofId,reversesId}` + `volumeIds:id[]`. |
| IncidentView | V + B + C + `incident{shipmentId,reasonCode,assigneeId,occurredAt,severity,status,publicMessage}`. |
| IncidentDetail | IncidentView + `incident{volumeIds,notes,evidenceIds,resolution}` + `timeline:EventView[], pendingCorrection?:CorrectionView`. |
| ClientIncidentView | V + `shipmentId:id, occurredAt:ts, status:IncidentStatus, publicReason:str, publicMessage:str, needsAction:bool, timeline:ClientEventView[]`. Só ocorrências publicadas. |
| CorrectionView | V + `address_correction{shipmentId,incidentId,oldAddress,proposedAddress,status,requesterId,approverId,reason,decisionReason,decidedAt}`. |
| ClientCorrectionView | V + `address_correction{shipmentId,proposedAddress,status,reason,decidedAt}`. |
| ProofView | V + `proof{shipmentId,kind,revision,receiverName,relation,method,occurredAt,internalNotes,status,publishedAt,invalidationReason}` + `files:FileView[]`. |
| ClientProofView | V + `proof{shipmentId,kind,revision,occurredAt,publishedAt}` + `pdfAvailable:bool`. |
| ReverseView | V + B + C + `reverse_case{shipmentId,kind,status,window,reason,attemptsGranted}` + `counts:{pending:i32,resolved:i32}`. |
| ReverseDetail | ReverseView + `reverse_case{destination,decisionReason,decisionBy,lossProposedBy,evidenceId,chargeId}` + `volumes:{volumeId:id,state:str,resolvedAt?:ts,proofId?:id}[]`. |
| ClientReverseView | V + `reverse_case{shipmentId,kind,status,window}` + `publicReason:str,destinationCity?:str,counts:{pending:i32,resolved:i32},timeline:ClientEventView[]`. |

## Indicadores, financeiro e governança

| Nome | Campos |
| --- | --- |
| SlaView | V + B + C + `clock{shipmentId,pickupId,policyId,startsAt,originalDueAt,effectiveDueAt,completedAt,timezone,status}` + `pauseReason?:str, remainingMinutes:i32`. |
| Dashboard | `updatedAt:ts, metrics:Metric[], pending:{kind:str,count:i32,url:str}[], recent:EventView[]`. |
| ClientDashboard | `updatedAt:ts, metrics:Metric[], pending:{kind:str,count:i32,url:str}[], recent:ClientEventView[]`. |
| Metric | `key:str,label:str,value:dec4,numerator?:i64,denominator?:i64,unit:count/ratio/money/minutes,detailUrl?:str`; value é nulo quando denominador zero. |
| ReportRow / ClientReportRow | União discriminada por `type`. Campos exatos e filtros em [relatórios](../operacao/relatorios.md). |
| ChargeView | V + B + C + `charge{shipmentId,pickupId,sourceId,kind,amount,competence,status,previousId}`. |
| InvoiceView | V + B + C + `invoice{number,period,dueDate,issuedAt,status,billedTotal}` + `balance:money,overdue:bool`. |
| InvoiceDetail | InvoiceView + `items:InvoiceItemView[],ledger:LedgerView[],pending:AdjustmentView[],pdfAvailable:bool`. |
| InvoiceItemView | I + `invoice_item{chargeId,amount,description}`. |
| ClientInvoiceView | V + `invoice{number,period,dueDate,issuedAt,status,billedTotal}` + `balance:money,overdue:bool`. |
| ClientInvoiceDetail | ClientInvoiceView + `items:{description:str,amount:money}[], ledger:ClientLedgerView[],pdfAvailable:bool`. |
| LedgerView | I + `ledger{invoiceId,kind,amount,occurredAt,method,externalRef,previousId,status}`. |
| ClientLedgerView | I + `ledger{invoiceId,kind,amount,occurredAt,method}`. Apenas lançamentos aprovados. |
| AdjustmentView | V + `ledger{invoiceId,kind,amount,occurredAt,previousId,reason,status,proposerId,approverId}`. |
| ReceivableView | `clientId:id,branchId:id,openAmount:money,overdueAmount:money,lastPaymentAt?:ts`. |
| CommissionPolicyView | V + `commission_policy{branchId,courierId,eventType,unit,mode,amount,pct,includeExtras,from,until}`. |
| CommissionView | V + B + `commission{courierId,policyId,sourceId,eventType,sourceUnitId,base,amount,competence,status,previousId,reason}` + `settlementId?:id`. |
| CommissionQuote | `policyId?:id, base:money, amount?:money, unitCount:i32, mode?:str, pendingReason?:str`. |
| SettlementView | V + B + `settlement{courierId,period,status,total,paidAt,externalRef}` + `itemsCount:i32`. |
| SettlementDetail | SettlementView + `settlement{closedBy,approvedBy,paymentMethod}` + `items:CommissionView[]`. |
| JobRef | `id:id,status:JobStatus`, id é o job mesmo quando existe resultado de domínio separado. |
| JobView | V + `job{kind,status,progress,total,expiresAt,sourceId}` + `resultAvailable:bool`. |
| JobDetail | JobView + `items:Page<{itemKey:str,status:str,code?:str,resultResourceId?:id}>, resultResourceId?:id`. |
| ClientJobView | Campos de JobView sem referências internas não publicadas. |
| ClientJobDetail | ClientJobView + `items:Page<{itemKey:str,status:str,code?:str,resultResourceId?:id}>`; aplicar projeção do próprio cliente. |
| FileView | V + `file_asset{purpose,sha256,sizeBytes,mime,safeName,state,expiresAt}`; sem chave do objeto. |
| NotificationView | I + `notification{category,title,body,resourceType,resourceId,deliveredAt,readAt}`; recurso é link somente quando continua autorizado. |
| PreferencesView | `version:i64,emailEvents:str[],smtpAvailable:bool`. |
| AuditView | I + `entry{actorId,serviceActor,resourceType,resourceId,action,outcome,occurredAt,correlationId,requestId}` + `changes:FieldChange[],reason?:str` mascarado. |
| PrivacyView | V + `privacy_case{clientId,caseType,receivedAt,dueDate,status,legalHold,reviewerId}` + `protocol:str`. |
| PrivacyDetail | PrivacyView + `approverId?:id, timeline:{action:str,occurredAt:ts,reason:str,actorId:id}[]`. A interface exibe a referência do atendimento mascarada. |
