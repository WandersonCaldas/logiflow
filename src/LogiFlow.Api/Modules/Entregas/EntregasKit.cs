using System.Globalization;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Cadastros;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Notificacoes.Outbox;
using LogiFlow.Api.Modules.Operacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>
/// Apoio comum dos serviços do PK-09 (sem HttpContext: os mesmos comandos rodam em itens de lote do M23): carga de
/// encomenda/volumes no escopo, instante ocorrido, evidências do M23, eventos publicados (M23, respeitando a restrição
/// de contato do M24), eventos estáveis de execução (PK-10/PK-11), relógio de SLA e custódia.
/// </summary>
public sealed class EntregasKit(OpsKit ops, IOperationalSettings settings, IClientCatalog clients, IServiceCatalog services, ISlaClockService clocks,
    OutboxPublisher outbox)
{
    public OpsKit Ops => ops;
    public AppDbContext Db => ops.Db;
    public Guid Tenant => ops.Tenant;
    public DateTimeOffset Now => ops.Now;
    public AuditWriter Audit => ops.Audit;
    public IOperationalSettings Settings => settings;
    public IServiceCatalog Services => services;

    /// <summary>Supervisor operacional (TA/OS): correção de sucesso, entrega direta, decisões e perdas.</summary>
    public bool Supervisor => ops.Rc.Has("entregas.reverse");

    // ---------------------------------------------------------------- encomenda e volumes

    /// <summary>Encomenda visível (RLS) e, para comandos administrativos, na filial comercial do alcance.</summary>
    public async Task<Shipment> ShipmentAsync(Guid id, bool forCommand, CancellationToken ct, bool track = true)
    {
        var tenant = Tenant;
        var q = Db.Set<Shipment>().Where(s => s.TenantId == tenant && s.Id == id);
        var s = await (track ? q : q.AsNoTracking()).SingleOrDefaultAsync(ct) ?? throw Errors.NotFound();
        if (forCommand && !ops.ClientPortal && !ops.InScope(s.BranchId)) throw Errors.NotFound();
        return s;
    }

    public async Task<List<Volume>> VolumesAsync(Guid shipmentId, CancellationToken ct, bool track = false)
    {
        var tenant = Tenant;
        var q = Db.Set<Volume>().Where(v => v.TenantId == tenant && v.ShipmentId == shipmentId).OrderBy(v => v.Ordinal);
        return await (track ? q : q.AsNoTracking()).ToListAsync(ct);
    }

    /// <summary>IDs declarados (sem repetição) que pertencem à encomenda; fora dela → 400 por posição.</summary>
    public static List<Volume> Pick(IReadOnlyList<Volume> all, IReadOnlyList<Guid>? ids, string field = "/volumeIds")
    {
        var list = ids ?? [];
        if (list.Count == 0) throw Errors.Field(field, "obrigatorio", "Informe ao menos um volume.");
        if (list.Count > 100) throw Errors.Field(field, "limite", "Use até 100 volumes por comando.");
        if (list.Distinct().Count() != list.Count) throw Errors.Field(field, "duplicado", "Volume repetido.");
        var result = new List<Volume>();
        for (var i = 0; i < list.Count; i++)
        {
            var v = all.SingleOrDefault(x => x.Id == list[i]) ?? throw Errors.Field($"{field}/{i}", "inexistente", "Volume não pertence à encomenda.");
            result.Add(v);
        }
        return result.OrderBy(v => v.Ordinal).ToList();
    }

    public async Task<DateTimeOffset> OccurredAsync(DateTimeOffset? occurredAt, CancellationToken ct, string field = "/occurredAt")
    {
        if (occurredAt is not { } at) throw Errors.Field(field, "obrigatorio", "Informe quando ocorreu.");
        var now = Now;
        if (at > now + TimeSpan.FromMinutes(5)) throw Errors.Field(field, "futuro", "O horário não pode estar no futuro.");
        var s = await settings.ResolveAsync(now, ct);
        if (at < now - TimeSpan.FromHours(s.MaxBackdateHours))
            throw Errors.Field(field, "retroativo", $"Registro retroativo limitado a {s.MaxBackdateHours} h.");
        return at;
    }

    /// <summary>Ocorrido não anterior ao último movimento físico de cada volume.</summary>
    public static void NotBeforeLastMovement(IEnumerable<Volume> volumes, DateTimeOffset at, string field = "/occurredAt")
    {
        foreach (var v in volumes)
        {
            if (v.LastMovementAt is { } last && at < last)
                throw Errors.Field(field, "retroativo", $"O horário é anterior ao último movimento do volume {v.Code} ({OpsKit.Local(last)}).");
        }
    }

    public async Task<ServiceSnapshot> ServiceAsync(Shipment s, CancellationToken ct) =>
        await services.FindVersionAsync(s.ServiceId, ct) ?? throw Errors.Rule("O serviço da encomenda não está disponível.");

    // ---------------------------------------------------------------- tentativas

    /// <summary>Tentativas vigentes (sucesso/insucesso com algum volume não compensado).</summary>
    public async Task<int> EffectiveAttemptsAsync(Guid shipmentId, CancellationToken ct)
    {
        var tenant = Tenant;
        return await Db.Set<DeliveryAttempt>().CountAsync(a => a.TenantId == tenant && a.ShipmentId == shipmentId && a.Outcome != AttemptOutcomes.Reversal &&
                                                               Db.Set<AttemptVolume>().Any(v => v.TenantId == tenant && v.AttemptId == a.Id && v.Active), ct);
    }

    /// <summary>Tentativas concedidas pela supervisão nas tratativas aprovadas (D02: até uma adicional por padrão).</summary>
    public async Task<int> GrantedAttemptsAsync(Guid shipmentId, CancellationToken ct)
    {
        var tenant = Tenant;
        string[] approved = [ReverseStates.Approved, ReverseStates.Scheduled, ReverseStates.Executing, ReverseStates.Partial, ReverseStates.Completed];
        return await Db.Set<ReverseCase>().Where(c => c.TenantId == tenant && c.ShipmentId == shipmentId && approved.Contains(c.Status))
            .SumAsync(c => c.AttemptsGranted ?? 0, ct);
    }

    public async Task<int> AttemptLimitAsync(Shipment s, CancellationToken ct) =>
        Math.Max(1, (await ServiceAsync(s, ct)).MaxAttempts) + await GrantedAttemptsAsync(s.Id, ct);

    public async Task<int> NextAttemptNoAsync(Guid shipmentId, CancellationToken ct)
    {
        var tenant = Tenant;
        return (await Db.Set<DeliveryAttempt>().Where(a => a.TenantId == tenant && a.ShipmentId == shipmentId).MaxAsync(a => (int?)a.AttemptNo, ct) ?? 0) + 1;
    }

    // ---------------------------------------------------------------- evidências (M23)

    /// <summary>
    /// Arquivo do M23 utilizável como evidência: finalidade aceita, limpo, enviado pelo ator (se ainda sem dono) ou já do
    /// mesmo dono. Anexo em quarentena → 409 ARQUIVO_PENDENTE (não serve como prova).
    /// </summary>
    public async Task<FileAsset> EvidenceAsync(Guid? fileId, string field, IReadOnlyCollection<string> purposes, string ownerType, Guid? ownerId,
        CancellationToken ct, bool requireClean = true)
    {
        if (fileId is not { } id) throw Errors.Field(field, "obrigatorio", "Anexe a evidência.");
        var tenant = Tenant;
        var me = ops.Rc.RequireMembership();
        var f = await Db.Files.SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.Field(field, "inexistente", "Arquivo inexistente.");
        if (!purposes.Contains(f.Purpose)) throw Errors.Field(field, "invalido", $"Envie o arquivo com a finalidade {string.Join(" ou ", purposes)}.");
        if (f.OwnerId is not null && (f.OwnerType != ownerType || ownerId is null || f.OwnerId != ownerId))
            throw Errors.State("O arquivo já está vinculado a outro registro.");
        if (f.OwnerId is null && f.UploaderId != me) throw Errors.Field(field, "invalido", "Use um arquivo enviado por você.");
        if (requireClean) FileService.EnsureServable(f);
        else if (f.State is not ("clean" or "quarantined")) throw Errors.Field(field, "invalido", "O arquivo foi rejeitado na verificação de segurança.");
        return f;
    }

    public void Link(FileAsset f, string ownerType, Guid ownerId)
    {
        if (f.OwnerId == ownerId && f.OwnerType == ownerType) return;
        f.OwnerType = ownerType;
        f.OwnerId = ownerId;
        ops.Audit.Record("file.link", "file_asset", f.Id, [new FieldChange("owner", null, $"{ownerType}:{ownerId}")], branchId: f.BranchId, clientId: f.ClientId);
    }

    // ---------------------------------------------------------------- eventos (M23 e contratos estáveis)

    /// <summary>
    /// Aviso do M23 (entrega.evento, devolucao.evento, ocorrencia.publicada). Cliente com restrição de contato (M24) não
    /// recebe o aviso (público sem cliente); o administrativo continua notificado.
    /// </summary>
    public async Task NotifyAsync(string eventType, string aggregateType, Guid aggregateId, Shipment s, string label, CancellationToken ct)
    {
        var client = await clients.FindAsync(s.ClientId, ct);
        var audience = client is { ContactRestricted: true } ? (Guid?)null : s.ClientId;
        outbox.Publish(new DomainEvent(eventType, aggregateType, aggregateId, s.BranchId, audience,
            new Dictionary<string, string> { ["ref"] = s.Ref, ["evento"] = label, ["codigo"] = s.TrackingCode }));
    }

    /// <summary>Evento estável de execução (Contracts.cs · ExecutionEvents) para PK-10/PK-11, sem PII.</summary>
    public void Publish(string eventType, string aggregateType, Guid aggregateId, Shipment s, Dictionary<string, string> data)
    {
        data["shipmentId"] = s.Id.ToString();
        data["trackingCode"] = s.TrackingCode;
        outbox.Publish(new DomainEvent(eventType, aggregateType, aggregateId, s.BranchId, s.ClientId, data));
    }

    public static string I(int n) => n.ToString(CultureInfo.InvariantCulture);
    public static string T(DateTimeOffset at) => at.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------- desfecho terminal e SLA

    /// <summary>
    /// Após um efeito de posse: encerra o relógio quando todos os volumes ficam terminais (entrega integral conta na
    /// pontualidade; retorno, perda ou misto ficam fora do denominador) e publica o desfecho terminal da encomenda.
    /// </summary>
    public async Task AfterCustodyAsync(Shipment s, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = Tenant;
        var states = await Db.Set<Volume>().Where(v => v.TenantId == tenant && v.ShipmentId == s.Id).Select(v => new { v.Id, v.State }).ToListAsync(ct);
        var tracked = Db.ChangeTracker.Entries<Volume>().Where(e => e.Entity.ShipmentId == s.Id).ToDictionary(e => e.Entity.Id, e => e.Entity.State);
        var current = states.Select(v => tracked.TryGetValue(v.Id, out var st) ? st : v.State).ToList();
        if (EntregasRules.TerminalOutcome(current) is not { } outcome) return;
        await clocks.CompleteAsync(s.Id, null, at, ct);
        Publish(ExecutionEvents.ShipmentClosed, "shipment", s.Id, s, new Dictionary<string, string>
        {
            ["outcome"] = outcome.Outcome, ["onTimeEligible"] = outcome.OnTimeEligible ? "true" : "false", ["closedAt"] = T(at),
            ["delivered"] = I(current.Count(x => x == VolumeStates.Delivered)), ["returned"] = I(current.Count(x => x == VolumeStates.Returned)),
            ["lost"] = I(current.Count(x => x == VolumeStates.Lost)), ["dueAt"] = s.DueAt is { } due ? T(due) : "",
        });
    }

    /// <summary>Marca a encomenda como alterada: todo comando de execução avança a versão (ETag) do agregado pai.</summary>
    public void Touch(Shipment s) => Db.Entry(s).Property(x => x.UpdatedAt).IsModified = true;

    // ---------------------------------------------------------------- tratativas reversas (M19) afetadas por resultados

    /// <summary>
    /// Resolve os volumes de tratativas ativas do tipo informado (reentrega entregue, devolução confirmada, perda aprovada)
    /// e recalcula a fase de cada tratativa (concluída ou parcial).
    /// </summary>
    public async Task ResolveCaseVolumesAsync(Guid shipmentId, IReadOnlyCollection<Guid> volumeIds, string kind, string state, Guid? proofId,
        IReadOnlyDictionary<Guid, Guid>? movements, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = Tenant;
        var rows = await (from v in Db.Set<ReverseVolume>()
                          join c in Db.Set<ReverseCase>() on new { v.TenantId, Id = v.CaseId } equals new { c.TenantId, c.Id }
                          where v.TenantId == tenant && v.ShipmentId == shipmentId && v.Active && volumeIds.Contains(v.VolumeId) && c.Kind == kind
                          select v).ToListAsync(ct);
        foreach (var r in rows.Where(r => !ReverseVolumeStates.Resolved(r.State)))
        {
            r.State = state;
            r.ResolvedAt = at;
            r.ProofId = proofId;
            r.MovementId = movements is not null && movements.TryGetValue(r.VolumeId, out var mid) ? mid : null;
        }
        foreach (var caseId in rows.Select(r => r.CaseId).Distinct())
        {
            var c = await Db.Set<ReverseCase>().SingleAsync(x => x.TenantId == tenant && x.Id == caseId, ct);
            await UpdateProgressAsync(c, at, ct);
        }
    }

    /// <summary>Fase pela situação dos volumes (concluída encerra a reserva de volume ativo da tratativa).</summary>
    public async Task UpdateProgressAsync(ReverseCase c, DateTimeOffset at, CancellationToken ct)
    {
        var tenant = Tenant;
        var vols = await Db.Set<ReverseVolume>().Where(v => v.TenantId == tenant && v.CaseId == c.Id).ToListAsync(ct);
        var next = EntregasRules.Progress(c.Status, vols.Select(v => v.State).ToList());
        if (next == c.Status) return;
        c.Status = next;
        if (next == ReverseStates.Completed)
        {
            c.CompletedAt = at;
            foreach (var v in vols) v.Active = false;
        }
    }

    /// <summary>Tentativa sem sucesso sobre volume de reentrega programada: tratativa passa a "em execução".</summary>
    public async Task MarkExecutingAsync(Guid shipmentId, IReadOnlyCollection<Guid> volumeIds, CancellationToken ct)
    {
        var tenant = Tenant;
        var cases = await (from v in Db.Set<ReverseVolume>()
                           join c in Db.Set<ReverseCase>() on new { v.TenantId, Id = v.CaseId } equals new { c.TenantId, c.Id }
                           where v.TenantId == tenant && v.ShipmentId == shipmentId && v.Active && volumeIds.Contains(v.VolumeId) &&
                                 c.Kind == ReverseKinds.Redelivery && (c.Status == ReverseStates.Approved || c.Status == ReverseStates.Scheduled)
                           select c).Distinct().ToListAsync(ct);
        foreach (var c in cases) c.Status = ReverseStates.Executing;
    }

    /// <summary>Compensação que reabre volume: conserva o prazo original e reabre o relógio (M16 · detalhes operacionais).</summary>
    public async Task ReopenClockAsync(Shipment s, CancellationToken ct)
    {
        var tenant = Tenant;
        var c = await Db.Set<SlaClock>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.ShipmentId == s.Id, ct);
        if (c is null || c.Status != "completed") return;
        c.Status = "active";
        c.CompletedAt = null;
    }
}

/// <summary>
/// Compensação de custódia (M12) usada pelas correções do PK-09 enquanto o PK-07 não entra na main: grava o lançamento
/// compensatório (reversesId) que restaura o holder de origem do movimento estornado, com sequência por volume, projeção
/// no volume, manejo por filial, evento no livro e recomputação do estado. Quando o PK-07 entrar, este corpo passa a
/// chamar <c>CustodyLedger.MoveAsync(move, new CustodyMoveOptions(ReversesId: ...))</c> sem mudar os chamadores.
/// </summary>
public sealed class CustodyCompensation(OpsKit kit)
{
    public async Task<Movement> CompensateAsync(Guid movementId, DateTimeOffset at, string sourceType, Guid sourceId, string reason, Guid? evidenceId,
        CancellationToken ct)
    {
        var tenant = kit.Tenant;
        var db = kit.Db;
        var original = await db.Set<Movement>().SingleOrDefaultAsync(m => m.TenantId == tenant && m.Id == movementId, ct) ?? throw Errors.NotFound();
        await kit.LockAsync("volume:" + original.VolumeId, ct);
        var v = await db.Set<Volume>().SingleAsync(x => x.TenantId == tenant && x.Id == original.VolumeId, ct);
        await db.Entry(v).ReloadAsync(ct);
        if (v.CurrentMovementId != original.Id)
            throw Errors.State($"O volume {v.Code} teve movimento posterior; a compensação exige que o desfecho seja o último movimento.");
        if (await db.Set<Movement>().AnyAsync(m => m.TenantId == tenant && m.ReversesId == original.Id, ct))
            throw Errors.State($"O movimento do volume {v.Code} já foi compensado.");
        var last = await db.Set<Movement>().Where(m => m.TenantId == tenant && m.VolumeId == v.Id).MaxAsync(m => (long?)m.Sequence, ct) ?? 0;
        var m = new Movement
        {
            Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = original.FromBranchId ?? original.BranchId, ClientId = v.ClientId, VolumeId = v.Id,
            ShipmentId = v.ShipmentId, Sequence = last + 1, FromKind = v.HolderKind, FromId = v.HolderId, FromBranchId = v.HolderBranchId,
            ToKind = original.FromKind, ToId = original.FromId, ToBranchId = original.FromBranchId, Action = "compensation", OccurredAt = at,
            RecordedAt = kit.Now, ActorId = kit.Rc.MembershipId, SourceType = sourceType, SourceId = sourceId, ReversesId = original.Id,
            Reason = reason, EvidenceId = evidenceId,
        };
        db.Add(m);
        v.HolderKind = original.FromKind;
        v.HolderId = original.FromId;
        v.HolderBranchId = original.FromBranchId;
        v.State = HolderKinds.VolumeState(original.FromKind);
        v.CurrentMovementId = m.Id;
        v.LastMovementAt = at;
        if (original.FromBranchId is { } b)
        {
            var rows = await db.Set<VolumeBranchAccess>().Where(x => x.TenantId == tenant && x.VolumeId == v.Id).ToListAsync(ct);
            foreach (var r in rows) r.ActiveHandling = r.BranchId == b;
            var row = rows.SingleOrDefault(r => r.BranchId == b);
            if (row is null)
                db.Add(new VolumeBranchAccess
                {
                    Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = b, ClientId = v.ClientId, VolumeId = v.Id, ShipmentId = v.ShipmentId,
                    ActiveHandling = true, FirstAt = at, LastAt = at,
                });
            else row.LastAt = at;
        }
        var s = await db.Set<Shipment>().SingleAsync(x => x.TenantId == tenant && x.Id == v.ShipmentId, ct);
        kit.AppendShipmentEvent(s, "custody.compensation", at, $"Lançamento compensatório de custódia: volume {v.Ordinal} ({v.Code}) volta para {original.FromKind}.",
            [new FieldChangeView("holder", original.ToKind, original.FromKind)], sourceId: sourceId);
        await ShipmentProjection.RecomputeAsync(kit, s, ct);
        kit.Audit.Record("custodia.reverse", "volume", v.Id,
            [new FieldChange("reverses", null, original.Id.ToString()), new FieldChange("to", original.ToKind, original.FromKind)], reason,
            branchId: m.BranchId, clientId: v.ClientId);
        await kit.SaveAsync(ct);
        return m;
    }
}
