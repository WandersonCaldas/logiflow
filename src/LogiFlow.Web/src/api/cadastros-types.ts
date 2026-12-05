// PK-03 · projeções de M04, M05, M06, M25 e política de SLA (M20), conforme src/LogiFlow.Api/Modules/Cadastros/Dtos.cs.
// Campos `revision`/`status` (versionados), `branchIds` em CalendarView e `changes`/`upcoming` em SettingsVersion
// são acréscimos do backend às projeções normativas.
import type { Address, FieldError, Id, Timestamp, Versioned } from './types';

export type BillingTrigger = 'accept' | 'completion';
export type VersionStatus = 'scheduled' | 'current' | 'superseded' | 'ended';

export interface ClientInput {
  code: string;
  name: string;
  taxId?: string;
  billingEmail?: string;
  billingAddress: Address;
  branchIds: Id[];
  defaultBranchId: Id;
  active: boolean;
  billingTrigger?: BillingTrigger;
  portalEnabled: boolean;
  reason?: string;
}

export interface ClientRecord extends Versioned {
  code: string;
  name: string;
  taxId?: string;
  billingEmail?: string;
  billingAddress?: Address;
  defaultBranchId?: Id;
  billingTrigger?: BillingTrigger;
  portalEnabled: boolean;
  active: boolean;
  branchIds: Id[];
}

export interface AddressEntry {
  id: Id;
  label: string;
  address: Address;
  active: boolean;
}

export interface BookRecipientInput {
  name: string;
  externalRef?: string;
  phone?: string;
  email?: string;
  addresses: AddressEntry[];
  defaultAddressId: Id;
  active: boolean;
}

export interface RecipientInput extends BookRecipientInput {
  clientId: Id;
}

export interface RecipientView extends Versioned {
  clientId?: Id;
  name: string;
  externalRef?: string;
  phone?: string;
  email?: string;
  defaultAddressId: Id;
  active: boolean;
  addresses: AddressEntry[];
}

export interface CourierInput {
  code: string;
  name: string;
  phone: string;
  branchIds: Id[];
  active: boolean;
  reason?: string;
}

export interface CourierView extends Versioned {
  code: string;
  name: string;
  phone?: string;
  branchIds: Id[];
  active: boolean;
}

export type VehicleKind = 'walking' | 'bicycle' | 'motorcycle' | 'car' | 'van' | 'truck';

export interface VehicleInput {
  branchId: Id;
  code: string;
  kind: VehicleKind;
  plate?: string;
  kg: string;
  cubicM: string;
  packages: number;
  active: boolean;
  reason?: string;
}

export interface VehicleView extends Versioned {
  branchId: Id;
  code: string;
  kind: VehicleKind;
  plate?: string;
  kg: string;
  cubicM: string;
  packages: number;
  active: boolean;
}

export type AvailabilityKind = 'available' | 'blocked';

export interface AvailabilityInput {
  courierId?: Id;
  vehicleId?: Id;
  branchId: Id;
  startAt: Timestamp;
  endAt: Timestamp;
  kind: AvailabilityKind;
  reason?: string;
  active: boolean;
}

export interface AvailabilityView extends Versioned {
  branchId: Id;
  courierId?: Id;
  vehicleId?: Id;
  startAt: Timestamp;
  endAt: Timestamp;
  kind: AvailabilityKind;
  reason?: string;
  active: boolean;
}

export interface AreaInput {
  branchId: Id;
  uf: string;
  municipality: string;
  firstCep: string;
  lastCep: string;
  active: boolean;
}

export interface AreaView extends Versioned {
  branchId: Id;
  uf: string;
  municipality: string;
  firstCep: string;
  lastCep: string;
  active: boolean;
}

export type ServiceKind = 'pickup' | 'delivery' | 'both';

export interface ServiceInput {
  code: string;
  name: string;
  kind: ServiceKind;
  maxVolumeKg: string;
  maxShipmentKg: string;
  maxCubicM: string;
  maxVolumes: number;
  contactRequired: boolean;
  proofKinds: string[];
  maxAttempts: number;
  slaPolicyId: Id;
  effectiveAt: Timestamp;
  active: boolean;
}

export interface ServiceView extends Versioned, ServiceInput {
  revision: number;
  status: VersionStatus;
}

export interface ClientServiceView {
  id: Id;
  code: string;
  name: string;
  kind: ServiceKind;
  maxVolumeKg: string;
  maxShipmentKg: string;
  maxCubicM: string;
  maxVolumes: number;
  contactRequired: boolean;
  proofKinds: string[];
}

export interface VolumeInput {
  ordinal: number;
  weightKg: string;
  lengthCm: string;
  widthCm: string;
  heightCm: string;
}

export interface WindowInput {
  startAt: Timestamp;
  endAt: Timestamp;
}

export type Operation = 'pickup' | 'delivery';

export interface ClientEligibilityInput {
  address: Address;
  serviceId: Id;
  volumes?: VolumeInput[];
  expectedVolumes?: number;
  operation: Operation;
  window?: WindowInput;
}

export interface AdminEligibilityInput extends ClientEligibilityInput {
  clientId: Id;
  branchId: Id;
}

export interface EligibilityView {
  eligible: boolean;
  areaId?: Id;
  code?: string;
  fields: FieldError[];
  alternatives: { id: Id; name: string }[];
}

export interface SettingsInput {
  allowCoverageException: boolean;
  redeliveryRequestHours: number;
  maxExtraAttempts: number;
  maxBackdateHours: number;
  billingTrigger: BillingTrigger;
  bulkLimit: number;
  travelFactor: string;
  travelSpeedKmh: string;
  defaultStopMinutes: number;
}

export interface SettingsVersionView extends Versioned {
  revision: number;
  settings: SettingsInput;
  effectiveAt: Timestamp;
  reason: string;
  changes: { field: string; before?: string; after?: string }[];
  upcoming?: { revision: number; effectiveAt: Timestamp };
}

export interface TimeWindowDto {
  opensAt: string;
  closesAt: string;
}

export interface DayWindows {
  weekday: number;
  windows: TimeWindowDto[];
}

export interface CalendarInput {
  code: string;
  name: string;
  weekdays: DayWindows[];
  holidays: string[];
  effectiveAt: Timestamp;
  reason: string;
}

export interface CalendarRecord extends Versioned {
  code: string;
  name: string;
  revision: number;
  weekdays: DayWindows[];
  holidays: string[];
  effectiveAt: Timestamp;
  reason?: string;
  status: VersionStatus;
  branchIds: Id[];
}

export type ReasonCategory = 'delivery' | 'pickup' | 'return' | 'sla' | 'custody';

export interface ReasonInput {
  code: string;
  category: ReasonCategory;
  severity: number;
  label: string;
  publicLabel?: string;
  requiresEvidence: boolean;
  blocksProgress: boolean;
  active: boolean;
  reason: string;
}

export interface ReasonView extends Versioned {
  code: string;
  revision: number;
  category: ReasonCategory;
  severity: number;
  label: string;
  publicLabel?: string;
  requiresEvidence: boolean;
  blocksProgress: boolean;
  active: boolean;
}

export type SlaMode = 'business' | 'elapsed';

export interface SlaPolicyInput {
  code: string;
  calendarId: Id;
  minutes: number;
  mode: SlaMode;
  alertMinutes: number;
  pauseCodes: string[];
  effectiveAt: Timestamp;
}

export interface SlaPolicyView extends Versioned, SlaPolicyInput {
  revision: number;
  status: VersionStatus;
}
