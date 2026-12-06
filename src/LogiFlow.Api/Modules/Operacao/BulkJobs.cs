using System.Text.Json;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao.Documentos;

namespace LogiFlow.Api.Modules.Operacao;

/// <summary>Item de lote persistido no payload do job.</summary>
public sealed record BulkJobItem(Guid ItemKey, Guid Id, long Version, string Action, JsonElement? Payload);

public sealed record BulkJobPayload(IReadOnlyList<BulkJobItem> Items);

/// <summary>
/// Lotes do PK-04 (api.md · Bulk): 1–N itens (N = bulkLimit vigente, até 500), IDs e itemKeys sem repetição. Cada item
/// roda numa transação própria no escopo do solicitante, com a capacidade do comando correspondente conferida no item.
/// </summary>
public static class Bulk
{
    public static readonly IReadOnlyDictionary<string, string> PickupActions = new Dictionary<string, string>
    {
        ["atribuir"] = "coletas.execute", ["cancelar"] = "coletas.cancel", ["recolher"] = "coletas.execute", ["insucesso"] = "coletas.execute",
    };

    public static readonly IReadOnlyDictionary<string, string> ShipmentActions = new Dictionary<string, string>
    {
        ["aceitar"] = "encomendas.accept", ["cancelar"] = "encomendas.cancel",
    };

    public static readonly IReadOnlyDictionary<string, string> DocumentActions = new Dictionary<string, string>
    {
        ["emitir"] = "minutas-etiquetas.issue",
    };

    /// <summary>Validação síncrona (400) antes de enfileirar; sem mutação.</summary>
    public static async Task<BulkJobPayload> ValidateAsync(BulkInput input, IReadOnlyDictionary<string, string> actions, IOperationalSettings settings,
        TimeProvider clock, CancellationToken ct)
    {
        var items = input.Items ?? [];
        var limit = (await settings.ResolveAsync(clock.GetUtcNow(), ct)).BulkLimit;
        if (items.Count == 0) throw Errors.Field("/items", "obrigatorio", "Informe ao menos um item.");
        if (items.Count > limit) throw Errors.Field("/items", "limite", $"Use até {limit} itens por lote.");
        var keys = new HashSet<Guid>();
        var ids = new HashSet<Guid>();
        var result = new List<BulkJobItem>();
        for (var i = 0; i < items.Count; i++)
        {
            var it = items[i];
            if (it.ItemKey is not { } key || !keys.Add(key)) throw Errors.Field($"/items/{i}/itemKey", "invalido", "itemKey obrigatório e sem repetição.");
            if (it.Id is not { } id || !ids.Add(id)) throw Errors.Field($"/items/{i}/id", "invalido", "id obrigatório e sem repetição.");
            if (it.Version is not { } version || version < 1) throw Errors.Field($"/items/{i}/version", "invalido", "Informe a versão atual.");
            if (!actions.ContainsKey(it.Action ?? "")) throw Errors.Field($"/items/{i}/action", "invalido", "Ação não suportada: " + string.Join(", ", actions.Keys) + ".");
            result.Add(new BulkJobItem(key, id, version, it.Action!, it.Payload));
        }
        return new BulkJobPayload(result);
    }

    public static T Payload<T>(BulkJobItem item)
    {
        if (item.Payload is not { ValueKind: JsonValueKind.Object } p) throw Errors.Invalid("Informe o payload do comando.");
        try
        {
            return p.Deserialize<T>(JsonDefaults.Web) ?? throw Errors.Invalid("Payload inválido.");
        }
        catch (JsonException)
        {
            throw Errors.Invalid("Payload inválido para a ação.");
        }
    }

    public static async Task RunAsync(JobContext ctx, IReadOnlyDictionary<string, string> actions,
        Func<IServiceProvider, BulkJobItem, Task<Guid>> execute, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<BulkJobPayload>(ctx.PayloadJson, JsonDefaults.Web) ?? throw new InvalidOperationException("payload inválido");
        foreach (var item in payload.Items)
        {
            if (await ctx.IsCanceledAsync(ct)) return;
            await ctx.RunItemAsync(item.ItemKey.ToString(), async (_, sp) =>
            {
                var rc = sp.GetRequiredService<RequestContext>();
                if (!rc.Has(actions[item.Action])) return ItemResult.Failed("SEM_PERMISSAO");
                return ItemResult.Done(await execute(sp, item));
            }, ct);
        }
    }
}

public sealed class PickupBatchJob : IJobHandler
{
    public const string KindName = "coletas.lote";
    public string Kind => KindName;
    public string Label => "Lote de coletas";
    public string? AdminCapability => "coletas.batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, Bulk.PickupActions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<PickupService>();
        var p = item.Action switch
        {
            "atribuir" => await svc.AssignAsync(item.Id, item.Version, Bulk.Payload<AssignInput>(item), ct),
            "cancelar" => await svc.CancelAsync(item.Id, item.Version, Bulk.Payload<CancelInput>(item), ct),
            "recolher" => await svc.CollectAsync(item.Id, item.Version, Bulk.Payload<CollectInput>(item), ct),
            "insucesso" => await svc.FailAsync(item.Id, item.Version, Bulk.Payload<FailInput>(item), ct),
            _ => throw Errors.Invalid("Ação não suportada."),
        };
        return p.Id;
    }, ct);
}

public sealed class ShipmentBatchJob : IJobHandler
{
    public const string KindName = "encomendas.lote";
    public string Kind => KindName;
    public string Label => "Lote de encomendas";
    public string? AdminCapability => "encomendas.batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, Bulk.ShipmentActions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<ShipmentService>();
        return item.Action switch
        {
            "aceitar" => (await svc.AcceptAsync(item.Id, item.Version,
                item.Payload is { ValueKind: JsonValueKind.Object } ? Bulk.Payload<ShipmentAcceptInput>(item) : new ShipmentAcceptInput(null, null, null, null), ct)).Id,
            "cancelar" => (await svc.CancelAsync(item.Id, item.Version, Bulk.Payload<CancelInput>(item), ct)).Id,
            _ => throw Errors.Invalid("Ação não suportada."),
        };
    }, ct);
}

/// <summary>Payload do item "emitir" do lote de documentos (EP-11-04).</summary>
public sealed record DocumentBatchPayload(string Kind, string Format, List<Guid>? VolumeIds);

public sealed class DocumentBatchJob : IJobHandler
{
    public const string KindName = "documentos.lote";
    public string Kind => KindName;
    public string Label => "Lote de minutas/etiquetas";
    public string? AdminCapability => "minutas-etiquetas.batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, Bulk.DocumentActions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<DocumentService>();
        var p = Bulk.Payload<DocumentBatchPayload>(item);
        var prepared = await svc.PrepareAsync(item.Id, item.Version, new DocumentIssueInput(p.Kind, p.Format, p.VolumeIds, null), ct);
        foreach (var id in prepared.Render) await svc.RenderAsync(id, ct);
        return prepared.ShipmentId;
    }, ct);
}
