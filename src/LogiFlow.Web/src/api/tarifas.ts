import { request, type Query } from './http';
import type { Id, Page } from './types';
import type { ListQuery } from './endpoints';
import type { VolumeInput } from './cadastros-types';

/**
 * PK-05 · cliente tipado do M07 (tabelas de preço, simulação e ajustes). Dinheiro e decimais trafegam como string com
 * ponto. Criação de rascunho por PUT com UUID proposto e `If-None-Match: *`; edição e publicação usam `If-Match`.
 */

export type TariffStatus = 'draft' | 'published';
export type TariffSituation = 'draft' | 'scheduled' | 'current' | 'expired';

export interface TariffBand {
  fromKg: string;
  toKg?: string | null;
  base: string;
  minimum: string;
  allowanceKg: string;
  ratePerKg: string;
}

export interface TariffExtra {
  code: string;
  label: string;
  amount: string;
}

export interface TariffInput {
  name: string;
  serviceId: Id;
  branchId?: Id | null;
  clientId?: Id | null;
  areaId?: Id | null;
  from: string;
  until?: string | null;
  volumetricFactor: string;
  bands: TariffBand[];
  extras: TariffExtra[];
}

export interface TariffView extends Omit<TariffInput, 'branchId' | 'clientId' | 'areaId' | 'until'> {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  serviceCode: string;
  branchId: Id | null;
  clientId: Id | null;
  areaId: Id | null;
  until: string | null;
  status: TariffStatus;
  revision: number;
  situation: TariffSituation;
  publishedAt: string | null;
  publishReason: string | null;
}

export interface MoneyPart {
  kind: 'base' | 'excess' | 'minimum' | 'extra' | 'explicit' | 'adjustment' | string;
  label: string;
  amount: string;
  code?: string | null;
}

export interface QuoteInput {
  serviceId: Id;
  clientId: Id;
  branchId: Id;
  areaId?: Id;
  volumes: VolumeInput[];
  extraCodes: string[];
}

export interface QuoteView {
  id: Id;
  tariffId: Id;
  parts: MoneyPart[];
  actualKg: string;
  billableKg: string;
  cubicM: string;
  total: string;
  expiresAt: string;
  volumetricKg: string;
  tariff: {
    id: Id;
    name: string;
    revision: number;
    serviceCode: string;
    branchId: Id | null;
    clientId: Id | null;
    areaId: Id | null;
    from: string;
    until: string | null;
    volumetricFactor: string;
  };
  band: { index: number; fromKg: string; toKg: string | null; base: string; minimum: string; allowanceKg: string; ratePerKg: string };
  availableExtras: TariffExtra[];
}

export interface ChargeView {
  id: Id;
  version: number;
  createdAt: string;
  updatedAt: string;
  branchId: Id;
  clientId: Id;
  shipmentId: Id | null;
  pickupId: Id | null;
  sourceId: Id;
  kind: string;
  amount: string;
  competence: string;
  status: string;
  previousId: Id | null;
  reason: string;
  createdBy: Id | null;
}

export interface PriceSnapshotView {
  id: Id;
  shipmentId: Id;
  branchId: Id;
  clientId: Id;
  serviceId: Id;
  serviceCode: string;
  tariffId: Id | null;
  tariffRevision: number | null;
  quoteId: Id | null;
  parts: MoneyPart[];
  actualKg: string;
  billableKg: string;
  cubicM: string;
  total: string;
  acceptedAt: string;
  explicitReason: string | null;
}

export interface ShipmentPriceView {
  shipmentId: Id;
  shipmentVersion: number;
  invoiced: boolean;
  snapshot: PriceSnapshotView;
  adjustments: ChargeView[];
  currentTotal: string;
}

export interface TariffFilter extends ListQuery {
  serviceId?: Id;
  clientId?: Id;
  branchId?: Id;
  status?: TariffStatus | TariffSituation;
}

const enc = encodeURIComponent;

export const tariffsApi = {
  /** EP-07-01 */
  list: (f: TariffFilter, signal?: AbortSignal) => request<Page<TariffView>>('/admin/tarifas', { query: f as Query, signal }),
  /** EP-07-02 */
  get: (id: Id, signal?: AbortSignal) => request<TariffView>(`/admin/tarifas/${enc(id)}`, { signal }),
  /** EP-07-03: rascunho novo (version indefinida → If-None-Match: *) ou edição do rascunho (If-Match). */
  save: (id: Id, version: number | undefined, body: TariffInput) =>
    request<TariffView>(`/admin/tarifas/${enc(id)}`, { method: 'PUT', body, ...(version === undefined ? { createOnly: true } : { ifMatch: version }) }),
  /** EP-07-04: publicação (aprovação) com motivo; Idempotency-Key gerada pelo cliente HTTP. */
  publish: (id: Id, version: number, reason: string) =>
    request<TariffView>(`/admin/tarifas/${enc(id)}/publicar`, { method: 'POST', body: { reason }, ifMatch: version }),
};

export const pricingApi = {
  /** EP-07-05 */
  quote: (body: QuoteInput) => request<QuoteView>('/admin/cotacoes', { method: 'POST', body }),
  /** Leitura de apoio do TL-07-02 (preço capturado e ajustes da encomenda). */
  shipmentPrice: (shipmentId: Id, signal?: AbortSignal) => request<ShipmentPriceView>(`/admin/encomendas/${enc(shipmentId)}/preco`, { signal }),
  /** EP-07-06: If-Match da encomenda; a chave de idempotência é mantida pelo formulário para repetir com segurança. */
  adjust: (shipmentId: Id, shipmentVersion: number, delta: string, reason: string, idempotencyKey: string) =>
    request<ChargeView>(`/admin/encomendas/${enc(shipmentId)}/ajustes-de-preco`, {
      method: 'POST',
      body: { delta, reason },
      ifMatch: shipmentVersion,
      idempotencyKey,
    }),
};
