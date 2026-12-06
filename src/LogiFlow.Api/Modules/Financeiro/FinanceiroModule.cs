using System.Text.Json;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Auditoria.Privacy;
using LogiFlow.Api.Modules.Auditoria.Retention;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Financeiro;

/// <summary>
/// PK-10 · M21 (faturamento, recebimentos, ajustes e área financeira do cliente) e M22 (comissões e acertos).
/// Integra PK-05 (IInvoicedAdjustmentSink, price_adjustment, quote_snapshot), PK-04 (frete, coleta, sinal de faturado)
/// e PK-09 (eventos execucao.*, ExecutionOutcomeFeed e IExecutionFinancialGuard). PK-11 lê IFinancialReports.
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
        services.AddSingleton<IEventConsumer, BillingSyncConsumer>();
        services.AddScoped<IDeliveryOutcomeFeed, ExecutionOutcomeFeed>();
        // Substitui o NoFinancialGuard do PK-09 (registrado antes; o último registro vence).
        services.AddScoped<Entregas.IExecutionFinancialGuard, ExecutionFinancialGuard>();
        services.AddScoped<Tarifas.IInvoicedAdjustmentSink, InvoicedAdjustmentSink>();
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
/// fatura). Titular localizado no tenant/cliente do caso pelo documento (somente dígitos) ou pelas chaves derivadas
/// (hash do e-mail e do documento de cobrança, gravadas a partir do PK-12), de modo que a fatura é encontrada mesmo
/// depois que o cadastro do cliente (PK-03) já tiver sido anonimizado. Anonimização retira os campos e as chaves do
/// snapshot; o PDF original emitido é preservado como documento operacional (D18/D21) e os valores/livro não mudam.
/// </summary>
public sealed class InvoiceBillingContactSource : IPersonalDataSource
{
    public string Category => "faturamento.fatura-cliente";
    public string Label => "Dados de cobrança congelados nas faturas";
    public string Module => "M21";
    public PersonalDataSupport Supports => PersonalDataSupport.Extract | PersonalDataSupport.Anonymize;

    private const string Masked = "[anonimizado]";

    private static string Digits(string? v) => v is null ? "" : new string(v.Where(char.IsDigit).ToArray());

    /// <summary>Chaves derivadas do contato de cobrança (mesmo hash do PK-08/PK-09): e-mail minúsculo e documento só com dígitos.</summary>
    public static IReadOnlyList<string>? KeysFor(Guid tenantId, string? billingEmail, string? taxId)
    {
        var keys = new List<string>();
        if (!string.IsNullOrWhiteSpace(billingEmail)) keys.Add(Roteirizacao.RoutingPrivacy.Hash(tenantId, billingEmail.Trim().ToLowerInvariant()));
        var doc = Digits(taxId);
        if (doc.Length > 0) keys.Add(Roteirizacao.RoutingPrivacy.Hash(tenantId, doc));
        return keys.Count == 0 ? null : keys;
    }

    private static async Task<List<(Invoice Invoice, JsonObject Snapshot)>> FindAsync(AppDbContext db, PrivacySubject s, CancellationToken ct)
    {
        var email = s.Reference.Contains('@') ? s.Normalized : null;
        var doc = email is null ? Digits(s.Reference) : "";
        if (email is null && doc.Length is not (11 or 14)) return [];
        var key = Roteirizacao.RoutingPrivacy.Hash(s.TenantId, email ?? doc);
        var q = db.Invoices.Where(i => i.TenantId == s.TenantId && i.SnapshotJson != null);
        if (s.ClientId is { } c) q = q.Where(i => i.ClientId == c);
        var rows = await q.OrderBy(i => i.CreatedAt).Take(5000).ToListAsync(ct);
        var found = new List<(Invoice, JsonObject)>();
        foreach (var i in rows)
        {
            if (JsonNode.Parse(i.SnapshotJson!) is not JsonObject o) continue;
            var keys = o["contactKeys"] is JsonArray a ? a.Select(x => x?.GetValue<string>()).ToList() : [];
            if (keys.Contains(key) || (doc.Length > 0 && Digits(o["clientTaxId"]?.GetValue<string>()) == doc)) found.Add((i, o));
        }
        return found;
    }

    /// <summary>Cliente pessoa jurídica (CNPJ): razão social e documento não são dados do titular (contato de cobrança).</summary>
    private static bool Company(JsonObject o) => Digits(o["clientTaxId"]?.GetValue<string>()).Length == 14;

    public async Task<IReadOnlyList<PersonalDataItem>> ExtractAsync(AppDbContext db, PrivacySubject subject, CancellationToken ct)
    {
        var items = new List<PersonalDataItem>();
        foreach (var (inv, o) in await FindAsync(db, subject, ct))
        {
            items.Add(new("fatura", inv.Number));
            if (Company(o)) continue;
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
            if (!Company(o))
            {
                o["clientName"] = Masked;
                o["clientTaxId"] = null;
                o["clientAddress"] = null;
            }
            o.Remove("contactKeys");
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
