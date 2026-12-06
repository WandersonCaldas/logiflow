using System.Globalization;
using LogiFlow.Api.Infrastructure.Audit;
using LogiFlow.Api.Infrastructure.Data;
using LogiFlow.Api.Infrastructure.Http;
using LogiFlow.Api.Modules.Notificacoes;
using LogiFlow.Api.Modules.Notificacoes.Files;
using LogiFlow.Api.Modules.Operacao;
using LogiFlow.Api.Modules.Organizacao;
using Microsoft.EntityFrameworkCore;

namespace LogiFlow.Api.Modules.Entregas;

/// <summary>
/// M18 · comprovantes (EP-18-01..10). Prova com dado mínimo do recebedor e anexos do M23 (finalidade proof, limpos);
/// validação antecede o vínculo atômico ao resultado (tentativa de sucesso ou devolução); prova vinculada é imutável e
/// só sai por compensação ou substituição coordenada na mesma transação; PDF interno e do cliente com projeção própria.
/// </summary>
public sealed class ProofService(EntregasKit k)
{
    private AppDbContext Db => k.Db;
    private OpsKit Ops => k.Ops;
    private static readonly string[] Purposes = ["proof"];

    private static readonly IReadOnlyDictionary<string, System.Linq.Expressions.Expression<Func<Proof, object>>> Sort =
        new Dictionary<string, System.Linq.Expressions.Expression<Func<Proof, object>>>
        {
            ["createdAt"] = p => p.CreatedAt, ["occurredAt"] = p => p.OccurredAt, ["status"] = p => p.Status, ["publishedAt"] = p => p.PublishedAt!,
        };

    // ================================================================== leitura

    private IQueryable<Proof> Query(Guid? shipmentId, Guid? clientId, string? status, DateTimeOffset? from, DateTimeOffset? to, string? q,
        string? kind = null)
    {
        var tenant = k.Tenant;
        var query = Db.Set<Proof>().AsNoTracking().Where(p => p.TenantId == tenant);
        if (shipmentId is { } s) query = query.Where(p => p.ShipmentId == s);
        if (clientId is { } c) query = query.Where(p => p.ClientId == c);
        if (status is not null)
        {
            if (!ProofStates.All.Contains(status)) throw Errors.Field("/status", "invalido", "Status desconhecido.");
            query = query.Where(p => p.Status == status);
        }
        if (kind is not null)
        {
            if (!ProofKinds.All.Contains(kind)) throw Errors.Field("/kind", "invalido", "Tipo desconhecido.");
            query = query.Where(p => p.Kind == kind);
        }
        if (from is { } f) query = query.Where(p => p.OccurredAt >= f);
        if (to is { } t) query = query.Where(p => p.OccurredAt < t);
        if (q is not null)
        {
            var upper = q.Trim().ToUpperInvariant();
            var like = "%" + q.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            query = query.Where(p => Db.Set<Shipment>().Any(s => s.TenantId == p.TenantId && s.Id == p.ShipmentId &&
                                                                 (s.TrackingCode == upper || EF.Functions.ILike(s.Ref, like))));
        }
        return query;
    }

    /// <summary>EP-18-01.</summary>
    public async Task<Page<ProofView>> ListAsync(PageQuery page, Guid? shipmentId, Guid? clientId, string? status, DateTimeOffset? from,
        DateTimeOffset? to, CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var result = await Query(shipmentId, clientId, status, from, to, q).ToPageAsync(page, Sort, p => p.Id, p => p, ct: ct);
        var views = await ViewsAsync(result.Items, ct);
        return new Page<ProofView>(views, result.PageNumber, result.PageSize, result.Total);
    }

    private async Task<List<ProofView>> ViewsAsync(IReadOnlyList<Proof> proofs, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var ids = proofs.Select(p => p.Id).ToList();
        var sids = proofs.Select(p => p.ShipmentId).Distinct().ToList();
        var codes = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && sids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.TrackingCode, ct);
        var files = await (from pf in Db.Set<ProofFile>().AsNoTracking()
                           join f in Db.Files.AsNoTracking() on new { pf.TenantId, Id = pf.FileId } equals new { f.TenantId, f.Id }
                           where pf.TenantId == tenant && ids.Contains(pf.ProofId)
                           select new { pf.ProofId, File = f }).ToListAsync(ct);
        return proofs.Select(p => ToView(p, codes.GetValueOrDefault(p.ShipmentId, ""),
            files.Where(f => f.ProofId == p.Id).Select(f => FileService.View(f.File)).ToList())).ToList();
    }

    private static ProofView ToView(Proof p, string trackingCode, IReadOnlyList<FileView> files) => new(
        p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.ShipmentId, p.Kind, p.Revision, p.ReceiverName, p.Relation, p.Method, p.OccurredAt, p.InternalNotes,
        p.Status, p.PublishedAt, p.InvalidationReason, files, p.BranchId, p.ClientId, trackingCode, p.AttemptId, p.CaseId, p.SupersedesId,
        p.SupersededById, p.FilesRemovedAt is not null);

    private async Task<Proof> LoadAsync(Guid id, bool forCommand, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var p = await Db.Set<Proof>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct) ?? throw Errors.NotFound();
        if (forCommand) await k.ShipmentAsync(p.ShipmentId, true, ct, track: false);
        return p;
    }

    /// <summary>EP-18-02.</summary>
    public async Task<ProofView> ViewAsync(Guid id, CancellationToken ct)
    {
        var p = await LoadAsync(id, false, ct);
        return (await ViewsAsync([p], ct))[0];
    }

    // ================================================================== EP-18-03 · criação (rascunho)

    public async Task<Proof> CreateAsync(ProofCreateInput input, CancellationToken ct)
    {
        if (input.ShipmentId is not { } shipmentId) throw Errors.Field("/shipmentId", "obrigatorio", "Informe a encomenda.");
        var kind = (input.Kind ?? "").Trim();
        if (!ProofKinds.All.Contains(kind)) throw Errors.Field("/kind", "invalido", "Use delivery ou return.");
        var method = (input.Method ?? "").Trim();
        if (!ProofMethods.All.Contains(method)) throw Errors.Field("/method", "invalido", "Use manual, photo, signature ou document.");
        var receiver = OrgValidation.Text("/receiverName", input.ReceiverName);
        var relation = OrgValidation.Text("/relation", input.Relation);
        var notes = OrgValidation.OptionalText("/internalNotes", input.InternalNotes, 1000);
        if (input.OccurredAt is not { } occurredAt) throw Errors.Field("/occurredAt", "obrigatorio", "Informe quando ocorreu.");
        if (occurredAt > k.Now.AddMinutes(5)) throw Errors.Field("/occurredAt", "futuro", "O horário não pode estar no futuro.");
        var fileIds = input.FileIds ?? [];
        if (fileIds.Count > 10) throw Errors.Field("/fileIds", "limite", "Anexe até 10 arquivos.");
        if (fileIds.Distinct().Count() != fileIds.Count) throw Errors.Field("/fileIds", "duplicado", "Arquivo repetido.");
        var s = await k.ShipmentAsync(shipmentId, true, ct);
        if (s.CanceledAt is not null || s.AcceptedAt is null) throw Errors.State("Comprovante exige encomenda aceita e não cancelada.");

        var id = Guid.CreateVersion7();
        var files = new List<FileAsset>();
        for (var i = 0; i < fileIds.Count; i++)
        {
            // Anexo ainda em quarentena pode compor o rascunho, mas não serve como prova até ficar limpo (TE-18-01).
            var f = await k.EvidenceAsync(fileIds[i], $"/fileIds/{i}", Purposes, "proof", null, ct, requireClean: false);
            if (f.ClientId is { } fc && fc != s.ClientId) throw Errors.Field($"/fileIds/{i}", "invalido", "O arquivo pertence a outro cliente.");
            if (!EntregasRules.MethodAccepts(method, f.Mime)) throw Errors.Field($"/fileIds/{i}", "invalido", "Arquivo incompatível com o método do comprovante.");
            files.Add(f);
        }
        await Ops.LockAsync("proof-revision:" + s.Id + ":" + kind, ct);
        var tenant = k.Tenant;
        var revision = (await Db.Set<Proof>().Where(p => p.TenantId == tenant && p.ShipmentId == s.Id && p.Kind == kind).MaxAsync(p => (int?)p.Revision, ct) ?? 0) + 1;
        var now = k.Now;
        var proof = new Proof
        {
            Id = id, TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ShipmentId = s.Id, Kind = kind, Revision = revision,
            ReceiverName = receiver, Relation = relation, Method = method, OccurredAt = occurredAt, InternalNotes = notes, Status = ProofStates.Draft,
            ContactKeys = EntregasPrivacy.Keys(tenant, s.DestinationEmail, s.DestinationPhone),
        };
        Db.Add(proof);
        foreach (var f in files)
        {
            k.Link(f, "proof", id);
            Db.Add(new ProofFile
            {
                Id = Guid.CreateVersion7(), TenantId = tenant, BranchId = s.BranchId, ClientId = s.ClientId, ProofId = id, FileId = f.Id,
                AttachmentKind = method == ProofMethods.Manual ? (f.Mime == "application/pdf" ? ProofMethods.Document : ProofMethods.Photo) : method,
                Sha256 = f.Sha256, SizeBytes = f.SizeBytes, Mime = f.Mime, FileCreatedAt = f.CreatedAt, RecordedAt = now,
            });
        }
        k.Audit.Record("comprovantes.create", "proof", id,
        [
            new FieldChange("kind", null, kind), new FieldChange("method", null, method), new FieldChange("revision", null, EntregasKit.I(revision)),
            new FieldChange("files", null, EntregasKit.I(files.Count)),
        ], branchId: s.BranchId, clientId: s.ClientId);
        await Ops.SaveAsync(ct);
        return proof;
    }

    // ================================================================== EP-18-04 · validação

    public async Task<Proof> ValidateAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        await Ops.LockAsync("proof:" + id, ct);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (p.Status != ProofStates.Draft) throw Errors.State("Somente comprovante em rascunho pode ser validado.");
        var s = await k.ShipmentAsync(p.ShipmentId, false, ct, track: false);
        var service = await k.ServiceAsync(s, ct);
        var tenant = k.Tenant;
        var files = await (from pf in Db.Set<ProofFile>()
                           join f in Db.Files on new { pf.TenantId, Id = pf.FileId } equals new { f.TenantId, f.Id }
                           where pf.TenantId == tenant && pf.ProofId == p.Id
                           select f).ToListAsync(ct);
        if (files.Any(f => f.State == "quarantined"))
            throw new ProblemException(409, "ARQUIVO_PENDENTE", "Há anexo ainda em verificação de segurança. Aguarde a liberação para validar.");
        if (files.Any(f => f.State != "clean"))
            throw new ProblemException(422, "PROVA_OBRIGATORIA", "Há anexo rejeitado ou indisponível. Substitua-o por um arquivo limpo.");
        if (EntregasRules.ProofProblem(p.Method, service.ProofKinds, files.Select(f => f.Mime).ToList()) is { } problem)
            throw new ProblemException(422, "PROVA_OBRIGATORIA", problem);
        p.Status = ProofStates.Validated;
        p.ValidatedAt = k.Now;
        p.ValidatedBy = Ops.Rc.MembershipId;
        k.Audit.Record("comprovantes.validate", "proof", p.Id, [new FieldChange("status", ProofStates.Draft, ProofStates.Validated)],
            branchId: p.BranchId, clientId: p.ClientId);
        await Ops.SaveAsync(ct);
        return p;
    }

    // ================================================================== EP-18-05 · invalidação antes do vínculo

    public async Task<Proof> InvalidateAsync(Guid id, long expectedVersion, ExecutionReasonInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        await Ops.LockAsync("proof:" + id, ct);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (!EntregasRules.ProofDirectlyInvalidable(p.Status))
            throw Errors.State(p.Status == ProofStates.Invalidated
                ? "O comprovante já está invalidado."
                : "Comprovante vinculado só é invalidado pela compensação do resultado ou por substituição.");
        var before = p.Status;
        MarkInvalidated(p, reason);
        k.Audit.Record("comprovantes.invalidate", "proof", p.Id, [new FieldChange("status", before, ProofStates.Invalidated)], reason,
            branchId: p.BranchId, clientId: p.ClientId);
        await Ops.SaveAsync(ct);
        return p;
    }

    private void MarkInvalidated(Proof p, string reason)
    {
        p.Status = ProofStates.Invalidated;
        p.InvalidatedAt = k.Now;
        p.InvalidationReason = reason.Length > 1000 ? reason[..1000] : reason;
    }

    // ================================================================== EP-18-06 · publicação

    public async Task<Proof> PublishAsync(Guid id, long expectedVersion, CancellationToken ct)
    {
        await Ops.LockAsync("proof:" + id, ct);
        var p = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(p.Version, expectedVersion);
        if (p.Status != ProofStates.Linked) throw Errors.State("Publicação exige comprovante vinculado a resultado vigente.");
        await RequireCurrentLinkAsync(p, ct);
        p.Status = ProofStates.Published;
        p.PublishedAt = k.Now;
        var s = await k.ShipmentAsync(p.ShipmentId, false, ct);
        Ops.AppendShipmentEvent(s, "proof.published", p.PublishedAt.Value, $"Comprovante de {(p.Kind == ProofKinds.Return ? "devolução" : "entrega")} rev. {p.Revision} publicado.",
            [new FieldChangeView("status", ProofStates.Linked, ProofStates.Published)],
            new OpsKit.PublicData(p.Kind == ProofKinds.Return ? "Comprovante de devolução disponível" : "Comprovante de entrega disponível",
                $"Revisão {p.Revision}", s.DestinationAddress.Municipality), p.Id);
        await k.NotifyAsync(p.Kind == ProofKinds.Return ? "devolucao.evento" : "entrega.evento", "shipment", s.Id, s, "Comprovante disponível", ct);
        k.Audit.Record("comprovantes.publish", "proof", p.Id, [new FieldChange("status", ProofStates.Linked, ProofStates.Published)],
            branchId: p.BranchId, clientId: p.ClientId);
        await Ops.SaveAsync(ct);
        return p;
    }

    /// <summary>Vínculo vigente: tentativa de sucesso com volume não compensado, ou devolução com volume ainda devolvido.</summary>
    private async Task RequireCurrentLinkAsync(Proof p, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var current = p.AttemptId is { } aid
            ? await Db.Set<AttemptVolume>().AnyAsync(v => v.TenantId == tenant && v.AttemptId == aid && v.Active, ct)
            : p.CaseId is { } cid && await Db.Set<ReverseVolume>().AnyAsync(v => v.TenantId == tenant && v.CaseId == cid && v.ProofId == p.Id &&
                                                                                   v.State == ReverseVolumeStates.Returned, ct);
        if (!current) throw Errors.State("O resultado vinculado ao comprovante foi compensado.");
    }

    // ================================================================== EP-18-10 · substituição coordenada

    public async Task<Proof> ReplaceAsync(Guid id, long expectedVersion, ProofReplaceInput input, CancellationToken ct)
    {
        var reason = OrgValidation.Text("/reason", input.Reason, 1000);
        if (input.NewProofId is not { } newId) throw Errors.Field("/newProofId", "obrigatorio", "Informe o comprovante substituto.");
        if (newId == id) throw Errors.Field("/newProofId", "invalido", "O substituto deve ser outro comprovante.");
        foreach (var key in new[] { id, newId }.Order()) await Ops.LockAsync("proof:" + key, ct);
        var old = await LoadAsync(id, true, ct);
        OpsKit.RequireVersion(old.Version, expectedVersion);
        if (old.Status is not (ProofStates.Linked or ProofStates.Published)) throw Errors.State("Somente comprovante vinculado ou publicado é substituído.");
        await RequireCurrentLinkAsync(old, ct);
        var tenant = k.Tenant;
        var replacement = await Db.Set<Proof>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == newId, ct)
                          ?? throw Errors.Field("/newProofId", "inexistente", "Comprovante substituto inexistente.");
        if (replacement.ShipmentId != old.ShipmentId || replacement.Kind != old.Kind)
            throw Errors.Field("/newProofId", "invalido", "O substituto deve ser da mesma encomenda e do mesmo tipo.");
        if (replacement.Status != ProofStates.Validated) throw new ProblemException(422, "PROVA_OBRIGATORIA", "O substituto precisa estar validado.");
        var wasPublished = old.Status == ProofStates.Published;
        var before = old.Status;
        // Mesma transação: retira a anterior (preservando hash e revisão) e ativa o vínculo da substituta como vinculada.
        MarkInvalidated(old, "Substituído: " + reason);
        old.SupersededById = replacement.Id;
        await Ops.SaveAsync(ct);
        replacement.Status = ProofStates.Linked;
        replacement.LinkedAt = k.Now;
        replacement.AttemptId = old.AttemptId;
        replacement.CaseId = old.CaseId;
        replacement.SupersedesId = old.Id;
        if (old.AttemptId is { } aid)
        {
            var attempt = await Db.Set<DeliveryAttempt>().SingleAsync(a => a.TenantId == tenant && a.Id == aid, ct);
            attempt.ProofId = replacement.Id;
        }
        if (old.CaseId is { } cid)
        {
            var vols = await Db.Set<ReverseVolume>().Where(v => v.TenantId == tenant && v.CaseId == cid && v.ProofId == old.Id).ToListAsync(ct);
            foreach (var v in vols) v.ProofId = replacement.Id;
        }
        var s = await k.ShipmentAsync(old.ShipmentId, false, ct);
        Ops.AppendShipmentEvent(s, "proof.replaced", k.Now, $"Comprovante rev. {old.Revision} substituído pela rev. {replacement.Revision}: {reason}",
            [new FieldChangeView("proof", old.Id.ToString(), replacement.Id.ToString())], sourceId: replacement.Id);
        if (wasPublished) await k.NotifyAsync(old.Kind == ProofKinds.Return ? "devolucao.evento" : "entrega.evento", "shipment", s.Id, s, "Comprovante atualizado", ct);
        k.Audit.Record("comprovantes.replace", "proof", old.Id,
            [new FieldChange("status", before, ProofStates.Invalidated), new FieldChange("supersededBy", null, replacement.Id.ToString())], reason,
            branchId: old.BranchId, clientId: old.ClientId);
        await Ops.SaveAsync(ct);
        return old;
    }

    // ================================================================== vínculo e compensação (chamados por M16/M19)

    /// <summary>Prova validada da encomenda e tipo, ainda não vinculada (RN-18-02). Sem prova válida → 422 PROVA_OBRIGATORIA.</summary>
    public async Task<Proof> RequireLinkableAsync(Guid? proofId, Shipment s, string kind, CancellationToken ct)
    {
        if (proofId is not { } id) throw new ProblemException(422, "PROVA_OBRIGATORIA", "Informe o comprovante validado.");
        await Ops.LockAsync("proof:" + id, ct);
        var tenant = k.Tenant;
        var p = await Db.Set<Proof>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == id, ct)
                ?? throw new ProblemException(422, "PROVA_OBRIGATORIA", "Comprovante inexistente.");
        if (p.ShipmentId != s.Id || p.Kind != kind)
            throw new ProblemException(422, "PROVA_OBRIGATORIA", $"O comprovante deve ser de {(kind == ProofKinds.Return ? "devolução" : "entrega")} desta encomenda.");
        if (p.Status != ProofStates.Validated)
            throw new ProblemException(422, "PROVA_OBRIGATORIA", p.Status == ProofStates.Draft ? "Valide o comprovante antes de registrar o resultado." : "O comprovante não está disponível para vínculo.");
        return p;
    }

    public void Link(Proof p, Guid? attemptId, Guid? caseId)
    {
        p.Status = ProofStates.Linked;
        p.LinkedAt = k.Now;
        p.AttemptId = attemptId;
        p.CaseId = caseId;
        k.Audit.Record("comprovantes.link", "proof", p.Id, [new FieldChange("status", ProofStates.Validated, ProofStates.Linked)],
            branchId: p.BranchId, clientId: p.ClientId);
    }

    /// <summary>Compensação do resultado: invalida o vínculo e retira a publicação (M18 · detalhes operacionais).</summary>
    public async Task<bool> InvalidateByCompensationAsync(Guid proofId, string reason, CancellationToken ct)
    {
        var tenant = k.Tenant;
        var p = await Db.Set<Proof>().SingleOrDefaultAsync(x => x.TenantId == tenant && x.Id == proofId, ct);
        if (p is null || p.Status is ProofStates.Invalidated) return false;
        var wasPublished = p.Status == ProofStates.Published;
        var before = p.Status;
        MarkInvalidated(p, "Compensação do resultado: " + reason);
        k.Audit.Record("comprovantes.invalidate", "proof", p.Id, [new FieldChange("status", before, ProofStates.Invalidated)], reason,
            branchId: p.BranchId, clientId: p.ClientId);
        return wasPublished;
    }

    // ================================================================== EP-18-07 / EP-18-09 · PDF

    public async Task<(byte[] Pdf, string Name)> PdfAsync(Guid id, bool client, CancellationToken ct)
    {
        var p = await LoadAsync(id, false, ct);
        if (client && (p.Status != ProofStates.Published || p.PublishedAt is null)) throw Errors.NotFound();
        if (!client && p.Status == ProofStates.Draft) throw Errors.State("Comprovante em rascunho não gera PDF; valide-o antes.");
        var tenant = k.Tenant;
        var s = await Db.Set<Shipment>().AsNoTracking().SingleAsync(x => x.TenantId == tenant && x.Id == p.ShipmentId, ct);
        var files = await Db.Set<ProofFile>().AsNoTracking().Where(f => f.TenantId == tenant && f.ProofId == p.Id).OrderBy(f => f.RecordedAt).ToListAsync(ct);
        var volumeIds = p.AttemptId is { } aid
            ? await Db.Set<AttemptVolume>().AsNoTracking().Where(v => v.TenantId == tenant && v.AttemptId == aid).Select(v => v.VolumeId).ToListAsync(ct)
            : await Db.Set<ReverseVolume>().AsNoTracking().Where(v => v.TenantId == tenant && v.ProofId == p.Id).Select(v => v.VolumeId).ToListAsync(ct);
        var volumes = await Db.Set<Volume>().AsNoTracking().Where(v => v.TenantId == tenant && volumeIds.Contains(v.Id)).OrderBy(v => v.Ordinal)
            .Select(v => $"Volume {v.Ordinal} · {v.Code}").ToListAsync(ct);
        var a = s.DestinationAddress;
        var print = new ProofPrint(p.Kind, p.Revision, s.TrackingCode, s.Ref, Label(p.Status), OpsKit.Local(p.OccurredAt), p.ReceiverName, p.Relation,
            EntregasRules.MethodLabel(p.Method), client ? $"{a.Municipality}/{a.Uf}" : $"{a.Street}, {a.Number} · {a.District} · {a.Municipality}/{a.Uf} · CEP {a.Cep}",
            volumes, files.Select(f => new ProofPrintFile(f.AttachmentKind, f.Mime, f.Sha256, OpsKit.Local(f.RecordedAt), client ? null : f.FileId)).ToList(),
            client ? null : p.InternalNotes, p.PublishedAt is { } pub ? OpsKit.Local(pub) : null, OpsKit.Local(k.Now), !client, client ? null : p.Id);
        k.Audit.Record(client ? "comprovantes.download-client" : "comprovantes.download", "proof", p.Id,
            [new FieldChange("revision", null, EntregasKit.I(p.Revision))], branchId: p.BranchId, clientId: p.ClientId);
        await Db.SaveChangesAsync(ct);
        var name = $"comprovante-{s.TrackingCode}-r{p.Revision.ToString(CultureInfo.InvariantCulture)}.pdf";
        return (ProofRenderer.Render(print), name);
    }

    public static string Label(string status) => status switch
    {
        ProofStates.Draft => "rascunho",
        ProofStates.Validated => "validado",
        ProofStates.Linked => "vinculado",
        ProofStates.Published => "publicado",
        _ => "invalidado",
    };

    // ================================================================== portal do cliente (EP-18-08)

    public async Task<Page<ClientProofView>> ListClientAsync(PageQuery page, Guid? shipmentId, string? kind, DateTimeOffset? from, DateTimeOffset? to,
        CancellationToken ct)
    {
        var q = page.Validate(Sort.Keys.ToList());
        var query = Query(shipmentId, Ops.Rc.RequireClient(), null, from, to, q, kind).Where(p => p.Status == ProofStates.Published);
        var result = await query.ToPageAsync(page, Sort, p => p.Id, p => p, ct: ct);
        var tenant = k.Tenant;
        var sids = result.Items.Select(p => p.ShipmentId).Distinct().ToList();
        var ships = await Db.Set<Shipment>().AsNoTracking().Where(s => s.TenantId == tenant && sids.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => new { s.TrackingCode, s.Ref }, ct);
        return new Page<ClientProofView>(result.Items.Select(p => new ClientProofView(p.Id, p.Version, p.CreatedAt, p.UpdatedAt, p.ShipmentId, p.Kind,
            p.Revision, p.OccurredAt, p.PublishedAt, true, ships[p.ShipmentId].TrackingCode, ships[p.ShipmentId].Ref)).ToList(), result.PageNumber,
            result.PageSize, result.Total);
    }
}
