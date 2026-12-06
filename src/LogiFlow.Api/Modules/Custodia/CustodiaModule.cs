using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Custodia;

/// <summary>
/// PK-07 · M12 (custódia completa, triagem, conciliação física e compensação) e M13 (expedição e transferências).
/// Completa o núcleo de custódia do PK-04 (<see cref="CustodyLedger"/>) sem duplicá-lo. A expedição usa os contratos
/// congelados do PK-08 (<see cref="Roteirizacao.IManifestRelease"/> e <see cref="Roteirizacao.IManifestDispatchHooks"/>).
/// Sem fonte de dados pessoais: custodiantes e responsáveis são referências (depósito, entregador, vínculo), sem nome
/// ou documento de quem recebeu/entregou.
/// </summary>
public static class CustodiaModule
{
    public static void Add(IServiceCollection services)
    {
        services.AddScoped<CustodyKit>();
        services.AddScoped<CustodyService>();
        services.AddScoped<ReconciliationService>();
        services.AddScoped<TransferService>();
        services.AddScoped<DispatchService>();
        services.AddScoped<Roteirizacao.IManifestDispatchHooks, DispatchManifestHooks>();
        services.AddScoped<IClientDependencyProbe, CustodyDependencyProbe>();
        services.AddSingleton<IJobHandler, CustodyBatchJob>();
        services.AddSingleton<IJobHandler, DispatchBatchJob>();
    }
}

/// <summary>Lotes do PK-07 (EP-12-04 e EP-13-06): ações e capacidade conferida por item.</summary>
public static class CustodiaBulk
{
    public static readonly IReadOnlyDictionary<string, string> CustodyActions = new Dictionary<string, string>
    {
        ["receber"] = "custodia.receive", ["triar"] = "custodia.receive",
    };

    public static readonly IReadOnlyDictionary<string, string> DispatchActions = new Dictionary<string, string>
    {
        ["abrir"] = "expedicao.open", ["liberar"] = "expedicao.release",
    };
}

/// <summary>Payload do item "abrir" do lote de expedição (id = romaneio, version = versão do romaneio).</summary>
public sealed record DispatchBatchOpen(Guid? DepotId);

/// <summary>EP-12-04 · cada item (id = volume, version = versão do volume) numa transação própria.</summary>
public sealed class CustodyBatchJob : IJobHandler
{
    public const string KindName = "custodia.lote";
    public string Kind => KindName;
    public string Label => "Lote de recebimento/triagem";
    public string? AdminCapability => "custodia.batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, CustodiaBulk.CustodyActions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<CustodyService>();
        return item.Action switch
        {
            "receber" => await svc.ReceiveAsync(item.Id, item.Version, Bulk.Payload<ReceiveInput>(item), ct),
            "triar" => await svc.SortAsync(item.Id, item.Version, Bulk.Payload<SortInput>(item), ct),
            _ => throw Errors.Invalid("Ação não suportada."),
        };
    }, ct);
}

/// <summary>EP-13-06 · abrir (romaneio elegível) ou liberar (expedição conferida), um item por transação.</summary>
public sealed class DispatchBatchJob : IJobHandler
{
    public const string KindName = "expedicao.lote";
    public string Kind => KindName;
    public string Label => "Lote de expedição";
    public string? AdminCapability => "expedicao.batch";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public Task ExecuteAsync(JobContext ctx, CancellationToken ct) => Bulk.RunAsync(ctx, CustodiaBulk.DispatchActions, async (sp, item) =>
    {
        var svc = sp.GetRequiredService<DispatchService>();
        return item.Action switch
        {
            "abrir" => await svc.OpenAsync(new DispatchOpenInput(item.Id, Bulk.Payload<DispatchBatchOpen>(item).DepotId), ct, item.Version),
            "liberar" => await svc.ReleaseAsync(item.Id, item.Version, Bulk.Payload<DispatchReleaseInput>(item), ct),
            _ => throw Errors.Invalid("Ação não suportada."),
        };
    }, ct);
}

/// <summary>
/// IClientDependencyProbe (PK-03): volumes do cliente sob custódia operacional na filial (depósito, entregador ou em
/// transferência) e transferências abertas com volumes do cliente numa das pontas impedem retirar o vínculo.
/// </summary>
public sealed class CustodyDependencyProbe(AppDbContext db, RequestContext rc) : IClientDependencyProbe
{
    private static readonly string[] Held = [VolumeStates.AtDepot, VolumeStates.WithCourier, VolumeStates.InTransfer];
    private static readonly string[] OpenTransfer = [TransferStates.Prepared, TransferStates.InTransit, TransferStates.Partial];

    public async Task<IReadOnlyList<CadastroDependency>> ForClientBranchAsync(Guid clientId, Guid branchId, CancellationToken ct)
    {
        var tenant = rc.RequireTenant();
        var held = await db.Set<Volume>().CountAsync(v => v.TenantId == tenant && v.ClientId == clientId && v.HolderBranchId == branchId && Held.Contains(v.State), ct);
        var transfers = await db.Set<TransferVolume>().Where(i => i.TenantId == tenant && i.ClientId == clientId && i.Active &&
                                                                  (i.FromBranchId == branchId || i.ToBranchId == branchId))
            .Select(i => i.TransferId).Distinct()
            .CountAsync(tid => db.Set<Transfer>().Any(t => t.TenantId == tenant && t.Id == tid && OpenTransfer.Contains(t.Status)), ct);
        var deps = new List<CadastroDependency>();
        if (held > 0) deps.Add(new CadastroDependency("custody", null, "Volumes sob custódia", held));
        if (transfers > 0) deps.Add(new CadastroDependency("transfer", null, "Transferências abertas", transfers));
        return deps;
    }
}
