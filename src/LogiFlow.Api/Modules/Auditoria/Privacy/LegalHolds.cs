using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Auditoria.Data;
using LogiFlow.Api.Modules.Auditoria.Retention;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Auditoria.Privacy;

/// <summary>
/// RF-24-02 · RN-24-03 · retenção legal da empresa toda ou por cliente e/ou categoria de retenção, independente de caso de
/// titular (o hold originado em caso continua no EP-24-07). Impede descarte: o executor de retenção pula os registros
/// alcançados e a eliminação de titular fica bloqueada pelo hold sem categoria que alcança o caso. Aplicar e liberar
/// gravam trilha na mesma transação; liberação é registrada, nunca apagada.
/// </summary>
public sealed class LegalHoldService(
    AppDbContext db, RequestContext rc, AuditWriter audit, Idempotency idempotency, IEnumerable<IRetentionPolicy> policies, TimeProvider clock)
{
    public const string AuditPlace = "privacidade.retencao-legal.aplicar";
    public const string AuditRelease = "privacidade.retencao-legal.liberar";

    private static readonly Dictionary<string, Expression<Func<LegalHold, object>>> Sort = new()
    {
        ["placedAt"] = h => h.PlacedAt, ["createdAt"] = h => h.CreatedAt, ["category"] = h => h.Category!, ["active"] = h => h.Active,
    };

    private IQueryable<LegalHold> Holds()
    {
        var tenant = rc.RequireTenant();
        return db.LegalHolds.Where(h => h.TenantId == tenant);
    }

    public static string ScopeOf(LegalHold h) => h.CaseId is not null ? "case" : h.ClientId is not null ? "client" : "company";

    public static LegalHoldView ToView(LegalHold h) => new(h.Id, h.Version, h.CreatedAt, h.UpdatedAt, ScopeOf(h), h.ClientId, h.CaseId,
        h.Category, AuditMasking.MaskText(h.Reason), h.PlacedBy, h.PlacedAt, h.Active, h.ReleasedBy, h.ReleasedAt,
        h.ReleaseReason is null ? null : AuditMasking.MaskText(h.ReleaseReason));

    /// <summary>Lista retenções legais do tenant (padrão: ativas primeiro, mais recentes).</summary>
    public async Task<Page<LegalHoldView>> ListAsync(PageQuery page, bool? active, string? clientId, string? category, CancellationToken ct)
    {
        page.Validate(Sort.Keys);
        var q = Holds().AsNoTracking();
        if (active is { } a) q = q.Where(h => h.Active == a);
        if (!string.IsNullOrWhiteSpace(clientId))
        {
            var c = Guid.TryParse(clientId, out var g) ? g : throw Errors.Field("/clientId", "invalido", "Identificador inválido.");
            q = q.Where(h => h.ClientId == c);
        }
        if (!string.IsNullOrWhiteSpace(category)) q = q.Where(h => h.Category == category);
        var result = await q.ToPageAsync(page, Sort, h => h.Id, h => h, defaultSort: "-placedAt", ct: ct);
        return new Page<LegalHoldView>(result.Items.Select(ToView).ToList(), result.PageNumber, result.PageSize, result.Total);
    }

    /// <summary>Aplica retenção legal de empresa (sem cliente) ou de cliente, para todas as categorias ou uma categoria registrada.</summary>
    public async Task<LegalHoldView> CreateAsync(LegalHoldCreateRequest req, CancellationToken ct)
    {
        var reason = req.Reason.Trim();
        if (reason.Length == 0) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo.");
        var category = string.IsNullOrWhiteSpace(req.Category) ? null : req.Category.Trim();
        if (category is not null && policies.All(p => p.Category != category))
            throw Errors.Field("/category", "invalido", "Categoria de retenção desconhecida.");

        var canonical = new { req.ClientId, category, reason };
        var (result, _) = await idempotency.RunAsync("privacidade.retencao-legal.aplicar", canonical, async () =>
        {
            var tenant = rc.RequireTenant();
            if (req.ClientId is { } cid && !await db.Clients.AnyAsync(c => c.TenantId == tenant && c.Id == cid, ct))
                throw Errors.Field("/clientId", "invalido", "Cliente não encontrado.");
            if (await Holds().AnyAsync(h => h.Active && h.CaseId == null && h.ClientId == req.ClientId && h.Category == category, ct))
                throw Errors.State("Já existe retenção legal ativa com o mesmo escopo.");
            var h = new LegalHold
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, ClientId = req.ClientId, Category = category, Reason = reason,
                PlacedBy = rc.RequireMembership(), PlacedAt = clock.GetUtcNow(), Active = true,
            };
            db.LegalHolds.Add(h);
            audit.Record(AuditPlace, "legal_hold", h.Id,
                [new FieldChange("scope", null, ScopeOf(h)), new FieldChange("category", null, category ?? "todas"), new FieldChange("active", null, "true")],
                AuditMasking.MaskText(reason), clientId: req.ClientId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(h.Id.ToString(), 201);
        }, ct);
        var created = await Holds().AsNoTracking().SingleOrDefaultAsync(h => h.Id == Guid.Parse(result.ResultRef!), ct) ?? throw Errors.NotFound();
        return ToView(created);
    }

    /// <summary>Libera retenção legal de empresa ou cliente (If-Match). Hold de caso é liberado na tratativa (EP-24-07).</summary>
    public async Task<LegalHoldView> ReleaseAsync(Guid id, LegalHoldReleaseRequest req, HttpRequest http, CancellationToken ct)
    {
        var reason = req.Reason.Trim();
        if (reason.Length == 0) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo.");
        await idempotency.RunAsync("privacidade.retencao-legal.liberar", new { id, reason }, async () =>
        {
            var h = await Holds().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
            ETags.RequireMatch(http, h.Version);
            if (h.CaseId is not null) throw Errors.State("Retenção originada em solicitação de titular: libere pela tratativa do caso.");
            if (!h.Active) throw Errors.State("A retenção legal já foi liberada.");
            h.Active = false;
            h.ReleasedAt = clock.GetUtcNow();
            h.ReleasedBy = rc.RequireMembership();
            h.ReleaseReason = reason;
            audit.Record(AuditRelease, "legal_hold", h.Id,
                [new FieldChange("active", "true", "false"), new FieldChange("scope", null, ScopeOf(h)), new FieldChange("category", null, h.Category ?? "todas")],
                AuditMasking.MaskText(reason), clientId: h.ClientId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(h.Id.ToString(), 200);
        }, ct);
        var current = await Holds().AsNoTracking().SingleOrDefaultAsync(h => h.Id == id, ct) ?? throw Errors.NotFound();
        return ToView(current);
    }
}
