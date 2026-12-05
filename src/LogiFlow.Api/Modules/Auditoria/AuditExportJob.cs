using System.Globalization;
using System.Text;
using System.Text.Json;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Auditoria;

/// <summary>
/// Exportação da trilha (EP-24-03) via jobs do M23: roda no escopo RLS do solicitante (grants relidos no consumo),
/// lê em blocos por chave (memória limitada), grava CSV mascarado em arquivo temporário e publica o resultado no bucket
/// de artefatos com TTL de 7 dias (D04). Sem segredos, sem outro tenant e sem filiais fora do alcance.
/// </summary>
public sealed class AuditExportJob : IJobHandler
{
    public const string KindName = "auditoria.exportacao";
    public const int MaxRows = 100_000;
    private const int Chunk = 1_000;

    public string Kind => KindName;
    public string Label => "Exportação da trilha de auditoria";
    public string? AdminCapability => "auditoria.export";
    public string? ClientCapability => null;
    public TimeSpan ResultTtl => TimeSpan.FromDays(7);

    public static readonly string[] Header =
        ["occurredAt", "action", "outcome", "resourceType", "resourceId", "actorId", "serviceActor", "correlationId", "requestId", "reason", "changes"];

    public async Task ExecuteAsync(JobContext ctx, CancellationToken ct)
    {
        var p = JsonSerializer.Deserialize<AuditExportPayload>(ctx.PayloadJson, JsonDefaults.Web)
                ?? throw new InvalidOperationException("payload inválido");
        var criteria = new AuditCriteria(p.From, p.To, p.BranchId, p.ActorId, p.Action, p.Entity, p.CorrelationId);
        await ctx.SetTotalAsync(1, ct);

        var total = await ctx.InRequesterScopeAsync((db, sp) =>
            AuditTrailService.Apply(AuditTrailService.Scoped(db, sp.GetRequiredService<RequestContext>()), criteria).LongCountAsync(ct), ct);
        if (total > MaxRows)
        {
            await ctx.RunItemAsync("csv", (_, _) => Task.FromResult(ItemResult.Failed("LOTE_GRANDE")), ct);
            return;
        }

        await using var tmp = TempFiles.Create();
        var rows = 0;
        await using (var writer = new StreamWriter(tmp, new UTF8Encoding(true), leaveOpen: true))
        {
            await writer.WriteLineAsync(string.Join(';', Header));
            while (true)
            {
                var skip = rows;
                var chunk = await ctx.InRequesterScopeAsync(async (db, sp) =>
                    await AuditTrailService.Apply(AuditTrailService.Scoped(db, sp.GetRequiredService<RequestContext>()), criteria)
                        .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id).Skip(skip).Take(Chunk).ToListAsync(ct), ct);
                if (chunk.Count == 0) break;
                foreach (var e in chunk) await writer.WriteLineAsync(Line(AuditTrailService.ToView(e)));
                rows += chunk.Count;
                if (chunk.Count < Chunk) break;
            }
        }
        tmp.Position = 0;
        await ctx.SaveResultAsync(tmp, $"trilha-auditoria-{p.From:yyyyMMdd}-{p.To:yyyyMMdd}.csv", "text/csv", ct);
        await ctx.RunItemAsync("csv", (_, _) => Task.FromResult(ItemResult.Done(json: $"{{\"rows\":{rows}}}")), ct);
    }

    public static string Line(AuditView v) => string.Join(';', new[]
    {
        v.OccurredAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), v.Action, v.Outcome, v.ResourceType,
        v.ResourceId?.ToString(), v.ActorId?.ToString(), v.ServiceActor, v.CorrelationId, v.RequestId, v.Reason,
        string.Join(" | ", v.Changes.Select(c => $"{c.Field}: {c.Before ?? "∅"} → {c.After ?? "∅"}")),
    }.Select(Cell));

    /// <summary>Célula CSV com aspas e neutralização de fórmulas (=, +, -, @, tab, CR).</summary>
    public static string Cell(string? v)
    {
        if (string.IsNullOrEmpty(v)) return "";
        if (v[0] is '=' or '+' or '-' or '@' or '\t' or '\r') v = "'" + v;
        return v.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + v.Replace("\"", "\"\"") + "\"" : v;
    }
}
