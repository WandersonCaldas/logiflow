using System.Net;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Tests.Integration.Infrastructure;
using LogiFlow.Tests.Integration.Operacao;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LogiFlow.Tests.Integration.Acesso.AccessHelpers;
using static LogiFlow.Tests.Integration.Cadastros.CadastrosTestKit;
using static LogiFlow.Tests.Integration.Operacao.OperacaoTestKit;
using static LogiFlow.Tests.Integration.Roteirizacao.RoteirizacaoTestKit;

namespace LogiFlow.Tests.Integration.Entregas;

/// <summary>Cenário do PK-09: encomenda aceita na filial A, entregador e motivos do M25 (dados 100% fictícios).</summary>
public sealed record DeliveryScenario(OpsScenario S, Guid Courier, Guid Vehicle, Guid Shipment, IReadOnlyList<Guid> Volumes)
{
    public TenantSeed T => S.T;
    public ApiClient Os => S.Os.Api;
    public Guid OsMembership => S.Os.Membership;
}

public static class EntregasTestKit
{
    public static object Reason(string code, string category, int severity, bool evidence, string label, string? publicLabel = null) => new
    {
        code, category, severity, label, publicLabel = publicLabel ?? label, requiresEvidence = evidence, blocksProgress = false, active = true,
        reason = "Cadastro fictício",
    };

    /// <summary>Motivos usados pelos testes: ausente (entrega), recusa (devolução) e avaria (custódia, exige evidência).</summary>
    public static async Task ReasonsAsync(ApiClient os)
    {
        await CreateAsync(os, $"/api/v1/admin/motivos/{Guid.NewGuid()}", Reason("AUSENTE", "delivery", 2, false, "Destinatário ausente"));
        await CreateAsync(os, $"/api/v1/admin/motivos/{Guid.NewGuid()}", Reason("RECUSA", "return", 2, false, "Recusa do destinatário"));
        await CreateAsync(os, $"/api/v1/admin/motivos/{Guid.NewGuid()}", Reason("AVARIA", "custody", 3, true, "Avaria na carga", "Volume avariado"));
    }

    public static async Task<DeliveryScenario> DeliveryScenarioAsync(TestEnvironment env, int volumes = 2, bool withCourier = true)
    {
        var s = await OperacaoTestKit.ScenarioAsync(env);
        await ReasonsAsync(s.Os.Api);
        var (courier, vehicle) = await FleetAsync(env, s.Os.Api, s.T.BranchA);
        var shipment = Id(await AcceptedShipmentAsync(s, $"ENT-{Guid.NewGuid():N}"[..14], volumes));
        var detail = await s.Os.Api.GetJsonAsync($"/api/v1/admin/entregas/{shipment}");
        var ids = detail["volumes"]!.AsArray().Select(v => Guid.Parse((string)v!["id"]!)).ToList();
        var d = new DeliveryScenario(s, courier, vehicle, shipment, ids);
        if (withCourier) await ToCourierAsync(env, d, ids);
        return d;
    }

    /// <summary>Carga com o entregador (como a expedição do PK-07 fará pela custódia).</summary>
    public static Task ToCourierAsync(TestEnvironment env, DeliveryScenario d, IReadOnlyList<Guid> volumes, Guid? courier = null) =>
        AsSystemAsync(env, d.T, async (sp, _) =>
        {
            await sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove(volumes, new HolderRef(HolderKinds.Courier, courier ?? d.Courier, d.T.BranchA),
                "dispatch-load", env.Clock.GetUtcNow().AddHours(-2), "test", Guid.NewGuid()), default);
            return true;
        });

    /// <summary>Recolhimento ao depósito (M12) dos volumes com o entregador.</summary>
    public static Task ToDepotAsync(TestEnvironment env, DeliveryScenario d, IReadOnlyList<Guid> volumes) =>
        AsSystemAsync(env, d.T, async (sp, _) =>
        {
            await sp.GetRequiredService<ICustodyLedger>().MoveAsync(new CustodyMove(volumes, new HolderRef(HolderKinds.Depot, d.T.DepotA, d.T.BranchA),
                "return-receive", env.Clock.GetUtcNow().AddMinutes(-1), "test", Guid.NewGuid()), default);
            return true;
        });

    /// <summary>Arquivo do M23 já verificado (ou em quarentena), enviado pelo vínculo informado.</summary>
    public static async Task<Guid> FileAsync(TestEnvironment env, TenantSeed t, Guid uploader, string purpose = "proof", string mime = "image/png",
        string state = "clean", Guid? clientId = null)
    {
        var id = Guid.CreateVersion7();
        await env.Data.ExecuteAsync(db =>
        {
            db.Files.Add(new FileAsset
            {
                Id = id, TenantId = t.TenantId, BranchId = t.BranchA, ClientId = clientId, UploaderId = uploader, Purpose = purpose, ObjectKey = $"test/prova/{id}",
                Sha256 = new string('b', 64), SizeBytes = 10, Mime = mime, SafeName = mime == "application/pdf" ? "prova.pdf" : "prova.png", State = state,
            });
            return Task.CompletedTask;
        });
        return id;
    }

    public static object ProofBody(Guid shipment, Guid file, DateTimeOffset at, string kind = "delivery", string method = "signature",
        string notes = "Observação interna fictícia") => new
    {
        shipmentId = shipment, kind, receiverName = "Recebedora Fictícia", relation = "Portaria", method, fileIds = new[] { file }, occurredAt = at,
        internalNotes = notes,
    };

    /// <summary>Comprovante criado e validado (pronto para o vínculo).</summary>
    public static async Task<JsonNode> ValidProofAsync(TestEnvironment env, DeliveryScenario d, string kind = "delivery", ApiClient? api = null, Guid? uploader = null)
    {
        api ??= d.Os;
        var file = await FileAsync(env, d.T, uploader ?? d.OsMembership);
        var draft = await (await api.PostAsync("/api/v1/admin/comprovantes", ProofBody(d.Shipment, file, env.Clock.GetUtcNow().AddMinutes(-10), kind)))
            .JsonAsync(HttpStatusCode.Created);
        return await (await api.PostAsync($"/api/v1/admin/comprovantes/{Id(draft)}/validar", new { }, ifMatch: Tag(draft))).JsonAsync(HttpStatusCode.OK);
    }

    public static Task<JsonNode> DeliveryAsync(ApiClient api, Guid shipment) => api.GetJsonAsync($"/api/v1/admin/entregas/{shipment}");

    public static object FinishBody(DeliveryScenario d, IEnumerable<Guid> volumes, Guid? proof, DateTimeOffset at, string? directReason = "Entrega no balcão",
        Guid? courier = null, Guid? stopId = null) =>
        new { volumeIds = volumes.ToArray(), courierId = courier ?? d.Courier, stopId, occurredAt = at, proofId = proof, directReason, directDepotId = (Guid?)null };

    public static object FailBody(DeliveryScenario d, IEnumerable<Guid> volumes, DateTimeOffset at, string reason = "AUSENTE", Guid[]? evidence = null,
        Guid? stopId = null) =>
        new { volumeIds = volumes.ToArray(), courierId = d.Courier, stopId, occurredAt = at, reasonCode = reason, evidenceIds = evidence, notes = "Portão fechado" };

    public static async Task<JsonNode> FinishAsync(ApiClient api, DeliveryScenario d, object body, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var current = await DeliveryAsync(api, d.Shipment);
        return await (await api.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/concluir", body, ifMatch: Tag(current))).JsonAsync(expected);
    }

    public static async Task<JsonNode> FailAsync(ApiClient api, DeliveryScenario d, object body, HttpStatusCode expected = HttpStatusCode.Created, Guid? key = null)
    {
        var current = await DeliveryAsync(api, d.Shipment);
        return await (await api.PostAsync($"/api/v1/admin/entregas/{d.Shipment}/tentativas", body, key: key, ifMatch: Tag(current))).JsonAsync(expected);
    }

    public static async Task<int> AttemptRowsAsync(TestEnvironment env, Guid shipment)
    {
        await using var db = env.MigratorDb();
        return await db.DeliveryAttempts.CountAsync(a => a.ShipmentId == shipment);
    }

    public static async Task<string> VolumeStateAsync(TestEnvironment env, Guid volume)
    {
        await using var db = env.MigratorDb();
        return await db.Volumes.Where(v => v.Id == volume).Select(v => v.State).SingleAsync();
    }

    public static async Task<List<string>> OutboxPayloadsAsync(TestEnvironment env, string type, Guid aggregate)
    {
        await using var db = env.MigratorDb();
        return await db.Outbox.Where(o => o.EventType == type && o.AggregateId == aggregate).Select(o => o.PayloadJson).ToListAsync();
    }
}
