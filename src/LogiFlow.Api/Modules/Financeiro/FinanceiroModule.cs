using System.Text.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>
/// PK-10 · M21 (faturamento, recebimentos, ajustes e área financeira do cliente) e M22 (comissões e acertos).
/// Integra PK-05 (IInvoicedAdjustmentSink, price_adjustment, quote_snapshot), PK-04 (frete, coleta, sinal de faturado)
/// e PK-09 (IDeliveryOutcomeFeed fechado até o merge; IBillingEffects exposto). PK-11 lê IFinancialReports.
/// </summary>
public static class FinanceiroModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<FinanceKit>();
        services.AddScoped<BillingSync>();
        services.AddScoped<InvoiceService>();
        services.AddScoped<CommissionService>();
        services.AddScoped<SettlementService>();
        services.AddScoped<IEventConsumer, BillingSyncConsumer>();
        // Ramo fechado até o PK-09 registrar a implementação real (BillingSync prefere a última implementação não fechada).
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IDeliveryOutcomeFeed, ClosedDeliveryOutcomeFeed>());
        services.AddScoped<Tarifas.IInvoicedAdjustmentSink, InvoicedAdjustmentSink>();
        services.AddScoped<IBillingEffects, BillingEffects>();
        services.AddScoped<IFinancialReports, FinancialReports>();
        services.AddSingleton<IJobHandler, InvoiceFileJob>();
    }

    public static void AddPrivacyExtensions(IServiceCollection services)
    {
        services.AddSingleton<IPersonalDataSource, InvoiceBillingContactSource>();
        services.AddSingleton<IRetentionPolicy, PaymentReceiptRetention>();
    }
}

/// <summary>
/// M24 · dados do cliente pessoa física congelados na emissão (nome, documento e endereço de cobrança no snapshot da
/// fatura). Titular localizado pelo documento (somente dígitos) no tenant/cliente do caso. Anonimização retira os
/// campos do snapshot; o PDF original emitido é preservado como documento operacional (mesmo critério dos romaneios,
/// D18) e os valores/livro não mudam.
/// </summary>
public sealed class InvoiceBillingContactSource : IPersonalDataSource
{
    public string Category => "faturamento.fatura-cliente";
    public string Label => "Dados de cobrança congelados nas faturas";
    public string Module => "M21";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    private const string Masked = "[anonimizado]";

    private static string Digits(string? v) => v is null ? "" : new string(v.Where(char.IsDigit).ToArray());

    private static async Task<List<(Invoice Invoice, JsonObject Snapshot)>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        if (s.Reference.Contains('@')) return [];
        var doc = Digits(s.Reference);
        if (doc.Length is not (11 or 14)) return [];
        var q = db.Invoices.Where(i => i.TenantId == s.TenantId && i.SnapshotJson != null);
        if (s.ClientId is { } c) q = q.Where(i => i.ClientId == c);
        var rows = await q.OrderBy(i => i.CreatedAt).Take(5000).ToListAsync(ct);
        var found = new List<(Invoice, JsonObject)>();
        foreach (var i in rows)
        {
            if (JsonNode.Parse(i.SnapshotJson!) is not JsonObject o) continue;
            if (Digits(o["clientTaxId"]?.GetValue<string>()) == doc) found.Add((i, o));
        }
        return found;
    }

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var (inv, o) in await FindAsync(db, subject, ct))
        {
            items.Add(new("fatura", inv.Number));
            items.Add(new("cliente", o["clientName"]?.GetValue<string>()));
            items.Add(new("documento", o["clientTaxId"]?.GetValue<string>()));
            items.Add(new("enderecoCobranca", o["clientAddress"]?.GetValue<string>()));
        }
        return items;
    }

    public Task<int> RestrictAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct) => Task.FromResult(0);

    public async Task<int> AnonymizeAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var found = await FindAsync(db, subject, ct);
        foreach (var (inv, o) in found)
        {
            o["clientName"] = Masked;
            o["clientTaxId"] = null;
            o["clientAddress"] = null;
            inv.SnapshotJson = o.ToJsonString(new JsonSerializerOptions(JsonSerializerDefaults.Web));
        }
        await db.SaveChangesAsync(ct);
        return found.Count;
    }
}

/// <summary>
/// M24 · comprovantes de recebimento e de pagamento de acerto (finalidade financeira, vinculados ao livro ou ao acerto).
/// D04: 5 anos (prazo provisório). Efeito: remove o objeto e marca o arquivo como removido; o lançamento, o valor e a
/// referência externa permanecem.
/// </summary>
public sealed class PaymentReceiptRetention(ObjectStorage storage) : IRetentionPolicy
{
    public string Category => "faturamento.comprovante";
    public string Label => "Comprovantes de recebimento e de pagamento de acerto";
    public string Module => "M21";
    public int DefaultDays => 1825;
    public string Effect => "Remove o arquivo do comprovante; o lançamento financeiro e a referência externa permanecem.";

    public async Task<IReadOnlyList<RetentionCandidate>> DueAsync(AppDbContext db, Guid tenantId, DateTimeOffset now, DateTimeOffset cutoff, int limit,
        CancellationToken ct) =>
        await db.Files.AsNoTracking()
            .Where(f => f.TenantId == tenantId && f.Purpose == InvoiceService.FilePurpose && f.State == "clean" && f.CreatedAt < cutoff &&
                        (f.OwnerType == "invoice_ledger" || f.OwnerType == "settlement"))
            .OrderBy(f => f.CreatedAt).Take(limit)
            .Select(f => new RetentionCandidate(f.Id, f.ClientId, f.BranchId)).ToListAsync(ct);

    public async Task PurgeAsync(AppDbContext db, Guid tenantId, RetentionCandidate candidate, CancellationToken ct)
    {
        var f = await db.Files.SingleAsync(x => x.TenantId == tenantId && x.Id == candidate.Id, ct);
        await storage.DeleteAsync(storage.Files, f.ObjectKey, ct);
        f.State = "removed";
        await db.SaveChangesAsync(ct);
    }
}
