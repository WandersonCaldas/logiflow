using System.Globalization;
using System.Linq.Expressions;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Infrastructure.Security;
using LogiFlow.Api.Modules.Auditoria.Data;
using LogiFlow.Api.Modules.Notificacoes.Jobs;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Auditoria.Privacy;

/// <summary>Cifra da referência do titular e das evidências (Data Protection, propósito próprio).</summary>
public sealed class PrivacyProtector(IDataProtectionProvider provider)
{
    private readonly IDataProtector _p = provider.CreateProtector("LogiFlow.Auditoria.Privacy.v1");
    public string Protect(string plain) => _p.Protect(plain);
    public string Unprotect(string cipher) => _p.Unprotect(cipher);
}

/// <summary>Máquina de estados do caso (docs/modulos/24-auditoria.md · Estados e transições).</summary>
public static class PrivacyRules
{
    public static readonly string[] Types = ["access", "correction", "portability", "block", "elimination"];
    public static readonly string[] Statuses = ["received", "verified", "in-analysis", "approved", "denied", "executed", "responded", "closed"];
    public static readonly string[] Actions = ["verify", "hold", "release-hold", "propose", "approve", "reject", "execute", "respond"];

    /// <summary>Tipos de descarte irreversível: dupla validação e bloqueio por retenção legal.</summary>
    public static bool IsIrreversible(string caseType) => caseType == "elimination";

    /// <summary>Transição de estado do comando; null quando o comando não altera o estado (marca de retenção).</summary>
    public static string? Next(string action, string status) => (action, status) switch
    {
        ("verify", "received") => "verified",
        ("propose", "verified") => "in-analysis",
        ("approve", "in-analysis") => "approved",
        ("reject", "verified" or "in-analysis") => "denied",
        ("execute", "approved") => "executed",
        ("respond", "executed" or "denied") => "responded",
        // Encerramento: nova resposta sobre caso respondido confirma o encerramento (sem ação "close" no contrato).
        ("respond", "responded") => "closed",
        ("hold" or "release-hold", not "closed") => status,
        _ => throw Errors.State("Ação não permitida no estado atual do caso."),
    };
}

/// <summary>
/// RF-24-02 · solicitações de titular, retenção legal e anonimização controlada (EP-24-04..07). Toda mudança grava
/// linha do tempo e trilha na mesma transação; a referência do titular é cifrada e nunca registrada em claro.
/// </summary>
public sealed class PrivacyService(
    AppDbContext db, RequestContext rc, AuditWriter audit, Idempotency idempotency, PrivacyProtector protector,
    IEnumerable<IPersonalDataSource> sources, JobService jobs, SecurityEventWriter security, TimeProvider clock)
{
    /// <summary>Recusa relevante (NT-07): o comando é desfeito, mas a tentativa fica na trilha restrita de segurança.</summary>
    private async Task<Exception> DeniedAsync(string eventType, string outcome, string detail)
    {
        await security.WriteAsync(eventType, outcome, null, rc.CorrelationId);
        return Errors.Rule(detail);
    }

    private const string DualControl = "A anonimização exige aprovação por outra pessoa, diferente de quem propôs.";

    private static readonly Dictionary<string, Expression<Func<PrivacyCase, object>>> Sort = new()
    {
        ["createdAt"] = c => c.CreatedAt, ["receivedAt"] = c => c.ReceivedAt, ["dueDate"] = c => c.DueDate,
        ["status"] = c => c.Status, ["protocol"] = c => c.Protocol, ["caseType"] = c => c.CaseType,
    };

    private IQueryable<PrivacyCase> Cases()
    {
        var tenant = rc.RequireTenant();
        return db.PrivacyCases.Where(c => c.TenantId == tenant);
    }

    public static PrivacyView ToView(PrivacyCase c) => new(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.ClientId, c.CaseType, c.ReceivedAt,
        c.DueDate, c.Status, c.LegalHold, c.ReviewerId, c.Protocol);

    // ------------------------------------------------------------------ consultas

    public Task<Page<PrivacyView>> ListAsync(PageQuery page, string? clientId, string? type, string? status, string? from, string? to,
        bool? legalHold, CancellationToken ct)
    {
        var search = page.Validate(Sort.Keys);
        if (type is not null && !PrivacyRules.Types.Contains(type)) throw Errors.Field("/type", "invalido", "Tipo desconhecido.");
        if (status is not null && !PrivacyRules.Statuses.Contains(status)) throw Errors.Field("/status", "invalido", "Situação desconhecida.");
        Guid? client = null;
        if (!string.IsNullOrWhiteSpace(clientId))
            client = Guid.TryParse(clientId, out var g) ? g : throw Errors.Field("/clientId", "invalido", "Identificador inválido.");
        var q = Cases().AsNoTracking();
        if (client is { } cid) q = q.Where(c => c.ClientId == cid);
        if (type is not null) q = q.Where(c => c.CaseType == type);
        if (status is not null) q = q.Where(c => c.Status == status);
        if (legalHold is { } lh) q = q.Where(c => c.LegalHold == lh);
        if (from is not null)
        {
            var f = AuditTrailService.ParseBound("/from", from, end: false);
            q = q.Where(c => c.ReceivedAt >= f);
        }
        if (to is not null)
        {
            var t = AuditTrailService.ParseBound("/to", to, end: true);
            q = q.Where(c => c.ReceivedAt < t);
        }
        if (search is not null) q = q.Where(c => EF.Functions.ILike(c.Protocol, "%" + search + "%"));
        return q.ToPageAsync(page, Sort, c => c.Id, c => new PrivacyView(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.ClientId,
            c.CaseType, c.ReceivedAt, c.DueDate, c.Status, c.LegalHold, c.ReviewerId, c.Protocol), ct: ct);
    }

    /// <summary>EP-24-05 · detalhe com linha do tempo. Leitura sensível: registrada na trilha.</summary>
    public async Task<PrivacyDetail> DetailAsync(Guid id, CancellationToken ct)
    {
        var c = await Cases().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        var tenant = c.TenantId;
        var timeline = await db.PrivacyActions.AsNoTracking().Where(a => a.TenantId == tenant && a.CaseId == id)
            .OrderBy(a => a.OccurredAt).ThenBy(a => a.Id)
            .Select(a => new PrivacyTimelineEntry(a.Action, a.OccurredAt, a.Reason, a.ActorId)).ToListAsync(ct);
        audit.Record("privacidade.caso.consultar", "privacy_case", c.Id, clientId: c.ClientId);
        await db.SaveChangesAsync(ct);
        return new PrivacyDetail(c.Id, c.Version, c.CreatedAt, c.UpdatedAt, c.ClientId, c.CaseType, c.ReceivedAt, c.DueDate, c.Status,
            c.LegalHold, c.ReviewerId, c.Protocol, c.ApproverId,
            timeline.Select(t => t with { Reason = AuditMasking.MaskText(t.Reason) }).ToList(), c.SubjectHint);
    }

    // ------------------------------------------------------------------ comandos

    /// <summary>EP-24-06 · registra caso recebido em canal do controlador.</summary>
    public async Task<PrivacyView> CreateAsync(PrivacyCreateRequest req, CancellationToken ct)
    {
        var type = req.Type.Trim();
        if (!PrivacyRules.Types.Contains(type)) throw Errors.Field("/type", "invalido", "Tipo de solicitação desconhecido.");
        var subject = req.SubjectRef.Trim();
        if (subject.Length < 3) throw Errors.Field("/subjectRef", "invalido", "Informe a referência do titular.");
        var channel = req.Channel.Trim();
        var reason = req.Reason.Trim();
        if (reason.Length == 0) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo.");
        var due = req.DueDate ?? throw Errors.Field("/dueDate", "obrigatorio", "Informe o prazo.");
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, AuditTrailService.LocalZone).DateTime);
        if (due < today) throw Errors.Field("/dueDate", "invalido", "O prazo não pode estar no passado.");
        if (due > today.AddYears(1)) throw Errors.Field("/dueDate", "invalido", "Prazo acima de um ano.");

        // Hash canônico sem a referência em claro (o registro de replay não guarda segredo).
        var canonical = new { type, req.ClientId, subject = Idempotency.HashOf("subject", subject), channel, due, reason };
        var (result, _) = await idempotency.RunAsync("privacidade.caso.registrar", canonical, async () =>
        {
            var tenant = rc.RequireTenant();
            if (req.ClientId is { } cid && !await db.Clients.AnyAsync(c => c.TenantId == tenant && c.Id == cid, ct))
                throw Errors.Field("/clientId", "invalido", "Cliente não encontrado.");
            var id = Guid.CreateVersion7();
            var c = new PrivacyCase
            {
                Id = id, TenantId = tenant, ClientId = req.ClientId, CaseType = type, SubjectRef = protector.Protect(subject),
                SubjectHint = AuditMasking.Hint(subject), Channel = channel, ReceivedAt = now, DueDate = due, Status = "received",
                Reason = reason, Protocol = ProtocolFor(id, now),
            };
            db.PrivacyCases.Add(c);
            db.PrivacyActions.Add(NewAction(c, "receive", "", "received", reason, null, null));
            audit.Record("privacidade.caso.registrar", "privacy_case", id,
                [new FieldChange("caseType", null, type), new FieldChange("channel", null, channel),
                 new FieldChange("dueDate", null, due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                 new FieldChange("status", null, "received")], AuditMasking.MaskText(reason), clientId: req.ClientId);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(id.ToString(), 201);
        }, ct);
        var created = await Cases().AsNoTracking().SingleOrDefaultAsync(x => x.Id == Guid.Parse(result.ResultRef!), ct)
                      ?? throw Errors.NotFound();
        return ToView(created);
    }

    /// <summary>EP-24-07 · comando sobre o caso (If-Match obrigatório; Idempotency-Key).</summary>
    public async Task<PrivacyView> ActAsync(Guid id, PrivacyActionRequest req, HttpRequest http, CancellationToken ct)
    {
        var action = req.Action.Trim();
        if (!PrivacyRules.Actions.Contains(action)) throw Errors.Field("/action", "invalido", "Ação desconhecida.");
        var reason = req.Reason.Trim();
        if (reason.Length == 0) throw Errors.Field("/reason", "obrigatorio", "Informe o motivo.");
        var evidence = string.IsNullOrWhiteSpace(req.EvidenceRef) ? null : req.EvidenceRef.Trim();
        var resolution = string.IsNullOrWhiteSpace(req.Resolution) ? null : req.Resolution.Trim();

        var canonical = new { id, action, reason, evidence = evidence is null ? null : Idempotency.HashOf("evidence", evidence), resolution };
        await idempotency.RunAsync("privacidade.caso." + action, canonical, async () =>
        {
            var c = await Cases().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
            ETags.RequireMatch(http, c.Version);
            await ApplyAsync(c, action, reason, evidence, resolution, ct);
            await db.SaveChangesAsync(ct);
            return new Idempotency.Replay(c.Id.ToString(), 200);
        }, ct);
        var current = await Cases().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Errors.NotFound();
        return ToView(current);
    }

    private async Task ApplyAsync(PrivacyCase c, string action, string reason, string? evidence, string? resolution, CancellationToken ct)
    {
        var from = c.Status;
        var to = PrivacyRules.Next(action, from)!;
        var me = rc.RequireMembership();
        var account = rc.RequireAccount();
        var changes = new List<FieldChange>();
        var effects = new List<FieldChange>();

        switch (action)
        {
            case "verify":
                if (evidence is null) throw Errors.Field("/evidenceRef", "obrigatorio", "Informe a referência da verificação de identidade.");
                c.ReviewerId = me;
                break;
            case "propose":
                if (resolution is null) throw Errors.Field("/resolution", "obrigatorio", "Descreva a decisão proposta.");
                c.ProposerId = me;
                c.ProposerAccountId = account;
                c.Proposal = resolution;
                break;
            case "approve":
                // Dupla validação para descarte irreversível: identidade de conta, inclusive entre vínculos/papéis.
                if (PrivacyRules.IsIrreversible(c.CaseType) && c.ProposerAccountId == account)
                    throw await DeniedAsync("privacy-dual-control", "denied", DualControl);
                c.ApproverId = me;
                c.ApproverAccountId = account;
                break;
            case "reject":
                break;
            case "execute":
                effects = await ExecuteAsync(c, ct);
                break;
            case "respond":
                if (resolution is null) throw Errors.Field("/resolution", "obrigatorio", "Registre a resposta ao solicitante.");
                break;
            case "hold":
                if (c.LegalHold) throw Errors.State("O caso já está sob retenção legal.");
                c.LegalHold = true;
                db.LegalHolds.Add(new LegalHold
                {
                    TenantId = c.TenantId, ClientId = c.ClientId, CaseId = c.Id, Reason = reason, PlacedBy = me,
                    PlacedAt = clock.GetUtcNow(), Active = true,
                });
                changes.Add(new FieldChange("legalHold", "false", "true"));
                break;
            case "release-hold":
                if (!c.LegalHold) throw Errors.State("O caso não está sob retenção legal.");
                c.LegalHold = false;
                var now = clock.GetUtcNow();
                foreach (var h in await db.LegalHolds.Where(h => h.TenantId == c.TenantId && h.CaseId == c.Id && h.Active).ToListAsync(ct))
                {
                    h.Active = false;
                    h.ReleasedAt = now;
                    h.ReleasedBy = me;
                    h.ReleaseReason = reason;
                }
                changes.Add(new FieldChange("legalHold", "true", "false"));
                break;
        }

        if (to != from)
        {
            c.Status = to;
            changes.Insert(0, new FieldChange("status", from, to));
        }
        var protectedEvidence = evidence is null ? null : protector.Protect(evidence);
        db.PrivacyActions.Add(NewAction(c, action, from, to, reason, protectedEvidence, resolution, evidence));
        // Trilha: sem referência do titular nem evidência; efeitos só como contagem por categoria.
        audit.Record("privacidade.caso." + action, "privacy_case", c.Id, changes.Concat(effects), AuditMasking.MaskText(reason),
            clientId: c.ClientId);
    }

    /// <summary>Executa a decisão vigente nas fontes registradas. Retenção legal impede descarte.</summary>
    private async Task<List<FieldChange>> ExecuteAsync(PrivacyCase c, CancellationToken ct)
    {
        if (c.ApproverId is null) throw Errors.Rule("Execução exige decisão de deferimento vigente.");
        if (PrivacyRules.IsIrreversible(c.CaseType))
        {
            if (c.ProposerAccountId == c.ApproverAccountId)
                throw await DeniedAsync("privacy-dual-control", "denied", DualControl);
            if (c.LegalHold || await HeldAsync(c, ct))
                throw await DeniedAsync("privacy-legal-hold", "blocked",
                    "Retenção legal ativa impede a eliminação. Restrinja o acesso (bloqueio) e documente.");
        }

        var subject = new PrivacySubject(c.TenantId, c.ClientId, c.Id, protector.Unprotect(c.SubjectRef));
        var effects = new List<FieldChange>();
        switch (c.CaseType)
        {
            case "access":
            case "portability":
                var job = await jobs.EnqueueAsync(PrivacyExtractJob.KindName, new PrivacyExtractPayload(c.Id), sourceId: c.Id, ct: ct);
                effects.Add(new FieldChange("extractJobId", null, job.Id.ToString()));
                break;
            case "block":
                foreach (var s in sources.Where(s => s.Supports.HasFlag(PersonalDataSupport.Restrict)))
                    effects.Add(new FieldChange("restricted:" + s.Category, null, (await s.RestrictAsync(db, subject, ct)).ToString(CultureInfo.InvariantCulture)));
                // Fontes sem bloqueio próprio (snapshots de pedidos já emitidos) ficam registradas como não aplicáveis.
                var noRestrict = sources.Where(s => !s.Supports.HasFlag(PersonalDataSupport.Restrict)).Select(s => s.Category).Order(StringComparer.Ordinal).ToList();
                if (noRestrict.Count > 0) effects.Add(new FieldChange("restrictNotApplicable", null, string.Join(",", noRestrict)));
                break;
            case "elimination":
                foreach (var s in sources.Where(s => s.Supports.HasFlag(PersonalDataSupport.Anonymize)))
                    effects.Add(new FieldChange("anonymized:" + s.Category, null, (await s.AnonymizeAsync(db, subject, ct)).ToString(CultureInfo.InvariantCulture)));
                // PDFs já emitidos são preservados (D18/D21): registrado na decisão para a resposta ao titular.
                effects.Add(new FieldChange("preserved", null, "documentos-emitidos-pdf"));
                break;
            case "correction":
                // Correção é aplicada no módulo dono do dado pelo fluxo próprio; aqui fica a decisão registrada.
                effects.Add(new FieldChange("correction", null, "registrada"));
                break;
        }
        return effects;
    }

    /// <summary>
    /// Retenção legal ativa que alcança o caso: do próprio caso, do cliente do titular ou da empresa toda sem categoria
    /// (hold de empresa restrito a uma categoria de retenção só impede o expurgo daquela categoria).
    /// </summary>
    private Task<bool> HeldAsync(PrivacyCase c, CancellationToken ct) =>
        db.LegalHolds.AnyAsync(h => h.TenantId == c.TenantId && h.Active &&
                                    (h.CaseId == c.Id || (c.ClientId != null && h.ClientId == c.ClientId) ||
                                     (h.ClientId == null && h.CaseId == null && h.Category == null)), ct);

    private PrivacyAction NewAction(PrivacyCase c, string action, string from, string to, string reason, string? evidenceProtected,
        string? resolution, string? evidencePlain = null) => new()
    {
        Id = Guid.CreateVersion7(), TenantId = c.TenantId, ClientId = c.ClientId, CaseId = c.Id, Action = action, FromStatus = from,
        ToStatus = to, Reason = reason, EvidenceRef = evidenceProtected,
        EvidenceHint = evidencePlain is null ? null : AuditMasking.Hint(evidencePlain), Resolution = resolution,
        ActorId = rc.RequireMembership(), ActorAccountId = rc.RequireAccount(), OccurredAt = clock.GetUtcNow(),
    };

    public static string ProtocolFor(Guid id, DateTimeOffset at)
    {
        var local = TimeZoneInfo.ConvertTime(at, AuditTrailService.LocalZone);
        return $"PRV-{local:yyyyMMdd}-{id.ToString("N")[^6..].ToUpperInvariant()}";
    }
}
