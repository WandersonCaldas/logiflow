using System.Text.Json;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Auditoria.Privacy;

public sealed record PrivacyExtractPayload(Guid CaseId);

/// <summary>
/// Extrato do titular (acesso e portabilidade) gerado por job do M23 no escopo do responsável por privacidade: reúne
/// os itens de todas as fontes registradas em JSON estruturado, entregue somente ao solicitante e expirado em 7 dias.
/// </summary>
public sealed class PrivacyExtractJob : IJobHandler
{
    public const string KindName = "privacidade.extrato";

    public string Kind => KindName;
    public string Label => "Extrato de dados do titular";
    public string? AdminCapability => "auditoria.act-privacy";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    private sealed record Section(string Category, string Label, IReadOnlyList<PersonalDataItem> Items);
    private sealed record Extract(string Protocol, string CaseType, DateTimeOffset GeneratedAt, IReadOnlyList<Section> Categories,
        IReadOnlyList<string> Notices);

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<PrivacyExtractPayload>(ctx.PayloadJson, JsonDefaults.Web)
                ?? throw new InvalidOperationException("payload inválido");
        await ctx.SetTotalAsync(1, ct);
        var extract = await ctx.InRequesterScopeAsync(async (db, sp) =>
        {
            var c = await db.PrivacyCases.AsNoTracking().SingleOrDefaultAsync(x => x.TenantId == ctx.TenantId && x.Id == p.CaseId, ct);
            if (c is null) return null;
            var subject = new PrivacySubject(c.TenantId, c.ClientId, c.Id, sp.GetRequiredService<PrivacyProtector>().Unprotect(c.SubjectRef));
            var sections = new List<Section>();
            foreach (var s in sp.GetServices<IPersonalDataSource>().Where(s => s.Supports.HasFlag(PersonalDataSupport.Extract)))
                sections.Add(new Section(s.Category, s.Label, await s.ExtractAsync(db, subject, ct)));
            return new Extract(c.Protocol, c.CaseType, sp.GetRequiredService<TimeProvider>().GetUtcNow(), sections,
                [PrivacyNotices.IssuedDocuments]);
        }, ct);
        if (extract is null)
        {
            await ctx.RunItemAsync("extrato", (_, _) => Task.FromResult(ItemResult.Failed("NAO_ENCONTRADO")), ct);
            return;
        }
        await using var tmp = TempFiles.Create();
        await JsonSerializer.SerializeAsync(tmp, extract, new JsonSerializerOptions(JsonDefaults.Web) { WriteIndented = true }, ct);
        tmp.Position = 0;
        await ctx.SaveResultAsync(tmp, $"extrato-{extract.Protocol}.json", "application/json", ct);
        await ctx.RunItemAsync("extrato", (_, _) => Task.FromResult(ItemResult.Done(p.CaseId)), ct);
    }
}
