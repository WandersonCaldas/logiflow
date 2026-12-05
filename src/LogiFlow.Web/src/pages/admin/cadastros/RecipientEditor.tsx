import { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import type { AddressEntry, BookRecipientInput, RecipientView } from '../../../api/cadastros-types';
import type { Id } from '../../../api/types';
import { isStale } from '../../../api/problem';
import { Button } from '../../../components/Button';
import { Dialog } from '../../../components/Dialog';
import { Checkbox, ErrorSummary, TextField } from '../../../components/form';
import { useToast } from '../../../components/toast';
import { useFormErrors } from '../../../lib/useFormErrors';
import { uuidv4 } from '../../../lib/uuid';
import { MutationError } from '../../shared/common';
import { AddressFieldset, addressLabels, checkAddress, EMAIL, emptyAddr, isE164, normalizePhone, toAddress } from './shared';

const MAX_ADDRESSES = 20;

function fieldsFor(n: number): string[] {
  const out = ['name', 'externalRef', 'phone', 'email', 'addresses', 'defaultAddressId'];
  for (let i = 0; i < n; i++) out.push(`addresses.${i}.label`, ...Object.keys(addressLabels(`addresses.${i}.address`)));
  return out;
}

function labelsFor(n: number): Record<string, string> {
  const l: Record<string, string> = {
    name: 'Nome',
    externalRef: 'Referência externa',
    phone: 'Telefone',
    email: 'E-mail',
    addresses: 'Endereços',
    defaultAddressId: 'Endereço padrão',
  };
  for (let i = 0; i < n; i++) Object.assign(l, { [`addresses.${i}.label`]: `Endereço ${i + 1}: rótulo` }, addressLabels(`addresses.${i}.address`, `Endereço ${i + 1}`));
  return l;
}

/** RN-04-02: ao menos um endereço; o padrão precisa existir e estar ativo; contatos em formato válido. */
export function validateRecipient(form: BookRecipientInput): Record<string, string> {
  const e: Record<string, string> = {};
  if (!form.name.trim()) e.name = 'Informe o nome.';
  if (form.phone?.trim() && !isE164(form.phone)) e.phone = 'Use o formato internacional, por exemplo +5511912345678.';
  if (form.email?.trim() && !EMAIL.test(form.email.trim())) e.email = 'Informe um e-mail válido.';
  if (form.addresses.length === 0) e.addresses = 'Cadastre ao menos um endereço.';
  form.addresses.forEach((a, i) => {
    if (!a.label.trim()) e[`addresses.${i}.label`] = 'Informe o rótulo do endereço.';
    Object.assign(e, checkAddress(a.address, `addresses.${i}.address`));
  });
  const def = form.addresses.find((a) => a.id === form.defaultAddressId);
  if (form.addresses.length > 0) {
    if (!def) e.defaultAddressId = 'Escolha o endereço padrão.';
    else if (!def.active) e.defaultAddressId = 'O endereço padrão precisa estar ativo.';
  }
  return e;
}

function newEntry(label = 'Principal'): AddressEntry {
  return { id: uuidv4(), label, address: emptyAddr, active: true };
}

function initial(r?: RecipientView): BookRecipientInput {
  if (r) {
    return { name: r.name, externalRef: r.externalRef, phone: r.phone, email: r.email, addresses: r.addresses, defaultAddressId: r.defaultAddressId, active: r.active };
  }
  const first = newEntry();
  return { name: '', addresses: [first], defaultAddressId: first.id, active: true };
}

/**
 * Editor de destinatário com múltiplos endereços (TL-04-02 e agenda do cliente TL-04-03). O mesmo componente atende
 * a administração (com cliente escolhido) e o portal do cliente.
 */
export function RecipientEditor({
  recipient,
  onClose,
  save,
  invalidate,
  clientLabel,
}: {
  recipient?: RecipientView;
  onClose: () => void;
  save: (id: Id, version: number | undefined, body: BookRecipientInput) => Promise<RecipientView>;
  invalidate: readonly unknown[];
  clientLabel?: string;
}) {
  const isNew = !recipient;
  const qc = useQueryClient();
  const toast = useToast();
  const [id] = useState(() => recipient?.id ?? uuidv4());
  const [form, setForm] = useState<BookRecipientInput>(() => initial(recipient));
  const known = fieldsFor(form.addresses.length);
  const errors = useFormErrors('destinatario', known);
  const m = useMutation({
    mutationFn: () =>
      save(id, recipient?.version, {
        ...form,
        name: form.name.trim(),
        externalRef: form.externalRef?.trim() || undefined,
        phone: form.phone?.trim() ? normalizePhone(form.phone) : undefined,
        email: form.email?.trim() || undefined,
        addresses: form.addresses.map((a) => ({ ...a, label: a.label.trim(), address: toAddress(a.address) })),
      }),
    onSuccess: () => {
      void qc.invalidateQueries({ queryKey: invalidate });
      toast.success(isNew ? 'Destinatário cadastrado.' : 'Destinatário salvo.');
      onClose();
    },
    onError: (e) => (isStale(e) ? errors.clear() : errors.fromError(e)),
  });
  const submit = () => {
    if (errors.setLocal(validateRecipient(form))) m.mutate();
  };
  const setEntry = (i: number, patch: Partial<AddressEntry>) =>
    setForm({ ...form, addresses: form.addresses.map((a, j) => (j === i ? { ...a, ...patch } : a)) });
  const removeEntry = (i: number) => {
    const removed = form.addresses[i];
    const addresses = form.addresses.filter((_, j) => j !== i);
    setForm({ ...form, addresses, defaultAddressId: removed?.id === form.defaultAddressId ? (addresses.find((a) => a.active)?.id ?? '') : form.defaultAddressId });
  };
  const persisted = new Set(recipient?.addresses.map((a) => a.id));
  return (
    <Dialog
      open
      onClose={onClose}
      variant="wide"
      title={isNew ? 'Novo destinatário' : `Editar destinatário ${recipient.name}`}
      description={clientLabel ? `Cliente: ${clientLabel}` : undefined}
      busy={m.isPending}
      footer={
        <>
          <Button variant="secondary" onClick={onClose} disabled={m.isPending}>
            Cancelar
          </Button>
          <Button variant="primary" onClick={submit} loading={m.isPending}>
            {isNew ? 'Cadastrar destinatário' : 'Salvar'}
          </Button>
        </>
      }
    >
      <form className="lf-stack" noValidate onSubmit={(e) => { e.preventDefault(); submit(); }}>
        <ErrorSummary formId={errors.formId} fields={errors.fields} general={errors.general} labels={labelsFor(form.addresses.length)} />
        <MutationError error={isStale(m.error) ? m.error : null} onReload={() => { m.reset(); void qc.invalidateQueries({ queryKey: invalidate }); onClose(); }} />
        <fieldset className="lf-form-section">
          <legend>Contato</legend>
          <div className="lf-stack">
          <div className="lf-grid-2">
            <TextField id={errors.id('name')} label="Nome" required maxLength={200} value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} error={errors.error('name')} />
            <TextField id={errors.id('externalRef')} label="Referência externa" hint="Código do destinatário no sistema do cliente (opcional)." maxLength={80} value={form.externalRef ?? ''} onChange={(e) => setForm({ ...form, externalRef: e.target.value })} error={errors.error('externalRef')} />
            <TextField id={errors.id('phone')} label="Telefone" type="tel" hint="Formato internacional, por exemplo +5511912345678." maxLength={20} value={form.phone ?? ''} onChange={(e) => setForm({ ...form, phone: e.target.value })} error={errors.error('phone')} />
            <TextField id={errors.id('email')} label="E-mail" type="email" maxLength={254} value={form.email ?? ''} onChange={(e) => setForm({ ...form, email: e.target.value })} error={errors.error('email')} />
          </div>
          <Checkbox label="Destinatário ativo" hint="Inativo não aparece para novos pedidos; o histórico permanece." checked={form.active} onChange={(e) => setForm({ ...form, active: e.target.checked })} />
          </div>
        </fieldset>
        <fieldset className="lf-form-section" id={errors.id('addresses')} tabIndex={-1}>
          <legend>Endereços</legend>
          {errors.error('addresses') ? <p className="lf-field-error">{errors.error('addresses')}</p> : null}
          {errors.error('defaultAddressId') ? (
            <p className="lf-field-error" id={errors.id('defaultAddressId')} tabIndex={-1}>
              {errors.error('defaultAddressId')}
            </p>
          ) : null}
          <div className="lf-stack">
            {form.addresses.map((a, i) => (
              <section key={a.id} className={`lf-entry${a.active ? '' : ' lf-entry--inactive'}`} aria-label={`Endereço ${i + 1}: ${a.label || 'sem rótulo'}`}>
                <div className="lf-entry-head">
                  <label className="lf-check">
                    <input
                      type="radio"
                      name="destinatario-padrao"
                      checked={form.defaultAddressId === a.id}
                      disabled={!a.active}
                      onChange={() => setForm({ ...form, defaultAddressId: a.id })}
                    />
                    <span>Endereço padrão</span>
                  </label>
                  <span className="lf-row-actions">
                    <Checkbox label="Ativo" checked={a.active} onChange={(e) => setEntry(i, { active: e.target.checked })} />
                    {!persisted.has(a.id) && form.addresses.length > 1 ? (
                      <Button size="sm" variant="ghost" onClick={() => removeEntry(i)}>
                        Remover<span className="lf-visually-hidden"> endereço {i + 1}</span>
                      </Button>
                    ) : null}
                  </span>
                </div>
                <TextField id={errors.id(`addresses.${i}.label`)} label="Rótulo" required hint="Ex.: Loja, Depósito, Residência." maxLength={60} value={a.label} onChange={(e) => setEntry(i, { label: e.target.value })} error={errors.error(`addresses.${i}.label`)} />
                <AddressFieldset prefix={`addresses.${i}.address`} legend={`Endereço ${i + 1}`} value={a.address} onChange={(address) => setEntry(i, { address })} errors={errors} />
              </section>
            ))}
          </div>
          {form.addresses.length < MAX_ADDRESSES ? (
            <div>
              <Button size="sm" variant="secondary" onClick={() => setForm({ ...form, addresses: [...form.addresses, newEntry('')] })}>
                Adicionar endereço
              </Button>
            </div>
          ) : null}
          <p className="lf-hint">Endereços já salvos não são excluídos: inative-os para preservar o histórico dos pedidos.</p>
        </fieldset>
        <button type="submit" hidden />
      </form>
    </Dialog>
  );
}
