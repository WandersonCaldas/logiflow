using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Modules.Entregas;
using LogiFlow.Api.Modules.Financeiro;
using LogiFlow.Tests.Integration.Acesso;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Operacao;
using Microsoft.EntityFrameworkCore;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;

namespace LogiFlow.Tests.Integration.Financeiro;

/// <summary>Cenário financeiro fictício: operação do PK-04 com tarifa, dois financeiros (dupla decisão) e o dia local.</summary>
public sealed record FinScenario(OpsScenario S, Signed Fi, Signed Fi2, DateOnly Today)
{
    public TenantSeed T => S.T;
}

/// <summary>Preparação dos testes do PK-10 (dados 100% fictícios).</summary>
public static class FinanceiroTestKit
{
    public static DateOnly Today(TestEnvironment env) => FinanceRules.LocalDate(env.Clock.GetUtcNow(), "America/Sao_Paulo");

    public static async Task<FinScenario> SetupAsync(TestEnvironment env, string trigger = "accept")
    {
        var s = await ScenarioAsync(env);
        await TriggerAsync(env, s.T, s.T.Client1, trigger);
        var fi = await SignedAsync(env, s.T, "FI", allBranches: true);
        var fi2 = await SignedAsync(env, s.T, "FI", allBranches: true);
        return new FinScenario(s, fi, fi2, Today(env));
    }

    public static Task TriggerAsync(TestEnvironment env, TenantSeed t, Guid clientId, string trigger) =>
        env.Data.ExecuteAsync(async db => (await db.Clients.SingleAsync(c => c.TenantId == t.TenantId && c.Id == clientId)).BillingTrigger = trigger);

    public static async Task<JsonNode> SyncAsync(ApiClient api, Guid? clientId = null, Guid? branchId = null) =>
        await (await api.PostAsync("/api/v1/admin/encargos/sincronizar", new { clientId, branchId }, idempotent: false)).JsonAsync(HttpStatusCode.OK);

    public static async Task<List<JsonNode>> ChargesAsync(ApiClient api, Guid clientId, string? status = null, string? type = null)
    {
        var url = $"/api/v1/admin/encargos?clientId={clientId}&pageSize=100" + (status is null ? "" : $"&status={status}") + (type is null ? "" : $"&type={type}");
        return (await api.GetJsonAsync(url))["items"]!.AsArray().Select(x => x!).ToList();
    }

    public static object Period(DateOnly from, DateOnly to) => new { from = from.ToString("yyyy-MM-dd"), to = to.ToString("yyyy-MM-dd") };

    public static object DraftBody(FinScenario f, IEnumerable<Guid> chargeIds, Guid? clientId = null, int fromDays = -5, int toDays = 5, int dueDays = 10) => new
    {
        branchId = f.T.BranchA, clientId = clientId ?? f.T.Client1, period = Period(f.Today.AddDays(fromDays), f.Today.AddDays(toDays)),
        dueDate = f.Today.AddDays(dueDays).ToString("yyyy-MM-dd"), chargeIds = chargeIds.ToArray(),
    };

    public static async Task<JsonNode> DraftAsync(ApiClient api, object body) =>
        await (await api.PostAsync("/api/v1/admin/faturas", body)).JsonAsync(HttpStatusCode.Created);

    public static async Task<JsonNode> IssueAsync(ApiClient api, JsonNode draft) =>
        await (await api.PostAsync($"/api/v1/admin/faturas/{Id(draft)}/emitir", null, ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);

    public static async Task<JsonNode> InvoiceAsync(ApiClient api, Guid id) => await api.GetJsonAsync($"/api/v1/admin/faturas/{id}");

    /// <summary>Encomendas aceitas, sincronizadas e fatura emitida com os fretes elegíveis do cliente 1.</summary>
    public static async Task<(JsonNode Invoice, List<Guid> Shipments)> IssuedInvoiceAsync(FinScenario f, int shipments = 1, string prefix = "FAT")
    {
        var ids = new List<Guid>();
        for (var i = 0; i < shipments; i++) ids.Add(Id(await AcceptedShipmentAsync(f.S, $"{prefix}-{Guid.NewGuid():N}"[..20])));
        await SyncAsync(f.Fi.Api, f.T.Client1);
        var charges = (await ChargesAsync(f.Fi.Api, f.T.Client1, "eligible"))
            .Where(c => ids.Contains(Guid.Parse((string)c["shipmentId"]!))).Select(Id).ToList();
        Assert.Equal(shipments, charges.Count);
        var draft = await DraftAsync(f.Fi.Api, DraftBody(f, charges));
        return (await IssueAsync(f.Fi.Api, draft), ids);
    }

    /// <summary>Ajuste de preço do PK-05 (EP-07-06) para chegar a um total exato antes de faturar.</summary>
    public static async Task<HttpResponseMessage> AdjustPriceAsync(ApiClient os, Guid shipmentId, string delta, Guid? key = null)
    {
        var etag = await os.ETagOf($"/api/v1/admin/encomendas/{shipmentId}/preco");
        return await os.PostAsync($"/api/v1/admin/encomendas/{shipmentId}/ajustes-de-preco", new { delta, reason = "Ajuste fictício de preço" }, key: key,
            ifMatch: etag);
    }

    public static async Task<decimal> SnapshotTotalAsync(TestEnvironment env, Guid tenant, Guid shipmentId)
    {
        await using var db = env.MigratorDb();
        return (await db.QuoteSnapshots.SingleAsync(s => s.TenantId == tenant && s.ShipmentId == shipmentId)).Total;
    }

    /// <summary>
    /// Desfecho real do PK-09 (Arrange direto nas tabelas de execução): tentativa com volumes da encomenda. Sucesso
    /// exige comprovante (rascunho basta para a restrição). Devolve o ID da tentativa (origem do desfecho).
    /// </summary>
    public static async Task<Guid> AttemptAsync(TestEnvironment env, TenantSeed t, Guid shipmentId, Guid courierId, bool success, DateTimeOffset at,
        int attemptNo = 1)
    {
        var id = Guid.CreateVersion7();
        await env.Data.ExecuteAsync(async db =>
        {
            var s = await db.Shipments.SingleAsync(x => x.TenantId == t.TenantId && x.Id == shipmentId);
            var volumes = await db.Volumes.Where(v => v.TenantId == t.TenantId && v.ShipmentId == shipmentId).Select(v => v.Id).ToListAsync();
            Guid? proof = null;
            if (success)
            {
                var p = new Proof
                {
                    Id = Guid.CreateVersion7(), TenantId = t.TenantId, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, Revision = 1,
                    ReceiverName = "Recebedora Fictícia", Relation = "titular", OccurredAt = at,
                };
                db.Proofs.Add(p);
                proof = p.Id;
            }
            db.DeliveryAttempts.Add(new DeliveryAttempt
            {
                Id = id, TenantId = t.TenantId, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, CourierId = courierId, AttemptNo = attemptNo,
                OccurredAt = at, Outcome = success ? AttemptOutcomes.Success : AttemptOutcomes.Failure, ReasonCode = success ? null : "AUSENTE",
                ProofId = proof,
            });
            foreach (var v in volumes)
                db.AttemptVolumes.Add(new AttemptVolume
                {
                    Id = Guid.CreateVersion7(), TenantId = t.TenantId, BranchId = s.BranchId, ClientId = s.ClientId, AttemptId = id, ShipmentId = s.Id,
                    VolumeId = v, Outcome = success ? AttemptOutcomes.Success : AttemptOutcomes.Failure, CreatedAt = at,
                });
        });
        return id;
    }

    /// <summary>Compensação de tentativa (M16): volumes da tentativa inativos.</summary>
    public static Task CompensateAttemptAsync(TestEnvironment env, TenantSeed t, Guid attemptId) => env.Data.ExecuteAsync(async db =>
    {
        foreach (var v in await db.AttemptVolumes.Where(x => x.TenantId == t.TenantId && x.AttemptId == attemptId).ToListAsync()) v.Active = false;
    });

    public static object PolicyBody(Guid? branchId, Guid? courierId, string eventType, string mode, string? amount, string? pct, DateTimeOffset from,
        DateTimeOffset? until = null, string unit = "shipment", bool includeExtras = false) =>
        new { branchId, courierId, eventType, unit, mode, amount, pct, includeExtras, from, until };
}
