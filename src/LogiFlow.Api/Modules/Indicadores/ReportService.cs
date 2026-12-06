using System.Linq.Expressions;
using System.Text.Json.Nodes;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Indicadores;

/// <summary>Payload do job de exportação (metadados do job: tipo, formato, filtros e projeção).</summary>
public sealed record ReportExportPayload(string Type, string Format, ReportFilter Filters, string Projection, DateOnly From, DateOnly To);

/// <summary>M20 · relatórios (EP-20-09/11) e enfileiramento das exportações (EP-20-10/12).</summary>
public sealed class ReportService(ReportSource source, RequestContext rc, JobService jobs)
{
    public static readonly IReadOnlySet<string> Formats = new HashSet<string> { "csv", "xlsx" };

    private static Dictionary<string, Expression<Func<ReportRecord, object>>> SortFor(ReportType t) => t.Snapshot
        ? new() { ["volumeCode"] = r => r.VolumeCode!, ["lastMovedAt"] = r => r.At }
        : new() { [t.Cut] = r => r.At, ["ref"] = r => (t.Financial ? r.Number : r.Ref)! };

    public async Task<Page<JsonObject>> PageAsync(string type, PageQuery page, ReportFilter filter, CancellationToken ct)
    {
        var t = ReportCatalog.Resolve(type, rc.Portal == "client");
        var sort = SortFor(t);
        var search = page.Validate(sort.Keys.ToList());
        var criteria = source.Validate(type, filter, search);
        var query = await source.QueryAsync(criteria, ct);
        var result = await query.ToPageAsync(page, sort, r => r.Id, r => r, defaultSort: t.Snapshot ? "volumeCode" : "-" + t.Cut, ct: ct);
        return new Page<JsonObject>(result.Items.Select(r => Row(t, r, criteria.Client, rc)).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    /// <summary>ReportRow: type, id e as colunas v1 do tipo na ordem do catálogo; internos omitidos no cliente e mascarados sem grant.</summary>
    public static JsonObject Row(ReportType t, ReportRecord r, bool client, RequestContext rc)
    {
        var o = new JsonObject { ["type"] = t.Key, ["id"] = r.Id.ToString() };
        foreach (var c in t.ColumnsFor(client))
        {
            var v = Masked(c, r, rc);
            if (v is not null) o[c.Name] = ReportCatalog.Json(c, v);
        }
        return o;
    }

    public static object? Masked(ReportColumn c, ReportRecord r, RequestContext rc) => c.Capability is { } cap && !rc.Has(cap) ? null : c.Get(r);

    /// <summary>
    /// Enfileira a exportação (202 JobRef): grants e filtros validados agora, relidos no consumo do job e no download.
    /// Acima de 100 mil linhas → 413 LOTE_GRANDE já no pedido.
    /// </summary>
    public async Task<JobRef> EnqueueAsync(string type, ExportInput input, CancellationToken ct)
    {
        var format = (input.Format ?? "").Trim().ToLowerInvariant();
        if (!Formats.Contains(format)) throw Errors.Field("/format", "invalido", "Use csv ou xlsx.");
        var filter = input.Filters ?? new ReportFilter();
        var criteria = source.Validate(type, filter, null);
        var total = await (await source.QueryAsync(criteria, ct)).LongCountAsync(ct);
        if (total > ReportCatalog.MaxExportRows)
            throw new ProblemException(413, "LOTE_GRANDE", "A exportação passa de 100 mil linhas. Reduza o período ou aplique filtros.");
        var payload = new ReportExportPayload(criteria.Type.Key, format, filter with { From = criteria.From, To = criteria.To }, criteria.Type.Projection,
            criteria.From, criteria.To);
        return await jobs.EnqueueAsync(ReportExportJob.KindName, payload, branchId: rc.Portal == "client" ? null : filter.BranchId, total: 1, ct: ct);
    }
}
