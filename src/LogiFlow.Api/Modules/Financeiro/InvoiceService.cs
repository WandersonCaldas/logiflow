using System.Globalization;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>
/// M21 · encargos (EP-21-01), faturas (EP-21-02..06, 16, 17), livro financeiro (EP-21-07..10), contas a receber
/// (EP-21-11) e área financeira do cliente (EP-21-12..15). Emissão congela itens, total, vencimento, número e documento;
/// ajustes e estornos são lançamentos compensatórios decididos por outra pessoa (RN-21-02/03, D07).
/// </summary>
public sealed class InvoiceService(FinanceKit kit, BillingSync sync, JobService jobs, OutboxPublisher outbox, ObjectStorage storage)
{
    private AppDbContext Db => kit.Db;

    public const string FilePurpose = "finance";
    public const string FileOwner = "invoice";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static readonly IReadOnlySet<string> Methods =
        new HashSet<string>(["pix", "boleto", "transferencia", "dinheiro", "cartao", "outro"], StringComparer.Ordinal);

    // ================================================================================================ EP-21-01 · encargos

    private static readonly Dictionary<string, Expression<Func<Charge, object>>> ChargeSort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["competence"] = c => c.Competence, ["amount"] = c => c.Amount, ["status"] = c => c.Status,
        ["kind"] = c => c.Kind,
    };

    private Expression<Func<Charge, BillingChargeView>> ChargeProjection()
    {
        var db = Db;
        return c => new BillingChargeView(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.BranchId, c.ClientId, c.ShipmentId, c.PickupId, c.SourceId, c.Kind,
            c.Amount.ToString(), c.Competence, c.Status, c.PreviousId, c.Description, c.Reason, c.PendingReason, c.InvoiceId, c.OccurredAt,
            c.ShipmentId != null
                ? db.Shipments.Where(s => s.TenantId == c.TenantId && s.Id == c.ShipmentId).Select(s => s.Ref).FirstOrDefault()
                : db.Pickups.Where(p => p.TenantId == c.TenantId && p.Id == c.PickupId).Select(p => p.Ref).FirstOrDefault());
    }

    private static BillingChargeView Normalize(BillingChargeView v) => v with { Amount = FinanceRules.Text(decimal.Parse(v.Amount, CultureInfo.InvariantCulture)) };

    public async Task<Page<BillingChargeView>> ListChargesAsync(PageQuery page, Guid? branchId, Guid? clientId, DateOnly? from, DateOnly? to,
        string? status, string? type, CancellationToken ct)
    {
        var q = page.Validate(ChargeSort.Keys);
        FinanceKit.CheckRange(from, to);
        if (status is not null && !ChargeStates.All.Contains(status)) throw Errors.Field("/query/status", "invalido", "Estado de encargo inválido.");
        if (type is not null && !ChargeKinds.All.Contains(type)) throw Errors.Field("/query/type", "invalido", "Tipo de encargo inválido.");
        var tenant = kit.Tenant;
        var query = Db.Charges.AsNoTracking().Where(c => c.TenantId == tenant);
        if (branchId is { } b) query = query.Where(c => c.BranchId == b);
        if (clientId is { } cl) query = query.Where(c => c.ClientId == cl);
        if (from is { } f) query = query.Where(c => c.Competence >= f);
        if (to is { } t) query = query.Where(c => c.Competence < t);
        if (status is not null) query = query.Where(c => c.Status == status);
        if (type is not null) query = query.Where(c => c.Kind == type);
        if (q is not null)
        {
            var like = Cadastros.CadastroKit.Like(q);
            query = query.Where(c => EF.Functions.ILike(c.Description, like));
        }
        var result = await query.ToPageAsync(page, ChargeSort, c => c.Id, ChargeProjection(), "-competence", ct);
        return result with { Items = result.Items.Select(Normalize).ToList() };
    }

    /// <summary>TL-21-01 · reavalia encomendas e coletas do recorte (frete, coleta, ajustes, comissões). Idempotente.</summary>
    public async Task<ChargeSyncResult> SyncAsync(ChargeSyncInput input, CancellationToken ct)
    {
        if (input.BranchId is { } b && !kit.InScope(b)) throw Errors.NotFound();
        var branches = kit.Ops.Global ? null : kit.Ops.Branches;
        var (ships, picks, counts) = await sync.ScopeAsync(Db, kit.Tenant, input.BranchId, input.ClientId, branches, 2000, ct);
        kit.Audit.Record("faturamento.sync", "charge", null,
            [new FieldChange("created", null, counts.Created.ToString(CultureInfo.InvariantCulture)),
             new FieldChange("updated", null, counts.Updated.ToString(CultureInfo.InvariantCulture))], branchId: input.BranchId, clientId: input.ClientId);
        await kit.SaveAsync(ct);
        return new ChargeSyncResult(ships, picks, counts.Created, counts.Updated);
    }

    // ================================================================================================ leituras de fatura

    private static readonly Dictionary<string, Expression<Func<Invoice, object>>> InvoiceSort = new()
    {
        ["createdAt"] = i => i.CreatedAt, ["number"] = i => i.Number!, ["dueDate"] = i => i.DueDate, ["billedTotal"] = i => i.BilledTotal,
        ["balance"] = i => i.Balance, ["status"] = i => i.Status, ["issuedAt"] = i => i.IssuedAt!, ["period"] = i => i.PeriodFrom,
    };

    private sealed record InvoiceRow(
        Guid Id, long Version, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, Guid BranchId, Guid ClientId, string? Number, DateOnly PeriodFrom,
        DateOnly PeriodTo, DateOnly DueDate, DateTimeOffset? IssuedAt, string Status, decimal BilledTotal, decimal Balance, string? ClientName,
        string? BranchCode, DateTimeOffset? LastPaymentAt);

    private Expression<Func<Invoice, InvoiceRow>> RowProjection()
    {
        var db = Db;
        return i => new InvoiceRow(i.Id, i.Version, i.CreatedAt, i.UpdatedAt, i.BranchId, i.ClientId, i.Number, i.PeriodFrom, i.PeriodTo, i.DueDate,
            i.IssuedAt, i.Status, i.BilledTotal, i.Balance,
            db.Clients.Where(c => c.TenantId == i.TenantId && c.Id == i.ClientId).Select(c => c.Name).FirstOrDefault(),
            db.Branches.Where(b => b.TenantId == i.TenantId && b.Id == i.BranchId).Select(b => b.Code).FirstOrDefault(), i.LastPaymentAt);
    }

    private InvoiceView View(InvoiceRow r, Dictionary<Guid, string> zones) => new(r.Id, r.Version, r.CreatedAt, r.UpdatedAt, r.BranchId, r.ClientId,
        r.Number, new DateRangeView(r.PeriodFrom, r.PeriodTo), r.DueDate, r.IssuedAt, r.Status, FinanceRules.Text(r.BilledTotal),
        FinanceRules.Text(r.Balance), FinanceRules.Overdue(r.Status, r.Balance, r.DueDate, kit.Today(zones, r.BranchId)), r.ClientName, r.BranchCode,
        r.LastPaymentAt);

    private static void CheckInvoiceStatus(string? status)
    {
        if (status is not null && status != "overdue" && !InvoiceStates.All.Contains(status))
            throw Errors.Field("/query/status", "invalido", "Estado de fatura inválido.");
    }

    /// <summary>EP-21-02 · período pela competência (sobreposição com o período da fatura); status inclui o marcador overdue.</summary>
    public async Task<Page<InvoiceView>> ListAsync(PageQuery page, Guid? branchId, Guid? clientId, DateOnly? from, DateOnly? to, string? status,
        CancellationToken ct)
    {
        var q = page.Validate(InvoiceSort.Keys);
        FinanceKit.CheckRange(from, to);
        CheckInvoiceStatus(status);
        var tenant = kit.Tenant;
        var query = Db.Invoices.AsNoTracking().Where(i => i.TenantId == tenant);
        if (branchId is { } b) query = query.Where(i => i.BranchId == b);
        if (clientId is { } c) query = query.Where(i => i.ClientId == c);
        if (from is { } f) query = query.Where(i => i.PeriodTo > f);
        if (to is { } t) query = query.Where(i => i.PeriodFrom < t);
        var today = kit.OperationToday;
        if (status == "overdue") query = query.Where(i => (i.Status == InvoiceStates.Issued || i.Status == InvoiceStates.PartiallyPaid) && i.Balance > 0 && i.DueDate < today);
        else if (status is not null) query = query.Where(i => i.Status == status);
        if (q is not null)
        {
            var like = Cadastros.CadastroKit.Like(q);
            query = query.Where(i => i.Number != null && EF.Functions.ILike(i.Number, like));
        }
        var rows = await query.ToPageAsync(page, InvoiceSort, i => i.Id, RowProjection(), "-createdAt", ct);
        var zones = await kit.TimezonesAsync(ct);
        return new Page<InvoiceView>(rows.Items.Select(r => View(r, zones)).ToList(), rows.PageNumber, rows.PageSize, rows.Total);
    }

    private async Task<Invoice> LoadAsync(Guid id, bool track, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var q = track ? Db.Invoices : Db.Invoices.AsNoTracking();
        var inv = await q.SingleOrDefaultAsync(i => i.TenantId == tenant && i.Id == id, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(inv.BranchId)) throw Errors.NotFound();
        return inv;
    }

    /// <summary>Carrega e trava a fatura (lock transacional por fatura) para comandos.</summary>
    private async Task<Invoice> LockedAsync(Guid id, CancellationToken ct)
    {
        await kit.LockAsync("invoice:" + id, ct);
        var inv = await LoadAsync(id, true, ct);
        await Db.Entry(inv).ReloadAsync(ct);
        return inv;
    }

    private static LedgerView ToLedgerView(LedgerEntry e, decimal? reversible) => new(e.Id, e.InvoiceId, e.Kind, FinanceRules.Text(e.Amount), e.OccurredAt,
        e.Method, e.ExternalRef, e.PreviousId, e.Status, e.Reason, e.DocumentRef, e.FileId, e.ProposerId, e.ApproverId, e.DecidedAt, e.DecisionReason, e.ChargeId,
        reversible is { } r ? FinanceRules.Text(r) : null);

    public static AdjustmentView ToAdjustmentView(LedgerEntry e) => new(e.Id, e.Version, e.CreatedAt, e.UpdatedAt, e.InvoiceId, e.Kind,
        FinanceRules.Text(e.Amount), e.OccurredAt, e.PreviousId, e.Reason, e.Status, e.ProposerId, e.ApproverId, e.ChargeId, e.DocumentRef, e.DecisionReason,
        e.DecidedAt);

    private static List<FinanceRules.Entry> Approved(IEnumerable<LedgerEntry> entries) =>
        entries.Where(e => e.Status == LedgerStates.Approved).Select(e => new FinanceRules.Entry(e.Kind, e.Amount)).ToList();

    /// <summary>Saldo restante estornável de um recebimento (aprovados e propostos contam).</summary>
    private static decimal Reversible(LedgerEntry payment, IEnumerable<LedgerEntry> entries) =>
        payment.Amount - entries.Where(x => x.Kind == LedgerKinds.PaymentReversal && x.PreviousId == payment.Id && x.Status != LedgerStates.Rejected).Sum(x => x.Amount);

    public async Task<InvoiceDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var inv = await LoadAsync(id, false, ct);
        var tenant = kit.Tenant;
        var row = await Db.Invoices.AsNoTracking().Where(i => i.TenantId == tenant && i.Id == id).Select(RowProjection()).SingleAsync(ct);
        var zones = await kit.TimezonesAsync(ct);
        var v = View(row, zones);
        var items = await (from it in Db.InvoiceItems.AsNoTracking()
                           join c in Db.Charges.AsNoTracking() on new { it.TenantId, Id = it.ChargeId } equals new { c.TenantId, c.Id }
                           where it.TenantId == tenant && it.InvoiceId == id
                           orderby c.Competence, it.CreatedAt, it.Id
                           select new { it.Id, it.ChargeId, it.Amount, it.Description, c.Kind, c.Competence, c.ShipmentId, c.PickupId }).ToListAsync(ct);
        var shipmentIds = items.Where(i => i.ShipmentId != null).Select(i => i.ShipmentId!.Value).Distinct().ToList();
        var refs = await Db.Shipments.AsNoTracking().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Ref, ct);
        var entries = await Db.Ledger.AsNoTracking().Where(e => e.TenantId == tenant && e.InvoiceId == id).OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt)
            .ToListAsync(ct);
        var approved = Approved(entries);
        var due = FinanceRules.Due(inv.BilledTotal, approved);
        var net = FinanceRules.NetPayments(approved);
        var deps = new List<CancelDependency>();
        if (InvoiceStates.Open.Contains(inv.Status) || inv.Status == InvoiceStates.Paid)
        {
            if (net > 0) deps.Add(new CancelDependency("payments", "Recebimentos a estornar antes do cancelamento", FinanceRules.Text(net)));
            if (due > 0) deps.Add(new CancelDependency("credit", "Crédito integral a aprovar antes do cancelamento", FinanceRules.Text(due)));
            var proposed = entries.Count(e => e.Status == LedgerStates.Proposed);
            if (proposed > 0) deps.Add(new CancelDependency("proposals", $"{proposed} proposta(s) aguardando decisão", null));
        }
        return new InvoiceDetail(v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.BranchId, v.ClientId, v.Number, v.Period, v.DueDate, v.IssuedAt, v.Status,
            v.BilledTotal, v.Balance, v.Overdue, v.ClientName, v.BranchCode, v.LastPaymentAt,
            items.Select(i => new InvoiceItemView(i.Id, i.ChargeId, FinanceRules.Text(i.Amount), i.Description, i.Kind, i.Competence,
                i.ShipmentId is { } sid ? refs.GetValueOrDefault(sid) : null)).ToList(),
            entries.Where(e => e.Status != LedgerStates.Proposed)
                .Select(e => ToLedgerView(e, e.Kind == LedgerKinds.Payment && e.Status == LedgerStates.Approved ? Reversible(e, entries) : null)).ToList(),
            entries.Where(e => e.Status == LedgerStates.Proposed).Select(ToAdjustmentView).ToList(),
            inv.FileId is not null, inv.DocumentVersion, FinanceRules.Text(due), FinanceRules.Text(net), deps, inv.CancelReason);
    }

    // ================================================================================================ rascunho

    /// <summary>Encargos selecionados para o rascunho, reavaliados na origem e validados (RN-21-02).</summary>
    private async Task<List<Charge>> SelectChargesAsync(List<Guid> ids, Guid branchId, Guid clientId, DateOnly from, DateOnly to, Guid? invoiceId,
        CancellationToken ct)
    {
        if (ids.Count == 0) throw Errors.Field("/chargeIds", "obrigatorio", "Selecione ao menos um encargo.");
        if (ids.Count > 1000) throw Errors.Field("/chargeIds", "limite", "Use até 1000 encargos por fatura.");
        if (ids.Distinct().Count() != ids.Count) throw Errors.Field("/chargeIds", "duplicado", "Encargo repetido na seleção.");
        var tenant = kit.Tenant;
        var sources = await Db.Charges.AsNoTracking().Where(c => c.TenantId == tenant && ids.Contains(c.Id))
            .Select(c => new { c.ShipmentId, c.PickupId }).ToListAsync(ct);
        foreach (var sid in sources.Where(s => s.ShipmentId != null).Select(s => s.ShipmentId!.Value).Distinct())
            await sync.ShipmentAsync(Db, tenant, sid, ct);
        foreach (var pid in sources.Where(s => s.ShipmentId == null && s.PickupId != null).Select(s => s.PickupId!.Value).Distinct())
            await sync.PickupAsync(Db, tenant, pid, ct);
        await kit.SaveAsync(ct);
        var charges = await Db.Charges.Where(c => c.TenantId == tenant && ids.Contains(c.Id)).ToListAsync(ct);
        if (charges.Count != ids.Count) throw Errors.Field("/chargeIds", "inexistente", "Encargo inexistente ou fora do seu alcance.");
        var errors = new List<FieldError>();
        for (var i = 0; i < ids.Count; i++)
        {
            var c = charges.Single(x => x.Id == ids[i]);
            if (c.BranchId != branchId || c.ClientId != clientId)
                errors.Add(new FieldError($"/chargeIds/{i}", "outro-escopo", "O encargo é de outra filial ou cliente."));
            else if (c.Competence < from || c.Competence >= to)
                errors.Add(new FieldError($"/chargeIds/{i}", "fora-periodo", "A competência do encargo está fora do período."));
            else if (c.Status != ChargeStates.Eligible)
                errors.Add(new FieldError($"/chargeIds/{i}", "nao-elegivel", c.Status == ChargeStates.Pending
                    ? "O encargo está pendente (aguardando desfecho ou revisão)." : "O encargo não está elegível."));
            else if (c.InvoiceId is { } other && other != invoiceId)
                errors.Add(new FieldError($"/chargeIds/{i}", "em-outra-fatura", "O encargo já está em outra fatura."));
        }
        if (errors.Count > 0) throw new ProblemException(422, "REGRA_VIOLADA", "Revise os encargos selecionados.", errors);
        return charges;
    }

    private static void CheckDue(DateOnly due, DateOnly from)
    {
        if (due < from) throw Errors.Field("/dueDate", "invalido", "O vencimento não pode ser anterior ao início do período.");
    }

    /// <summary>EP-21-04 · cria o rascunho (um por filial, cliente e período exato) com os encargos elegíveis selecionados.</summary>
    public async Task<Guid> CreateDraftAsync(InvoiceCreateInput input, CancellationToken ct)
    {
        var branchId = input.BranchId!.Value;
        var clientId = input.ClientId!.Value;
        var (from, to) = FinanceKit.Period("/period", input.Period);
        var due = input.DueDate!.Value;
        CheckDue(due, from);
        if (!kit.InScope(branchId)) throw Errors.NotFound();
        var tenant = kit.Tenant;
        if (!await Db.Branches.AsNoTracking().AnyAsync(b => b.TenantId == tenant && b.Id == branchId, ct)) throw Errors.Field("/branchId", "inexistente", "Filial inexistente.");
        if (!await Db.Clients.AsNoTracking().AnyAsync(c => c.TenantId == tenant && c.Id == clientId, ct)) throw Errors.Field("/clientId", "inexistente", "Cliente inexistente.");
        await kit.LockAsync($"invoice-scope:{branchId}:{clientId}", ct);
        var charges = await SelectChargesAsync(input.ChargeIds ?? [], branchId, clientId, from, to, null, ct);
        var total = FinanceRules.Money(charges.Sum(c => c.Amount));
        if (total < 0) throw Errors.Rule("O total do rascunho não pode ser negativo; inclua o encargo original junto do ajuste.");
        var inv = new Invoice
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branchId, ClientId = clientId, PeriodFrom = from, PeriodTo = to, DueDate = due,
            Status = InvoiceStates.Draft, BilledTotal = total, Balance = total,
        };
        Db.Invoices.Add(inv);
        var now = kit.Now;
        foreach (var c in charges)
        {
            Db.InvoiceItems.Add(new InvoiceItem
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = branchId, ClientId = clientId, InvoiceId = inv.Id, ChargeId = c.Id, Amount = c.Amount,
                Description = c.Description, CreatedAt = now,
            });
            c.InvoiceId = inv.Id;
        }
        kit.Audit.Record("faturamento.create", "invoice", inv.Id,
        [
            new FieldChange("period", null, $"{from:yyyy-MM-dd}/{to:yyyy-MM-dd}"), new FieldChange("items", null, charges.Count.ToString(CultureInfo.InvariantCulture)),
            new FieldChange("total", null, FinanceRules.Text(total)),
        ], branchId: branchId, clientId: clientId);
        await kit.SaveAsync(ct);
        return inv.Id;
    }

    private static void RequireDraft(Invoice inv)
    {
        if (inv.Status != InvoiceStates.Draft) throw Errors.State("Somente rascunho pode ser alterado; fatura emitida usa lançamento compensatório.");
    }

    /// <summary>EP-21-16 · vencimento e/ou seleção de encargos do rascunho (If-Match).</summary>
    public async Task<Guid> PatchAsync(Guid id, long version, InvoicePatchInput input, CancellationToken ct)
    {
        if (input.DueDate is null && input.ChargeIds is null) throw Errors.Invalid("Informe ao menos um campo.", new FieldError("/", "vazio", "Informe dueDate ou chargeIds."));
        var inv = await LockedAsync(id, ct);
        OpsKit.RequireVersion(inv.Version, version);
        RequireDraft(inv);
        var changes = new List<FieldChange>();
        if (input.DueDate is { } due)
        {
            CheckDue(due, inv.PeriodFrom);
            if (due != inv.DueDate) changes.Add(new FieldChange("dueDate", inv.DueDate.ToString("yyyy-MM-dd"), due.ToString("yyyy-MM-dd")));
            inv.DueDate = due;
        }
        if (input.ChargeIds is { } ids)
        {
            var tenant = kit.Tenant;
            var charges = await SelectChargesAsync(ids, inv.BranchId, inv.ClientId, inv.PeriodFrom, inv.PeriodTo, inv.Id, ct);
            var items = await Db.InvoiceItems.Where(i => i.TenantId == tenant && i.InvoiceId == inv.Id).ToListAsync(ct);
            foreach (var item in items.Where(i => !ids.Contains(i.ChargeId)).ToList())
            {
                Db.InvoiceItems.Remove(item);
                var c = await Db.Charges.SingleAsync(x => x.TenantId == tenant && x.Id == item.ChargeId, ct);
                c.InvoiceId = null;
            }
            // Remoções antes das inclusões (UQ do encargo).
            await kit.SaveAsync(ct);
            var now = kit.Now;
            foreach (var c in charges.Where(c => items.All(i => i.ChargeId != c.Id)))
            {
                Db.InvoiceItems.Add(new InvoiceItem
                {
                    Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = inv.BranchId, ClientId = inv.ClientId, InvoiceId = inv.Id, ChargeId = c.Id,
                    Amount = c.Amount, Description = c.Description, CreatedAt = now,
                });
                c.InvoiceId = inv.Id;
            }
            var total = FinanceRules.Money(charges.Sum(c => c.Amount));
            if (total < 0) throw Errors.Rule("O total do rascunho não pode ser negativo; inclua o encargo original junto do ajuste.");
            changes.Add(new FieldChange("items", items.Count.ToString(CultureInfo.InvariantCulture), charges.Count.ToString(CultureInfo.InvariantCulture)));
            changes.Add(new FieldChange("total", FinanceRules.Text(inv.BilledTotal), FinanceRules.Text(total)));
            inv.BilledTotal = total;
            inv.Balance = total;
        }
        inv.UpdatedAt = kit.Now;
        kit.Audit.Record("faturamento.update", "invoice", inv.Id, changes, branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return inv.Id;
    }

    /// <summary>EP-21-17 · descarta o rascunho e libera os encargos (If-Match, motivo).</summary>
    public async Task<Guid> DiscardAsync(Guid id, long version, DiscardInput input, CancellationToken ct)
    {
        var reason = FinanceKit.Reason("/reason", input.Reason);
        var inv = await LockedAsync(id, ct);
        OpsKit.RequireVersion(inv.Version, version);
        RequireDraft(inv);
        var tenant = kit.Tenant;
        var items = await Db.InvoiceItems.Where(i => i.TenantId == tenant && i.InvoiceId == inv.Id).ToListAsync(ct);
        var chargeIds = items.Select(i => i.ChargeId).ToList();
        var charges = await Db.Charges.Where(c => c.TenantId == tenant && chargeIds.Contains(c.Id)).ToListAsync(ct);
        foreach (var c in charges) c.InvoiceId = null;
        Db.InvoiceItems.RemoveRange(items);
        inv.Status = InvoiceStates.Canceled;
        inv.CanceledAt = kit.Now;
        inv.CancelReason = reason;
        inv.BilledTotal = 0;
        inv.Balance = 0;
        kit.Audit.Record("faturamento.discard", "invoice", inv.Id,
            [new FieldChange("status", InvoiceStates.Draft, InvoiceStates.Canceled), new FieldChange("items", items.Count.ToString(CultureInfo.InvariantCulture), "0")],
            reason, branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return inv.Id;
    }

    // ================================================================================================ emissão

    private async Task<string> NextNumberAsync(Guid branchId, int year, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var code = await Db.Branches.AsNoTracking().Where(b => b.TenantId == tenant && b.Id == branchId).Select(b => b.Code).SingleAsync(ct);
        var seq = await Db.Database.SqlQuery<long>($"""
            INSERT INTO sys.business_sequence (tenant_id, branch_id, document_kind, year, last_value)
            VALUES ({tenant}, {branchId}, 'invoice', {year}, 1)
            ON CONFLICT (tenant_id, branch_id, document_kind, year)
            DO UPDATE SET last_value = sys.business_sequence.last_value + 1
            RETURNING last_value AS "Value"
            """).ToListAsync(ct);
        return $"FAT-{code}-{year}-{seq.Single():D6}";
    }

    /// <summary>
    /// EP-21-05 · emissão (If-Match): reavalia as origens, exige encargos elegíveis do próprio rascunho, congela itens,
    /// total, vencimento, número e snapshot; marca encargos e encomendas como faturados; agenda o PDF; notifica o
    /// cliente (exceto com restrição de contato, M24). Duas emissões concorrentes não faturam o mesmo encargo (lock da
    /// fatura + UQ do item + estado do encargo).
    /// </summary>
    public async Task<Guid> IssueAsync(Guid id, long version, CancellationToken ct)
    {
        var inv = await LockedAsync(id, ct);
        OpsKit.RequireVersion(inv.Version, version);
        RequireDraft(inv);
        var tenant = kit.Tenant;
        var items = await Db.InvoiceItems.Where(i => i.TenantId == tenant && i.InvoiceId == inv.Id).ToListAsync(ct);
        if (items.Count == 0) throw Errors.Rule("Inclua ao menos um encargo antes de emitir.");
        var chargeIds = items.Select(i => i.ChargeId).ToList();
        var sources = await Db.Charges.AsNoTracking().Where(c => c.TenantId == tenant && chargeIds.Contains(c.Id))
            .Select(c => new { c.ShipmentId, c.PickupId }).ToListAsync(ct);
        foreach (var sid in sources.Where(s => s.ShipmentId != null).Select(s => s.ShipmentId!.Value).Distinct()) await sync.ShipmentAsync(Db, tenant, sid, ct);
        foreach (var pid in sources.Where(s => s.ShipmentId == null && s.PickupId != null).Select(s => s.PickupId!.Value).Distinct())
            await sync.PickupAsync(Db, tenant, pid, ct);
        await kit.SaveAsync(ct);
        await Db.Entry(inv).ReloadAsync(ct);
        var charges = await Db.Charges.Where(c => c.TenantId == tenant && chargeIds.Contains(c.Id)).ToListAsync(ct);
        var current = await Db.InvoiceItems.CountAsync(i => i.TenantId == tenant && i.InvoiceId == inv.Id, ct);
        if (current != items.Count || charges.Any(c => c.Status != ChargeStates.Eligible || c.InvoiceId != inv.Id))
            throw Errors.State("Encargos do rascunho mudaram na origem (cancelamento, desfecho ou outra fatura). Revise o rascunho antes de emitir.");
        var total = FinanceRules.Money(items.Sum(i => i.Amount));
        if (total < 0) throw Errors.Rule("O total da fatura não pode ser negativo.");
        var tz = await kit.TimezoneAsync(inv.BranchId, ct);
        var now = kit.Now;
        var today = FinanceRules.LocalDate(now, tz);
        if (inv.DueDate < today) throw new ProblemException(422, "REGRA_VIOLADA", "O vencimento é anterior à data de emissão.",
            [new FieldError("/dueDate", "vencido", "Ajuste o vencimento do rascunho antes de emitir.")]);

        var number = await NextNumberAsync(inv.BranchId, today.Year, ct);
        var branch = await Db.Branches.AsNoTracking().SingleAsync(b => b.TenantId == tenant && b.Id == inv.BranchId, ct);
        var client = await Db.Clients.AsNoTracking().SingleAsync(c => c.TenantId == tenant && c.Id == inv.ClientId, ct);
        var issuer = await Db.Tenants.AsNoTracking().SingleAsync(t => t.Id == tenant, ct);
        var shipmentIds = charges.Where(c => c.ShipmentId != null).Select(c => c.ShipmentId!.Value).Distinct().ToList();
        var refs = await Db.Shipments.AsNoTracking().Where(s => s.TenantId == tenant && shipmentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Ref, ct);
        var snapshot = new InvoiceSnapshot(number, 1, OpsKit.Local(now, tz), issuer.LegalName, issuer.TaxId, branch.Code, branch.Name,
            Line(branch.Address), client.Code, client.Name, client.ContactRestricted ? null : client.TaxId,
            client.BillingAddress is null ? null : Line(client.BillingAddress), inv.PeriodFrom, inv.PeriodTo, inv.DueDate,
            items.Select(i =>
            {
                var c = charges.Single(x => x.Id == i.ChargeId);
                return new InvoiceSnapshotItem(i.Description, c.Competence, c.Kind, FinanceRules.Text(i.Amount),
                    c.ShipmentId is { } sid ? refs.GetValueOrDefault(sid) : null);
            }).OrderBy(i => i.Competence).ThenBy(i => i.Description, StringComparer.Ordinal).ToList(),
            FinanceRules.Text(total), InvoiceRenderer.TemplateVersion);

        inv.Number = number;
        inv.IssuedAt = now;
        inv.IssuedBy = kit.Rc.RequireMembership();
        inv.BilledTotal = total;
        inv.Balance = total;
        inv.Status = FinanceRules.StatusOf(InvoiceStates.Issued, total, 0);
        inv.DocumentVersion = 1;
        inv.SnapshotJson = JsonSerializer.Serialize(snapshot, Json);
        foreach (var c in charges) c.Status = ChargeStates.Invoiced;
        var adjustmentIds = charges.Where(c => c.Kind == ChargeKinds.Adjustment).Select(c => c.SourceId).ToList();
        if (adjustmentIds.Count > 0)
        {
            var adjustments = await Db.PriceAdjustments.Where(a => a.TenantId == tenant && adjustmentIds.Contains(a.Id) && a.Status == "pending").ToListAsync(ct);
            foreach (var a in adjustments) a.Status = "billed";
        }
        kit.Audit.Record("faturamento.issue", "invoice", inv.Id,
        [
            new FieldChange("status", InvoiceStates.Draft, inv.Status), new FieldChange("number", null, number), new FieldChange("total", null, FinanceRules.Text(total)),
            new FieldChange("dueDate", null, inv.DueDate.ToString("yyyy-MM-dd")), new FieldChange("items", null, items.Count.ToString(CultureInfo.InvariantCulture)),
        ], branchId: inv.BranchId, clientId: inv.ClientId);
        // M23: aviso de fatura emitida; cliente com restrição de contato (M24) não recebe aviso nem e-mail de cobrança.
        outbox.Publish(new DomainEvent("fatura.emitida", "invoice", inv.Id, inv.BranchId, client.ContactRestricted ? null : inv.ClientId,
            new Dictionary<string, string> { ["ref"] = number }));
        await kit.SaveAsync(ct);
        await jobs.EnqueueAsync(InvoiceFileJob.KindName, new InvoiceFilePayload(inv.Id), inv.BranchId, sourceId: inv.Id, total: 1, ct: ct);
        return inv.Id;
    }

    private static string Line(Address a) =>
        $"{a.Street}, {a.Number}{(a.Complement is null ? "" : " " + a.Complement)} · {a.District} · {a.Municipality}/{a.Uf} · {a.Cep}";

    /// <summary>Renderiza o PDF original da fatura emitida (item de job). Idempotente: fatura com arquivo é devolvida.</summary>
    public async Task<Guid> RenderAsync(Guid invoiceId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var inv = await Db.Invoices.SingleOrDefaultAsync(i => i.TenantId == tenant && i.Id == invoiceId, ct) ?? throw Errors.NotFound();
        if (inv.FileId is not null || inv.SnapshotJson is null) return inv.Id;
        var snapshot = JsonSerializer.Deserialize<InvoiceSnapshot>(inv.SnapshotJson, Json)!;
        var pdf = InvoiceRenderer.Render(snapshot);
        var fileId = Guid.CreateVersion7();
        var key = storage.KeyFor(tenant, fileId, kit.Now);
        using (var content = new MemoryStream(pdf, writable: false))
            await storage.PutAsync(storage.Files, key, content, "application/pdf", ct);
        var sha = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant();
        Db.Files.Add(new FileAsset
        {
            Id = fileId, TenantId = tenant, BranchId = inv.BranchId, ClientId = inv.ClientId, UploaderId = kit.Rc.RequireMembership(), Purpose = FilePurpose,
            OwnerType = FileOwner, OwnerId = inv.Id, ObjectKey = key, Sha256 = sha, SizeBytes = pdf.Length, Mime = "application/pdf",
            SafeName = $"fatura-{snapshot.Number}-v{snapshot.DocumentVersion}.pdf", State = "clean",
        });
        await kit.SaveAsync(ct);
        inv.FileId = fileId;
        inv.Sha256 = sha;
        kit.Audit.Record("faturamento.generate", "invoice", inv.Id, [new FieldChange("sha256", null, sha)], branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return inv.Id;
    }

    /// <summary>EP-21-06/14 · PDF original da fatura emitida; pendente → 409 ARQUIVO_PENDENTE. Download auditado.</summary>
    public async Task<FileAsset> AuthorizeDownloadAsync(Guid id, bool clientPortal, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        Invoice inv;
        if (clientPortal)
        {
            var clientId = kit.Rc.RequireClient();
            inv = await Db.Invoices.AsNoTracking().SingleOrDefaultAsync(i => i.TenantId == tenant && i.Id == id && i.ClientId == clientId &&
                                                                              i.Status != InvoiceStates.Draft && i.Number != null, ct)
                  ?? throw Errors.NotFound();
        }
        else
        {
            inv = await LoadAsync(id, false, ct);
            if (inv.Number is null) throw Errors.State("O rascunho não tem documento; emita a fatura.");
        }
        if (inv.FileId is not { } fileId) throw new ProblemException(409, "ARQUIVO_PENDENTE", "O PDF da fatura ainda está sendo gerado.");
        var file = await Db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.TenantId == tenant && f.Id == fileId, ct) ?? throw Errors.NotFound();
        FileService.EnsureServable(file);
        kit.Audit.Record(clientPortal ? "faturamento.download-client" : "faturamento.download", "invoice", inv.Id,
            [new FieldChange("number", null, inv.Number)], branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return file;
    }

    public async Task<Stream> OpenAsync(FileAsset file, HttpResponse res, CancellationToken ct)
    {
        var obj = await storage.OpenAsync(storage.Files, file.ObjectKey, ct);
        res.RegisterForDispose(obj);
        return obj.ResponseStream;
    }

    // ================================================================================================ livro

    private async Task<(Invoice Invoice, List<LedgerEntry> Entries)> OpenForLedgerAsync(Guid id, CancellationToken ct)
    {
        var inv = await LockedAsync(id, ct);
        var tenant = kit.Tenant;
        var entries = await Db.Ledger.Where(e => e.TenantId == tenant && e.InvoiceId == inv.Id).ToListAsync(ct);
        return (inv, entries);
    }

    /// <summary>Recalcula saldo, estado e última baixa a partir do livro (mesma transação do lançamento).</summary>
    private static void Recompute(Invoice inv, IReadOnlyCollection<LedgerEntry> entries)
    {
        var approved = Approved(entries);
        inv.Balance = FinanceRules.Balance(inv.BilledTotal, approved);
        if (inv.Status != InvoiceStates.Canceled)
            inv.Status = FinanceRules.StatusOf(inv.Status, inv.Balance, FinanceRules.NetPayments(approved));
        inv.LastPaymentAt = entries.Where(e => e.Kind == LedgerKinds.Payment && e.Status == LedgerStates.Approved).Select(e => (DateTimeOffset?)e.OccurredAt).Max();
    }

    /// <summary>EP-21-07 · recebimento manual (aprovado no registro): valor positivo até o saldo, data, meio e referência única.</summary>
    public async Task<Guid> ReceiveAsync(Guid id, ReceiptInput input, CancellationToken ct)
    {
        var amount = FinanceRules.ParseMoney("/amount", input.Amount);
        var method = (input.Method ?? "").Trim().ToLowerInvariant();
        if (!Methods.Contains(method)) throw Errors.Field("/method", "invalido", "Use pix, boleto, transferencia, dinheiro, cartao ou outro.");
        var externalRef = Organizacao.OrgValidation.Text("/externalRef", input.ExternalRef, 120);
        var paidAt = input.PaidAt!.Value;
        if (paidAt > kit.Now + TimeSpan.FromMinutes(5)) throw Errors.Field("/paidAt", "futuro", "A data do recebimento não pode estar no futuro.");
        var (inv, entries) = await OpenForLedgerAsync(id, ct);
        if (!InvoiceStates.Open.Contains(inv.Status))
            throw Errors.State(inv.Status == InvoiceStates.Paid ? "A fatura já está quitada." : "Registre recebimentos apenas em fatura emitida em aberto.");
        if (paidAt < inv.IssuedAt!.Value.AddDays(-31)) throw Errors.Field("/paidAt", "invalido", "A data do recebimento é muito anterior à emissão.");
        if (amount > inv.Balance) throw new ProblemException(422, "REGRA_VIOLADA", "O recebimento é maior que o saldo da fatura.",
            [new FieldError("/amount", "acima-saldo", $"Saldo em aberto: R$ {FinanceRules.Text(inv.Balance)}.")]);
        var (me, account) = kit.Actor;
        var entry = new LedgerEntry
        {
            Id = Guid.CreateVersion7(), TenantId = kit.Tenant, BranchId = inv.BranchId, ClientId = inv.ClientId, InvoiceId = inv.Id, Kind = LedgerKinds.Payment,
            Amount = amount, OccurredAt = paidAt, Method = method, ExternalRef = externalRef, Status = LedgerStates.Approved, ProposerId = me,
            ProposerAccountId = account,
        };
        if (input.FileId is { } fileId)
        {
            await kit.LinkFileAsync(fileId, "invoice_ledger", entry.Id, inv.BranchId, inv.ClientId, ct);
            entry.FileId = fileId;
        }
        Db.Ledger.Add(entry);
        entries.Add(entry);
        var before = inv.Balance;
        Recompute(inv, entries);
        kit.Audit.Record("faturamento.receive", "invoice", inv.Id,
        [
            new FieldChange("amount", null, FinanceRules.Text(amount)), new FieldChange("method", null, method),
            new FieldChange("balance", FinanceRules.Text(before), FinanceRules.Text(inv.Balance)),
        ], branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return entry.Id;
    }

    private LedgerEntry Proposal(Invoice inv, string kind, decimal amount, string reason, Guid? previousId = null, Guid? chargeId = null)
    {
        var (me, account) = kit.Actor;
        return new LedgerEntry
        {
            Id = Guid.CreateVersion7(), TenantId = kit.Tenant, BranchId = inv.BranchId, ClientId = inv.ClientId, InvoiceId = inv.Id, Kind = kind, Amount = amount,
            OccurredAt = kit.Now, Reason = reason, Status = LedgerStates.Proposed, ProposerId = me, ProposerAccountId = account, PreviousId = previousId,
            ChargeId = chargeId,
        };
    }

    /// <summary>EP-21-08 · proposta de estorno de recebimento (dupla decisão, D07); parciais somados ≤ recebimento original.</summary>
    public async Task<Guid> ProposeReversalAsync(Guid id, Guid entryId, ReversalInput input, CancellationToken ct)
    {
        var amount = FinanceRules.ParseMoney("/amount", input.Amount);
        var reason = FinanceKit.Reason("/reason", input.Reason);
        var (inv, entries) = await OpenForLedgerAsync(id, ct);
        var payment = entries.SingleOrDefault(e => e.Id == entryId) ?? throw Errors.NotFound();
        if (payment.Kind != LedgerKinds.Payment || payment.Status != LedgerStates.Approved) throw Errors.State("Somente recebimento registrado pode ser estornado.");
        if (inv.Status == InvoiceStates.Canceled) throw Errors.State("A fatura está cancelada.");
        var left = Reversible(payment, entries);
        if (amount > left) throw new ProblemException(422, "REGRA_VIOLADA", "Os estornos somados não podem exceder o recebimento original.",
            [new FieldError("/amount", "acima-recebimento", $"Disponível para estorno: R$ {FinanceRules.Text(left)}.")]);
        var entry = Proposal(inv, LedgerKinds.PaymentReversal, amount, reason, payment.Id);
        Db.Ledger.Add(entry);
        kit.Audit.Record("faturamento.propose-reversal", "invoice", inv.Id,
            [new FieldChange("entryId", null, payment.Id.ToString()), new FieldChange("amount", null, FinanceRules.Text(amount))], reason,
            branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return entry.Id;
    }

    /// <summary>
    /// EP-21-09 · proposta de crédito, débito ou cancelamento formal. Crédito não pode deixar saldo negativo; cancelamento
    /// exige crédito integral aprovado e recebimentos estornados (marcador de valor zero, sem duplicar o crédito).
    /// </summary>
    public async Task<Guid> ProposeAdjustmentAsync(Guid id, AdjustmentProposalInput input, CancellationToken ct)
    {
        var kind = (input.Kind ?? "").Trim();
        if (kind is not (LedgerKinds.Credit or LedgerKinds.Debit or LedgerKinds.Cancel)) throw Errors.Field("/kind", "invalido", "Use credit, debit ou cancel.");
        var reason = FinanceKit.Reason("/reason", input.Reason);
        var amount = kind == LedgerKinds.Cancel ? 0m : FinanceRules.ParseMoney("/amount", input.Amount);
        if (kind == LedgerKinds.Cancel && !string.IsNullOrWhiteSpace(input.Amount) && FinanceRules.ParseMoney("/amount", input.Amount, allowZero: true) != 0)
            throw Errors.Field("/amount", "invalido", "O cancelamento é um marcador de valor zero; registre antes o crédito integral.");
        var (inv, entries) = await OpenForLedgerAsync(id, ct);
        if (!InvoiceStates.Open.Contains(inv.Status) && inv.Status != InvoiceStates.Paid)
            throw Errors.State(inv.Status == InvoiceStates.Draft ? "Rascunho não tem livro; edite ou descarte o rascunho." : "A fatura está cancelada.");
        var approved = Approved(entries);
        if (kind == LedgerKinds.Credit) FinanceRules.Apply(inv.BilledTotal, approved, new FinanceRules.Entry(kind, amount));
        if (kind == LedgerKinds.Cancel)
        {
            if (entries.Any(e => e.Kind == LedgerKinds.Cancel && e.Status == LedgerStates.Proposed)) throw Errors.State("Já há um cancelamento aguardando decisão.");
            CancelPreconditions(inv, entries);
        }
        var entry = Proposal(inv, kind, amount, reason);
        Db.Ledger.Add(entry);
        kit.Audit.Record("faturamento.propose-adjust", "invoice", inv.Id,
            [new FieldChange("kind", null, kind), new FieldChange("amount", null, FinanceRules.Text(amount))], reason, branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return entry.Id;
    }

    private static void CancelPreconditions(Invoice inv, IReadOnlyCollection<LedgerEntry> entries)
    {
        var approved = Approved(entries);
        var deps = new List<object>();
        var net = FinanceRules.NetPayments(approved);
        var due = FinanceRules.Due(inv.BilledTotal, approved);
        if (net > 0) deps.Add(new CancelDependency("payments", "Recebimentos a estornar antes do cancelamento", FinanceRules.Text(net)));
        if (due > 0) deps.Add(new CancelDependency("credit", "Crédito integral a aprovar antes do cancelamento", FinanceRules.Text(due)));
        var others = entries.Count(e => e.Status == LedgerStates.Proposed && e.Kind != LedgerKinds.Cancel);
        if (others > 0) deps.Add(new CancelDependency("proposals", $"{others} proposta(s) aguardando decisão", null));
        if (deps.Count > 0) throw Errors.ActiveDependency("O cancelamento exige crédito integral e recebimentos estornados.", deps);
    }

    /// <summary>
    /// EP-21-10 · decisão da proposta. Aprovação por outra pessoa (conta diferente do proponente); efeito validado
    /// (saldo não negativo, pré-condições do cancelamento) e lançamento imutável com documento de ajuste rastreável.
    /// </summary>
    public async Task<Guid> DecideAsync(Guid id, Guid entryId, DecisionInput input, CancellationToken ct)
    {
        var decision = (input.Decision ?? "").Trim();
        if (decision is not ("approve" or "reject")) throw Errors.Field("/decision", "invalido", "Use approve ou reject.");
        var reason = FinanceKit.Reason("/reason", input.Reason);
        var (inv, entries) = await OpenForLedgerAsync(id, ct);
        var entry = entries.SingleOrDefault(e => e.Id == entryId) ?? throw Errors.NotFound();
        if (entry.Status != LedgerStates.Proposed) throw Errors.State("A proposta já foi decidida.");
        var (me, account) = kit.Actor;
        if (decision == "approve" && (entry.ProposerAccountId == account || entry.ProposerId == me))
        {
            kit.Audit.Record("faturamento.approve-adjust", "invoice", inv.Id, [new FieldChange("entryId", null, entry.Id.ToString())],
                "Aprovação pelo proponente recusada (separação de funções).", outcome: "denied", branchId: inv.BranchId, clientId: inv.ClientId);
            await Db.SaveChangesAsync(ct);
            throw Errors.Rule("A aprovação exige outra pessoa, diferente de quem propôs (separação de funções).");
        }
        var tenant = kit.Tenant;
        var charge = entry.ChargeId is { } cid ? await Db.Charges.SingleOrDefaultAsync(c => c.TenantId == tenant && c.Id == cid, ct) : null;
        if (decision == "approve")
        {
            var others = entries.Where(e => e.Id != entry.Id).ToList();
            if (entry.Kind == LedgerKinds.Cancel) CancelPreconditions(inv, others);
            else if (inv.Status == InvoiceStates.Canceled) throw Errors.State("A fatura está cancelada.");
            FinanceRules.Apply(inv.BilledTotal, Approved(others), new FinanceRules.Entry(entry.Kind, entry.Amount));
            entry.Status = LedgerStates.Approved;
            inv.AdjustmentSequence++;
            entry.DocumentRef = $"{inv.Number}/A{inv.AdjustmentSequence:D2}";
            if (entry.Kind == LedgerKinds.Cancel)
            {
                inv.Status = InvoiceStates.Canceled;
                inv.CanceledAt = kit.Now;
                inv.CancelReason = entry.Reason;
            }
            if (charge is not null) charge.Status = ChargeStates.Invoiced;
        }
        else
        {
            entry.Status = LedgerStates.Rejected;
            if (charge is not null && charge.Status != ChargeStates.Invoiced)
            {
                charge.Status = ChargeStates.Reversed;
                charge.Reason = "Ajuste de fatura recusado: " + reason;
            }
        }
        entry.ApproverId = me;
        entry.DecidedAt = kit.Now;
        entry.DecisionReason = reason;
        var before = inv.Balance;
        Recompute(inv, entries);
        kit.Audit.Record(decision == "approve" ? "faturamento.approve-adjust" : "faturamento.reject-adjust", "invoice", inv.Id,
        [
            new FieldChange("entryId", null, entry.Id.ToString()), new FieldChange("kind", null, entry.Kind), new FieldChange("amount", null, FinanceRules.Text(entry.Amount)),
            new FieldChange("balance", FinanceRules.Text(before), FinanceRules.Text(inv.Balance)), new FieldChange("status", null, inv.Status),
        ], reason, branchId: inv.BranchId, clientId: inv.ClientId);
        await kit.SaveAsync(ct);
        return inv.Id;
    }

    public async Task<LedgerView> LedgerViewAsync(Guid entryId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var e = await Db.Ledger.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == entryId, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(e.BranchId)) throw Errors.NotFound();
        decimal? reversible = null;
        if (e.Kind == LedgerKinds.Payment)
        {
            var siblings = await Db.Ledger.AsNoTracking().Where(x => x.TenantId == tenant && x.PreviousId == e.Id).ToListAsync(ct);
            reversible = Reversible(e, siblings);
        }
        return ToLedgerView(e, reversible);
    }

    public async Task<AdjustmentView> AdjustmentViewAsync(Guid entryId, CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var e = await Db.Ledger.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == entryId, ct) ?? throw Errors.NotFound();
        if (!kit.InScope(e.BranchId)) throw Errors.NotFound();
        return ToAdjustmentView(e);
    }

    // ================================================================================================ EP-21-11 · contas a receber

    private sealed record ReceivableRow(Guid ClientId, Guid BranchId, decimal Open, decimal Overdue, DateTimeOffset? Last, int Count);

    public async Task<Page<ReceivableView>> ReceivablesAsync(PageQuery page, Guid? branchId, Guid? clientId, DateOnly? from, DateOnly? to, string? status,
        CancellationToken ct)
    {
        string[] sortable = ["openAmount", "overdueAmount", "lastPaymentAt"];
        page.Validate(sortable);
        FinanceKit.CheckRange(from, to);
        if (status is not null && status is not ("overdue" or "current")) throw Errors.Field("/query/status", "invalido", "Use overdue ou current.");
        var tenant = kit.Tenant;
        var today = kit.OperationToday;
        var query = Db.Invoices.AsNoTracking().Where(i => i.TenantId == tenant && (i.Status == InvoiceStates.Issued || i.Status == InvoiceStates.PartiallyPaid) &&
                                                          i.Balance > 0);
        if (branchId is { } b) query = query.Where(i => i.BranchId == b);
        if (clientId is { } c) query = query.Where(i => i.ClientId == c);
        if (from is { } f) query = query.Where(i => i.DueDate >= f);
        if (to is { } t) query = query.Where(i => i.DueDate < t);
        var grouped = query.GroupBy(i => new { i.ClientId, i.BranchId }).Select(g => new ReceivableRow(g.Key.ClientId, g.Key.BranchId, g.Sum(i => i.Balance),
            g.Sum(i => i.DueDate < today ? i.Balance : 0m), g.Max(i => i.LastPaymentAt), g.Count()));
        if (status == "overdue") grouped = grouped.Where(r => r.Overdue > 0);
        else if (status == "current") grouped = grouped.Where(r => r.Overdue == 0);
        var total = await grouped.LongCountAsync(ct);
        var sort = page.Sort ?? "-overdueAmount";
        var desc = sort.StartsWith('-');
        IOrderedQueryable<ReceivableRow> ordered = sort.TrimStart('-') switch
        {
            "openAmount" => desc ? grouped.OrderByDescending(r => r.Open) : grouped.OrderBy(r => r.Open),
            "lastPaymentAt" => desc ? grouped.OrderByDescending(r => r.Last) : grouped.OrderBy(r => r.Last),
            _ => desc ? grouped.OrderByDescending(r => r.Overdue) : grouped.OrderBy(r => r.Overdue),
        };
        var rows = await ordered.ThenBy(r => r.ClientId).ThenBy(r => r.BranchId)
            .Skip((page.EffectivePage - 1) * page.EffectiveSize).Take(page.EffectiveSize).ToListAsync(ct);
        var clientIds = rows.Select(r => r.ClientId).Distinct().ToList();
        var names = await Db.Clients.AsNoTracking().Where(x => x.TenantId == tenant && clientIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var codes = await Db.Branches.AsNoTracking().Where(x => x.TenantId == tenant).ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        return new Page<ReceivableView>(rows.Select(r => new ReceivableView(r.ClientId, r.BranchId, FinanceRules.Text(r.Open), FinanceRules.Text(r.Overdue), r.Last,
            names.GetValueOrDefault(r.ClientId), codes.GetValueOrDefault(r.BranchId), r.Count, FinanceRules.Text(r.Open - r.Overdue))).ToList(),
            page.EffectivePage, page.EffectiveSize, total);
    }

    // ================================================================================================ portal do cliente

    private IQueryable<Invoice> ClientInvoices()
    {
        var tenant = kit.Tenant;
        var clientId = kit.Rc.RequireClient();
        return Db.Invoices.AsNoTracking().Where(i => i.TenantId == tenant && i.ClientId == clientId && i.Status != InvoiceStates.Draft && i.Number != null);
    }

    private static readonly Dictionary<string, Expression<Func<Invoice, object>>> ClientSort = new()
    {
        ["createdAt"] = i => i.CreatedAt, ["number"] = i => i.Number!, ["dueDate"] = i => i.DueDate, ["issuedAt"] = i => i.IssuedAt!,
        ["billedTotal"] = i => i.BilledTotal, ["balance"] = i => i.Balance, ["period"] = i => i.PeriodFrom,
    };

    private ClientInvoiceView ClientView(Invoice i, Dictionary<Guid, string> zones) => new(i.Id, i.Version, i.CreatedAt, i.UpdatedAt, i.Number,
        new DateRangeView(i.PeriodFrom, i.PeriodTo), i.DueDate, i.IssuedAt, i.Status, FinanceRules.Text(i.BilledTotal), FinanceRules.Text(i.Balance),
        FinanceRules.Overdue(i.Status, i.Balance, i.DueDate, kit.Today(zones, i.BranchId)));

    /// <summary>EP-21-12 · somente faturas emitidas/publicadas do próprio cliente.</summary>
    public async Task<Page<ClientInvoiceView>> ListClientAsync(PageQuery page, DateOnly? from, DateOnly? to, string? status, CancellationToken ct)
    {
        var q = page.Validate(ClientSort.Keys);
        FinanceKit.CheckRange(from, to);
        if (status is not null && status != "overdue" && !InvoiceStates.Published.Contains(status))
            throw Errors.Field("/query/status", "invalido", "Estado de fatura inválido.");
        var query = ClientInvoices();
        if (from is { } f) query = query.Where(i => i.PeriodTo > f);
        if (to is { } t) query = query.Where(i => i.PeriodFrom < t);
        var today = kit.OperationToday;
        if (status == "overdue") query = query.Where(i => (i.Status == InvoiceStates.Issued || i.Status == InvoiceStates.PartiallyPaid) && i.Balance > 0 && i.DueDate < today);
        else if (status is not null) query = query.Where(i => i.Status == status);
        if (q is not null)
        {
            var like = Cadastros.CadastroKit.Like(q);
            query = query.Where(i => EF.Functions.ILike(i.Number!, like));
        }
        var rows = await query.ToPageAsync(page, ClientSort, i => i.Id, i => i, "-issuedAt", ct);
        var zones = await kit.TimezonesAsync(ct);
        return new Page<ClientInvoiceView>(rows.Items.Select(i => ClientView(i, zones)).ToList(), rows.PageNumber, rows.PageSize, rows.Total);
    }

    /// <summary>EP-21-13 · itens autorizados, recebimentos e créditos aprovados e saldo discriminado.</summary>
    public async Task<ClientInvoiceDetail> ClientDetailAsync(Guid id, CancellationToken ct)
    {
        var inv = await ClientInvoices().SingleOrDefaultAsync(i => i.Id == id, ct) ?? throw Errors.NotFound();
        var tenant = kit.Tenant;
        var snapshot = inv.SnapshotJson is null ? null : JsonSerializer.Deserialize<InvoiceSnapshot>(inv.SnapshotJson, Json);
        var items = snapshot?.Items.Select(i => new ClientInvoiceItem(i.Description, i.Amount)).ToList() ?? [];
        var entries = await Db.Ledger.AsNoTracking().Where(e => e.TenantId == tenant && e.InvoiceId == id && e.Status == LedgerStates.Approved)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt).ToListAsync(ct);
        var approved = Approved(entries);
        var zones = await kit.TimezonesAsync(ct);
        var v = ClientView(inv, zones);
        return new ClientInvoiceDetail(v.Id, v.Version, v.CreatedAt, v.UpdatedAt, v.Number, v.Period, v.DueDate, v.IssuedAt, v.Status, v.BilledTotal, v.Balance,
            v.Overdue, items, entries.Select(e => new ClientLedgerView(e.Id, e.InvoiceId, e.Kind, FinanceRules.Text(e.Amount), e.OccurredAt, e.Method, inv.Number))
                .ToList(),
            inv.FileId is not null, FinanceRules.Text(approved.Where(e => e.Kind == LedgerKinds.Debit).Sum(e => e.Amount)),
            FinanceRules.Text(approved.Where(e => e.Kind is LedgerKinds.Credit or LedgerKinds.Cancel).Sum(e => e.Amount)),
            FinanceRules.Text(FinanceRules.NetPayments(approved)));
    }

    private sealed class StatementRow
    {
        public Guid Id { get; set; }
        public Guid InvoiceId { get; set; }
        public string Kind { get; set; } = "";
        public decimal Amount { get; set; }
        public DateTimeOffset OccurredAt { get; set; }
        public string? Method { get; set; }
        public string? InvoiceNumber { get; set; }
    }

    /// <summary>
    /// EP-21-15 · extrato do próprio cliente: emissões (kind "invoice") e lançamentos aprovados de faturas publicadas,
    /// do mais recente ao mais antigo. Período por data do registro (from incluído, to excluído).
    /// </summary>
    public async Task<Page<ClientLedgerView>> StatementAsync(PageQuery page, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        page.Validate(["occurredAt"]);
        FinanceKit.CheckRange(from, to);
        var tenant = kit.Tenant;
        var clientId = kit.Rc.RequireClient();
        var invoices = ClientInvoices();
        var issued = invoices.Select(i => new StatementRow
        {
            Id = i.Id, InvoiceId = i.Id, Kind = "invoice", Amount = i.BilledTotal, OccurredAt = i.IssuedAt!.Value, Method = null, InvoiceNumber = i.Number,
        });
        var ledger = from e in Db.Ledger.AsNoTracking()
                     join i in invoices on e.InvoiceId equals i.Id
                     where e.TenantId == tenant && e.ClientId == clientId && e.Status == LedgerStates.Approved
                     select new StatementRow
                     {
                         Id = e.Id, InvoiceId = e.InvoiceId, Kind = e.Kind, Amount = e.Amount, OccurredAt = e.OccurredAt, Method = e.Method, InvoiceNumber = i.Number,
                     };
        var all = issued.Concat(ledger);
        var zone = FinanceRules.Zone("America/Sao_Paulo");
        if (from is { } f)
        {
            var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(f.ToDateTime(TimeOnly.MinValue)));
            all = all.Where(r => r.OccurredAt >= start);
        }
        if (to is { } t)
        {
            var end = new DateTimeOffset(t.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(t.ToDateTime(TimeOnly.MinValue)));
            all = all.Where(r => r.OccurredAt < end);
        }
        var total = await all.LongCountAsync(ct);
        var asc = page.Sort == "occurredAt";
        var ordered = asc ? all.OrderBy(r => r.OccurredAt).ThenBy(r => r.Id) : all.OrderByDescending(r => r.OccurredAt).ThenBy(r => r.Id);
        var rows = await ordered.Skip((page.EffectivePage - 1) * page.EffectiveSize).Take(page.EffectiveSize).ToListAsync(ct);
        return new Page<ClientLedgerView>(rows.Select(r => new ClientLedgerView(r.Id, r.InvoiceId, r.Kind, FinanceRules.Text(r.Amount), r.OccurredAt, r.Method,
            r.InvoiceNumber)).ToList(), page.EffectivePage, page.EffectiveSize, total);
    }
}

/// <summary>Payload do job de PDF da fatura.</summary>
public sealed record InvoiceFilePayload(Guid InvoiceId);

/// <summary>Job "faturamento.arquivo": renderiza o PDF original da fatura emitida (pendente até concluir).</summary>
public sealed class InvoiceFileJob : IJobHandler
{
    public const string KindName = "faturamento.arquivo";
    public string Kind => KindName;
    public string Label => "PDF da fatura";
    public string? AdminCapability => "faturamento.issue";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);
    public bool Notify => false;

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<InvoiceFilePayload>(ctx.PayloadJson, JsonDefaults.Web) ?? throw new InvalidOperationException("payload inválido");
        await ctx.RunItemAsync(p.InvoiceId.ToString(), async (_, sp) => ItemResult.Done(await sp.GetRequiredService<InvoiceService>().RenderAsync(p.InvoiceId, ct)), ct);
        ctx.ResultResourceId = p.InvoiceId;
    }
}
